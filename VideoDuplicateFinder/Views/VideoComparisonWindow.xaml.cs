using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using VideoDuplicateFinder.Models;
using VideoDuplicateFinder.Services;

namespace VideoDuplicateFinder.Views;

public partial class VideoComparisonWindow : Window
{
    private static readonly TimeSpan TransitionLength = TimeSpan.FromMilliseconds(320);

    // Antecedência para o FFmpeg abrir a nova decodificação antes de ela ser necessária.
    private static readonly TimeSpan SwitchLead = TimeSpan.FromMilliseconds(700);

    // A escolha de som vale para os próximos pares.
    private static int s_audioSelection;
    private static double s_volume = 0.7;
    // Limita o avanço por renderização para nunca ultrapassar a fila de quadros.
    private static readonly TimeSpan MaxClockStep = TimeSpan.FromMilliseconds(100);

    private readonly SemaphoreSlim _playerGate = new(1, 1);
    private readonly ComparisonLane _laneA;
    private readonly ComparisonLane _laneB;
    private readonly AudioPreviewPlayer _audio = new();
    private readonly SemaphoreSlim _audioGate = new(1, 1);
    private int _audioRequest;
    private int _audioSelectionBeforeFocus;
    private ComparisonLane? _focusedLane;
    private ComparisonLane? _transitionLane;
    private int _transition;
    private readonly TimeSpan _commonDuration;
    private readonly Stopwatch _playbackClock = new();
    private TimeSpan _playbackPosition;
    private int _playbackRequest;
    private bool _sessionActive;
    private bool _isRendering;
    private bool _isPlaying;
    private bool _isScrubbing;
    private bool _resumeAfterScrub;
    private bool _isScrubPreviewRunning;

    public VideoFile? DeletedVideo { get; private set; }

    public bool ContinueToNext { get; private set; }

    public VideoComparisonWindow(DuplicateGroup group)
    {
        InitializeComponent();
        DataContext = group;

        var firstVideo = group.Videos[0];
        var secondVideo = group.Videos[1];
        _laneA = CreateLane(firstVideo.FullPath, "Vídeo A", VideoAFrame);
        _laneB = CreateLane(secondVideo.FullPath, "Vídeo B", VideoBFrame);
        _commonDuration = firstVideo.Duration <= secondVideo.Duration
            ? firstVideo.Duration
            : secondVideo.Duration;

        VideoAName.Text = firstVideo.FileName;
        VideoAInfo.Text = $"{firstVideo.FileSizeFormatted}  •  {firstVideo.DurationFormatted}  •  {firstVideo.Resolution}  •  Criado em {firstVideo.CreatedAtFormatted}";
        VideoBName.Text = secondVideo.FileName;
        VideoBInfo.Text = $"{secondVideo.FileSizeFormatted}  •  {secondVideo.DurationFormatted}  •  {secondVideo.Resolution}  •  Criado em {secondVideo.CreatedAtFormatted}";

        PlaybackSlider.Maximum = Math.Max(1, _commonDuration.TotalSeconds);
        DurationText.Text = FormatTime(_commonDuration);

        _audio.Failed += message => Dispatcher.BeginInvoke(() => PlaybackStatus.Text = message);
        VolumeSlider.Value = s_volume;
        AudioSelector.SelectedIndex = s_audioSelection;
        Loaded += async (_, _) => await StartPlaybackAsync(TimeSpan.Zero, true);
        Closed += async (_, _) =>
        {
            await StopPlaybackAsync();
        };
    }

    private ComparisonLane CreateLane(string path, string name, System.Windows.Controls.Image view)
    {
        var lane = new ComparisonLane(path);
        lane.Failed += error => Dispatcher.BeginInvoke(() => PlaybackStatus.Text = $"{name}: {error}");
        lane.ImageChanged += image =>
        {
            view.Source = image;
            if (lane == _transitionLane)
                FocusImage.Source = image;
            else if (view.Opacity < 1)
                view.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TransitionLength));
        };
        return lane;
    }

    /// <summary>Vídeos que devem estar tocando: os dois ou só o maximizado.</summary>
    private IEnumerable<ComparisonLane> ActiveLanes =>
        _focusedLane is null ? [_laneA, _laneB] : [_focusedLane];

    /// <summary>O vídeo maximizado usa mais resolução, sem passar da original.</summary>
    private (int Width, int Height) GetFrameSize(ComparisonLane lane)
    {
        if (lane != _focusedLane)
            return (FfmpegPreviewPlayer.FrameWidth, FfmpegPreviewPlayer.FrameHeight);

        var video = ((DuplicateGroup)DataContext).Videos[lane == _laneA ? 0 : 1];
        return Math.Max(video.Width, video.Height) switch
        {
            > 1280 => (1920, 1080),
            > 640 => (1280, 720),
            _ => (FfmpegPreviewPlayer.FrameWidth, FfmpegPreviewPlayer.FrameHeight)
        };
    }
    private async Task StartPlaybackAsync(TimeSpan position, bool play)
    {
        // Só a solicitação mais recente vale; as anteriores são descartadas.
        int request = ++_playbackRequest;
        SetRendering(false);
        _sessionActive = false;
        _isPlaying = play;
        _playbackPosition = TimeSpan.FromSeconds(Math.Clamp(
            position.TotalSeconds,
            0,
            Math.Max(0, _commonDuration.TotalSeconds)));
        ShowPosition();
        if (!_isScrubbing)
            PlaybackStatus.Text = "Carregando pré-visualização com FFmpeg...";

        await _playerGate.WaitAsync();
        try
        {
            if (request != _playbackRequest)
                return;

            var lanes = ActiveLanes.ToList();
            await Task.WhenAll(lanes.Select(lane =>
            {
                var (width, height) = GetFrameSize(lane);
                return lane.RestartAsync(_playbackPosition, width, height);
            }));

            if (request != _playbackRequest)
                return;

            // Maximizado ou restaurado durante o carregamento.
            if (!lanes.SequenceEqual(ActiveLanes))
                SwitchLanes();

            // Durante o arraste, só a imagem acompanha.
            _ = _isScrubbing ? StopAudioAsync() : RestartAudioAsync();

            _sessionActive = true;
            PlaybackSlider.IsEnabled = _commonDuration > TimeSpan.Zero;
            if (!_isScrubbing)
            {
                PlaybackStatus.Text = _isPlaying
                    ? PlayingStatus
                    : "Pré-visualização pausada.";
            }

            SetRendering(true);
        }
        catch (Exception ex)
        {
            await StopPreviewPlayersAsync();
            if (request == _playbackRequest)
            {
                _isPlaying = false;
                PlaybackStatus.Text = $"Não foi possível iniciar a pré-visualização: {ex.Message}";
            }
        }
        finally
        {
            _playerGate.Release();
        }
    }

    private async Task StopPlaybackAsync()
    {
        _playbackRequest++;
        SetRendering(false);
        _sessionActive = false;
        _isPlaying = false;

        await _playerGate.WaitAsync();
        try
        {
            await StopPreviewPlayersAsync();
        }
        finally
        {
            _playerGate.Release();
        }
    }

    private async Task StopPreviewPlayersAsync() =>
        await Task.WhenAll(_laneA.StopAsync(), _laneB.StopAsync(), StopAudioAsync());

    private string PlayingStatus => _focusedLane is null
        ? "Reproduzindo os dois vídeos."
        : $"Reproduzindo só o vídeo {(_focusedLane == _laneA ? "A" : "B")}. Esc volta à comparação.";

    private void SetRendering(bool enabled)
    {
        if (enabled == _isRendering)
            return;

        _isRendering = enabled;
        if (enabled)
        {
            _playbackClock.Restart();
            CompositionTarget.Rendering += OnRendering;
        }
        else
        {
            CompositionTarget.Rendering -= OnRendering;
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        TimeSpan elapsed = _playbackClock.Elapsed;
        _playbackClock.Restart();

        TimeSpan position = _playbackPosition;
        if (_isPlaying)
            position += elapsed < MaxClockStep ? elapsed : MaxClockStep;

        // Um relógio único conduz os dois vídeos: se um atrasar, ambos esperam.
        if (!_laneA.IsReadyFor(position) || !_laneB.IsReadyFor(position))
            return;

        _laneA.Display(position);
        _laneB.Display(position);
        _playbackPosition = position;
        _audio.UpdateClock(position, _isPlaying);
        if (!_isPlaying)
        {
            // Pausado, só continua enquanto houver uma troca de imagem a concluir.
            if (!_laneA.IsSwitching && !_laneB.IsSwitching)
                SetRendering(false);
            return;
        }

        if (_playbackPosition >= _commonDuration)
        {
            _playbackPosition = _commonDuration;
            _ = StopPlaybackAsync();
            PlaybackStatus.Text = "Reprodução concluída.";
        }

        ShowPosition();
    }

    private void ShowPosition()
    {
        // No arraste, quem manda na barra é o mouse.
        if (_isScrubbing)
            return;

        PlaybackSlider.Value = _playbackPosition.TotalSeconds;
        CurrentTimeText.Text = FormatTime(_playbackPosition);
    }

    /// <summary>Ajusta o que cada vídeo decodifica ao maximizar ou restaurar, sem parar a reprodução.</summary>
    private async void SwitchLanes()
    {
        var position = _playbackPosition;
        if (_isPlaying)
        {
            position += SwitchLead;
            if (position > _commonDuration)
                position = _playbackPosition;
        }

        foreach (var lane in ActiveLanes)
        {
            var (width, height) = GetFrameSize(lane);
            lane.SwitchAt(position, width, height);
        }

        if (!_isPlaying)
        {
            // Pausado: espera a nova imagem ficar pronta para mostrá-la.
            var waiting = Stopwatch.StartNew();
            while (ActiveLanes.Any(lane => !lane.IsSwitching) && _sessionActive && !_isPlaying &&
                waiting.Elapsed < TimeSpan.FromSeconds(5))
                await Task.Delay(20);
            if (_sessionActive)
                SetRendering(true);
        }
    }

    private async void SetFocusedLane(ComparisonLane? lane)
    {
        if (lane == _focusedLane)
            return;

        int transition = ++_transition;
        bool isFocusing = lane is not null;
        var moving = lane ?? _focusedLane!;
        bool isMovingA = moving == _laneA;
        var view = isMovingA ? VideoAFrame : VideoBFrame;
        var video = ((DuplicateGroup)DataContext).Videos[isMovingA ? 0 : 1];

        _focusedLane = lane;
        _transitionLane = moving;
        FocusTitle.Text = $"VÍDEO {(isMovingA ? "A" : "B")}  •  {video.FileName}";
        FocusDeleteButton.Tag = video;
        FocusImage.Source = view.Source;
        FocusLayer.Visibility = Visibility.Visible;
        FocusLayer.IsHitTestVisible = isFocusing;
        if (_isPlaying)
            PlaybackStatus.Text = PlayingStatus;
        SelectAudioForFocus();

        if (_sessionActive)
        {
            // O outro vídeo volta esmaecido até alcançar a posição atual.
            if (!isFocusing)
            {
                var other = isMovingA ? VideoBFrame : VideoAFrame;
                if (!(isMovingA ? _laneB : _laneA).IsLive)
                    other.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, TimeSpan.Zero));
            }

            SwitchLanes();
        }

        // Só transformações: a imagem continua tocando e o layout não é recalculado a cada quadro.
        FocusLayer.UpdateLayout();
        var (scale, offsetX, offsetY) = GetFocusStart(view);
        if (isFocusing && view.Visibility == Visibility.Visible)
        {
            FocusScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            FocusScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            FocusOffset.BeginAnimation(TranslateTransform.XProperty, null);
            FocusOffset.BeginAnimation(TranslateTransform.YProperty, null);
            FocusScale.ScaleX = FocusScale.ScaleY = scale;
            FocusOffset.X = offsetX;
            FocusOffset.Y = offsetY;
        }

        // Escondido, e não removido, para manter a posição de onde a imagem sai e para onde volta.
        VideoAFrame.Visibility = isMovingA ? Visibility.Hidden : Visibility.Visible;
        VideoBFrame.Visibility = isMovingA ? Visibility.Visible : Visibility.Hidden;

        Animate(FocusScale, ScaleTransform.ScaleXProperty, isFocusing ? 1 : scale);
        Animate(FocusScale, ScaleTransform.ScaleYProperty, isFocusing ? 1 : scale);
        Animate(FocusOffset, TranslateTransform.XProperty, isFocusing ? 0 : offsetX);
        Animate(FocusOffset, TranslateTransform.YProperty, isFocusing ? 0 : offsetY);
        FocusBackdrop.BeginAnimation(OpacityProperty, CreateAnimation(isFocusing ? 1 : 0));
        FocusBar.BeginAnimation(OpacityProperty, CreateAnimation(isFocusing ? 1 : 0));

        await Task.Delay(TransitionLength + TimeSpan.FromMilliseconds(40));
        if (transition != _transition)
            return;

        if (isFocusing)
        {
            // Só agora o outro vídeo, já encoberto, deixa de ser decodificado.
            (isMovingA ? _laneB : _laneA).Stop();
        }
        else
        {
            _transitionLane = null;
            view.Visibility = Visibility.Visible;
            FocusLayer.Visibility = Visibility.Hidden;
        }
    }

    /// <summary>Transformação que coloca a imagem maximizada exatamente sobre a do painel.</summary>
    private (double Scale, double OffsetX, double OffsetY) GetFocusStart(FrameworkElement view)
    {
        if (FocusImage.ActualWidth <= 0 || view.ActualWidth <= 0)
            return (1, 0, 0);

        var target = view.TransformToVisual(FocusLayer).Transform(new System.Windows.Point());
        var origin = VisualTreeHelper.GetOffset(FocusImage);
        var host = FocusImageHost.TransformToVisual(FocusLayer).Transform(new System.Windows.Point());
        return (
            view.ActualWidth / FocusImage.ActualWidth,
            target.X - host.X - origin.X,
            target.Y - host.Y - origin.Y);
    }

    private static void Animate(Animatable target, DependencyProperty property, double value) =>
        target.BeginAnimation(property, CreateAnimation(value));

    private static DoubleAnimation CreateAnimation(double value) => new(value, TransitionLength)
    {
        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
    };

    private void MaximizeA_Click(object sender, RoutedEventArgs e) => SetFocusedLane(_laneA);

    private void MaximizeB_Click(object sender, RoutedEventArgs e) => SetFocusedLane(_laneB);

    private void Restore_Click(object sender, RoutedEventArgs e) => SetFocusedLane(null);

    private void VideoA_MouseDown(object sender, MouseButtonEventArgs e) => ToggleOnDoubleClick(e, _laneA);

    private void VideoB_MouseDown(object sender, MouseButtonEventArgs e) => ToggleOnDoubleClick(e, _laneB);

    private void FocusImage_MouseDown(object sender, MouseButtonEventArgs e) => ToggleOnDoubleClick(e, null);

    private void ToggleOnDoubleClick(MouseButtonEventArgs e, ComparisonLane? lane)
    {
        if (e.ClickCount == 2)
            SetFocusedLane(lane);
    }

    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _focusedLane is not null)
        {
            SetFocusedLane(null);
            e.Handled = true;
        }

        base.OnPreviewKeyDown(e);
    }

    /// <summary>Com o som ligado, ouve-se o vídeo maximizado; ao restaurar, volta a escolha anterior.</summary>
    private void SelectAudioForFocus()
    {
        AudioOptionA.IsEnabled = _focusedLane != _laneB;
        AudioOptionB.IsEnabled = _focusedLane != _laneA;
        if (AudioSelector.SelectedIndex == 0)
            return;

        if (_focusedLane is not null)
        {
            _audioSelectionBeforeFocus = AudioSelector.SelectedIndex;
            AudioSelector.SelectedIndex = _focusedLane == _laneA ? 1 : 2;
        }
        else if (_audioSelectionBeforeFocus != 0)
        {
            AudioSelector.SelectedIndex = _audioSelectionBeforeFocus;
            _audioSelectionBeforeFocus = 0;
        }
    }

    private void AudioSelector_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        s_audioSelection = AudioSelector.SelectedIndex;
        VolumeSlider.IsEnabled = s_audioSelection != 0;
        if (_sessionActive)
            _ = RestartAudioAsync();
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        s_volume = e.NewValue;
        _audio.Volume = e.NewValue;
    }

    /// <summary>Abre o som escolhido na posição atual; ele se ajusta sozinho ao relógio da imagem.</summary>
    private async Task RestartAudioAsync()
    {
        int request = ++_audioRequest;
        await _audioGate.WaitAsync();
        try
        {
            if (request != _audioRequest)
                return;

            await _audio.StopAsync();
            if (request != _audioRequest || AudioSelector.SelectedIndex <= 0)
                return;

            var lane = AudioSelector.SelectedIndex == 1 ? _laneA : _laneB;
            await _audio.StartAsync(lane.Path, _playbackPosition);
        }
        catch (Exception ex)
        {
            PlaybackStatus.Text = $"Não foi possível abrir o som: {ex.Message}";
        }
        finally
        {
            _audioGate.Release();
        }
    }

    private async Task StopAudioAsync()
    {
        _audioRequest++;
        await _audioGate.WaitAsync();
        try
        {
            await _audio.StopAsync();
        }
        finally
        {
            _audioGate.Release();
        }
    }

    private void PlaybackSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // A barra inteira responde, e não só o marcador: clicar já posiciona e inicia o arraste.
        PlaybackSlider.Focus();
        PlaybackSlider.CaptureMouse();
        BeginScrub(e.GetPosition(PlaybackSlider).X);
        e.Handled = true;
    }

    private void PlaybackSlider_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (PlaybackSlider.IsMouseCaptured)
            ScrubTo(e.GetPosition(PlaybackSlider).X);
    }

    private void PlaybackSlider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e) =>
        PlaybackSlider.ReleaseMouseCapture();

    private async void PlaybackSlider_LostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e) =>
        await SeekBothAsync();

    private void BeginScrub(double x)
    {
        _isScrubbing = true;
        _resumeAfterScrub = _isPlaying;
        ScrubTo(x);
    }

    private void ScrubTo(double x)
    {
        const double thumbWidth = 11;
        double ratio = (x - thumbWidth / 2) / Math.Max(1, PlaybackSlider.ActualWidth - thumbWidth);
        PlaybackSlider.Value = Math.Clamp(ratio, 0, 1) * PlaybackSlider.Maximum;
        CurrentTimeText.Text = FormatTime(TimeSpan.FromSeconds(PlaybackSlider.Value));
        _ = PreviewScrubAsync();
    }

    /// <summary>Mostra a posição do arraste. Uma busca por vez: as intermediárias são puladas.</summary>
    private async Task PreviewScrubAsync()
    {
        if (_isScrubPreviewRunning)
            return;

        _isScrubPreviewRunning = true;
        try
        {
            double shown = double.NaN;
            while (_isScrubbing && PlaybackSlider.Value != shown)
            {
                shown = PlaybackSlider.Value;
                await StartPlaybackAsync(GetScrubPosition(), false);

                // A renderização para sozinha depois de mostrar o quadro.
                var waiting = Stopwatch.StartNew();
                while (_isScrubbing && _isRendering && waiting.Elapsed < TimeSpan.FromSeconds(3))
                    await Task.Delay(10);
            }
        }
        finally
        {
            _isScrubPreviewRunning = false;
        }
    }

    /// <summary>No último instante pode não haver mais nenhum quadro.</summary>
    private TimeSpan GetScrubPosition() => TimeSpan.FromSeconds(Math.Clamp(
        PlaybackSlider.Value, 0, Math.Max(0, _commonDuration.TotalSeconds - 0.1)));
    private void PlaybackSlider_PreviewKeyDown(
        object sender,
        System.Windows.Input.KeyEventArgs e)
    {
        if (_isScrubbing ||
            e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down or
                Key.PageUp or Key.PageDown or Key.Home or Key.End))
        {
            return;
        }

        _isScrubbing = true;
        _resumeAfterScrub = _isPlaying;
    }

    private async void PlaybackSlider_PreviewKeyUp(
        object sender,
        System.Windows.Input.KeyEventArgs e) =>
        await SeekBothAsync();

    private async Task SeekBothAsync()
    {
        if (!_isScrubbing)
            return;

        _isScrubbing = false;
        await StartPlaybackAsync(GetScrubPosition(), _resumeAfterScrub);
    }

    private static string FormatTime(TimeSpan time) =>
        time.TotalHours >= 1
            ? time.ToString(@"h\:mm\:ss")
            : time.ToString(@"mm\:ss");

    private void SkipToNext_Click(object sender, RoutedEventArgs e)
    {
        ContinueToNext = true;
        DialogResult = true;
    }

    private void SetDeleteButtonsEnabled(bool enabled)
    {
        DeleteVideoAButton.IsEnabled = enabled;
        DeleteVideoBButton.IsEnabled = enabled;
        FocusDeleteButton.IsEnabled = enabled;
    }

    private async void DeleteVideo_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: VideoFile videoToDelete })
            return;

        if (!VideoDeletion.Shared.Confirm(this, [videoToDelete]))
            return;

        SetDeleteButtonsEnabled(false);

        try
        {
            await StopPlaybackAsync();
            VideoDeletion.Shared.Delete(videoToDelete);

            DeletedVideo = videoToDelete;
            ContinueToNext = true;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            PlaybackStatus.Text = $"Não foi possível enviar o arquivo à Lixeira: {ex.Message}";
            System.Windows.MessageBox.Show(
                this,
                PlaybackStatus.Text,
                "Falha ao remover arquivo",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            SetDeleteButtonsEnabled(true);
        }
    }

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_isPlaying)
            return;

        // Pausado: os processos seguem prontos, então a retomada é imediata.
        if (_sessionActive)
        {
            _isPlaying = true;
            PlaybackStatus.Text = PlayingStatus;
            SetRendering(true);
            return;
        }

        await StartPlaybackAsync(
            _playbackPosition >= _commonDuration ? TimeSpan.Zero : _playbackPosition,
            true);
    }

    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        if (!_isPlaying)
            return;

        // Com a fila cheia o FFmpeg fica bloqueado e não consome CPU.
        _isPlaying = false;
        PlaybackStatus.Text = "Reprodução pausada.";
    }

    private async void Restart_Click(object sender, RoutedEventArgs e) =>
        await StartPlaybackAsync(TimeSpan.Zero, true);

    private async void Close_Click(object sender, RoutedEventArgs e)
    {
        await StopPlaybackAsync();
        Close();
    }
}
