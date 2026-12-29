using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VideoDuplicateFinder.Models;
using VideoDuplicateFinder.Services;

namespace VideoDuplicateFinder.ViewModels;

public sealed partial class UpscaleItem(VideoFile video) : ObservableObject
{
    public VideoFile Video { get; } = video;

    [ObservableProperty]
    private byte[]? thumbnail;
}

public partial class UpscaleViewModel : ObservableObject
{
    private const double DefaultRangeSeconds = 10;
    private const double MinimumRangeSeconds = 1;
    private static readonly string SampleDirectory =
        Path.Combine(Path.GetTempPath(), "VideoDuplicateFinder_amostras");

    private readonly VideoScannerService _scanner = new();
    private readonly RealEsrganService _realEsrgan = new();
    private readonly CancellationTokenSource _installCancellation = new();
    private readonly UpscaleService _upscaler;
    private CancellationTokenSource? _loadCancellation;
    private CancellationTokenSource? _previewCancellation;
    private CancellationTokenSource? _stillCancellation;
    private CancellationTokenSource? _exportCancellation;
    private readonly LoopPreview _loop = new();
    private Task? _exportTask;
    private RenderedClip? _rendered;
    private bool _isAdjustingRange;
    private bool _isDraggingRange;
    private bool _rangeMovedInDrag;

    /// <summary>Trecho já processado; vale enquanto vídeo, intervalo e opções forem os mesmos.</summary>
    private sealed record RenderedClip(string VideoPath, double Start, double End, UpscaleOptions Options, string File);

    public UpscaleViewModel()
    {
        _upscaler = new UpscaleService(_realEsrgan);
        _loop.PositionChanged += position => PlaybackSeconds = RangeStart + position.TotalSeconds;
        _loop.Failed += message => PreviewMessage = $"Não foi possível reproduzir o trecho: {message}";
    }

    public ObservableCollection<UpscaleItem> Videos { get; } = [];

    public IReadOnlyList<UpscaleTarget> Targets => UpscaleTarget.All;

    public IReadOnlyList<UpscaleMethod> Methods => UpscaleMethod.All;

    public IReadOnlyList<UpscaleFrameRate> FrameRates => UpscaleFrameRate.All;

    public IReadOnlyList<UpscaleEncoder> Encoders => UpscaleEncoder.All;

    [ObservableProperty]
    private string location = string.Empty;

    [ObservableProperty]
    private bool includeSubfolders;

    [ObservableProperty]
    private bool isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(DurationSeconds), nameof(OutputInfo))]
    [NotifyCanExecuteChangedFor(nameof(RenderClipCommand), nameof(SelectWholeVideoCommand))]
    private UpscaleItem? selectedItem;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutputInfo))]
    [NotifyCanExecuteChangedFor(nameof(RenderClipCommand))]
    private UpscaleTarget target = UpscaleTarget.All[0];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutputInfo), nameof(CanExport), nameof(NeedsInstall))]
    [NotifyCanExecuteChangedFor(nameof(RenderClipCommand))]
    private UpscaleMethod method = UpscaleMethod.All[0];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutputInfo), nameof(CanExport))]
    [NotifyCanExecuteChangedFor(nameof(RenderClipCommand))]
    private UpscaleFrameRate frameRate = UpscaleFrameRate.All[0];

    [ObservableProperty]
    private UpscaleEncoder encoder = UpscaleEncoder.All[0];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RangeStartText), nameof(RangeInfo), nameof(ProcessLabel))]
    private double rangeStart;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RangeEndText), nameof(RangeInfo), nameof(ProcessLabel))]
    private double rangeEnd;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlaybackText))]
    private double playbackSeconds;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayLabel))]
    private bool isPlaying = true;

    /// <summary>Mostra cada pixel do resultado; exige o quadro pausado em resolução completa.</summary>
    [ObservableProperty]
    private bool showActualSize;

    [ObservableProperty]
    private string previewNotice = string.Empty;

    [ObservableProperty]
    private ImageSource? previewBefore;

    [ObservableProperty]
    private BitmapSource? previewAfter;

    [ObservableProperty]
    private string previewMessage = "Selecione um vídeo na lista para ver a prévia.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExport), nameof(IsIdle), nameof(IsSelecting), nameof(IsReviewing))]
    [NotifyCanExecuteChangedFor(nameof(RenderClipCommand), nameof(CancelExportCommand), nameof(SelectWholeVideoCommand))]
    private bool isExporting;

    [ObservableProperty]
    private double exportProgress;

    [ObservableProperty]
    private string statusMessage = "Informe uma pasta ou o caminho de um vídeo.";

    public bool HasSelection => SelectedItem is not null;

    /// <summary>Vídeo, trecho e opções ficam travados durante o processamento.</summary>
    public bool IsIdle => !IsExporting;

    /// <summary>Etapa de escolha: só o original toca e nada é processado.</summary>
    public bool IsSelecting => IsIdle && !HasResult;

    /// <summary>Etapa de comparação: o trecho atual já foi processado.</summary>
    public bool IsReviewing => IsIdle && HasResult;

    public bool HasResult => SelectedItem is { Video: var video } && FindRendered(video) is not null;

    /// <summary>O MKV preserva legendas e áudio de um original MKV; os demais viram MP4.</summary>
    public string ResultExtension =>
        SelectedItem?.Video.Extension.Equals(".mkv", StringComparison.OrdinalIgnoreCase) == true ? ".mkv" : ".mp4";

    public double DurationSeconds => Math.Max(MinimumRangeSeconds, SelectedItem?.Video.Duration.TotalSeconds ?? 0);

    public string RangeStartText
    {
        get => FormatTime(RangeStart);
        set
        {
            if (TryParseTime(value, out double seconds))
                RangeStart = Math.Min(seconds, DurationSeconds);
            OnPropertyChanged();
        }
    }

    public string RangeEndText
    {
        get => FormatTime(RangeEnd);
        set
        {
            if (TryParseTime(value, out double seconds))
                RangeEnd = Math.Min(seconds, DurationSeconds);
            OnPropertyChanged();
        }
    }

    public string RangeInfo => IsWholeVideo ? "Vídeo inteiro" : $"Trecho de {FormatTime(RangeEnd - RangeStart)}";

    public string PlaybackText => FormatTime(PlaybackSeconds);

    public string PlayLabel => IsPlaying ? "Ⅱ Pausar" : "▶ Reproduzir";

    public string ProcessLabel => IsWholeVideo ? "Processar vídeo inteiro" : "Processar trecho";

    public bool IsWholeVideo => RangeStart < 0.05 && RangeEnd > DurationSeconds - 0.05;

    /// <summary>Complemento do nome do arquivo que identifica o trecho.</summary>
    public string RangeFileSuffix => IsWholeVideo
        ? string.Empty
        : $"_{FormatTime(RangeStart).Replace(':', '-')}_a_{FormatTime(RangeEnd).Replace(':', '-')}";

    public bool CanExport => !IsExporting && !NeedsInstall && GetSizeProblem() is null;

    /// <summary>O tratamento escolhido usa IA, mas o Real-ESRGAN ainda não foi baixado.</summary>
    public bool NeedsInstall => Method.AiModel is not null && !_realEsrgan.IsInstalled;

    public string InstallLabel => $"Baixar Real-ESRGAN ({RealEsrganService.DownloadMegabytes} MB)";

    public string OutputInfo
    {
        get
        {
            if (SelectedItem is not { Video: var video })
                return string.Empty;
            if (GetSizeProblem() is { } problem)
                return $"{video.Resolution}  •  {problem}";
            var (width, height) = Target.GetOutputSize(video.Width, video.Height);
            return $"{video.Resolution}  →  {width}x{height}{(FrameRate.IsInterpolated ? "  •  60 fps" : string.Empty)}";
        }
    }

    public UpscaleOptions Options => new(Target, Method, Encoder, FrameRate);

    partial void OnSelectedItemChanged(UpscaleItem? value)
    {
        OnPropertyChanged(nameof(CanExport));
        PreviewBefore = null;
        PreviewAfter = null;

        SetRange(0, Math.Min(DefaultRangeSeconds, DurationSeconds));
        RestartLoop();
    }

    private void SetRange(double start, double end)
    {
        _isAdjustingRange = true;
        RangeStart = start;
        RangeEnd = end;
        _isAdjustingRange = false;
        RenderClipCommand.NotifyCanExecuteChanged();
    }

    partial void OnRangeStartChanged(double value)
    {
        if (_isAdjustingRange)
            return;

        // O início empurra o fim quando o alcança, e vice-versa.
        double start = Math.Clamp(value, 0, DurationSeconds - MinimumRangeSeconds);
        double end = RangeEnd - start >= MinimumRangeSeconds
            ? RangeEnd
            : Math.Min(DurationSeconds, start + DefaultRangeSeconds);
        SetRange(start, end);
        ApplyRange();
    }

    partial void OnRangeEndChanged(double value)
    {
        if (_isAdjustingRange)
            return;

        double end = Math.Clamp(value, MinimumRangeSeconds, DurationSeconds);
        double start = end - RangeStart >= MinimumRangeSeconds
            ? RangeStart
            : Math.Max(0, end - DefaultRangeSeconds);
        SetRange(start, end);
        ApplyRange();
    }

    public void BeginRangeDrag()
    {
        _isDraggingRange = true;
        _rangeMovedInDrag = false;
    }

    /// <summary>O vídeo só é recarregado quando a alça é solta.</summary>
    public void EndRangeDrag()
    {
        _isDraggingRange = false;
        if (_rangeMovedInDrag)
            RestartLoop();
    }

    private void ApplyRange()
    {
        if (!_isDraggingRange)
        {
            RestartLoop();
            return;
        }

        _rangeMovedInDrag = true;
        _previewCancellation?.Cancel();
        _stillCancellation?.Cancel();
        _loop.SetPaused(true);
        PlaybackSeconds = RangeStart;
    }

    private void RestartLoop()
    {
        PlaybackSeconds = RangeStart;
        if (IsIdle && !HasResult && ExportProgress > 0)
        {
            // O andamento anterior não vale para a nova seleção.
            ExportProgress = 0;
            StatusMessage = "Selecione o trecho e clique em processar.";
        }
        ShowActualSize = false;
        IsPlaying = true;
        _ = RefreshPreviewAsync();
    }

    partial void OnShowActualSizeChanged(bool value)
    {
        if (value == IsPlaying)
            TogglePlay();
    }

    [RelayCommand]
    private void TogglePlay()
    {
        IsPlaying = !IsPlaying;
        if (IsPlaying)
        {
            // Continua de onde parou; o quadro em resolução completa dá lugar ao loop.
            ShowActualSize = false;
            _stillCancellation?.Cancel();
            PreviewBefore = _loop.Before;
            PreviewAfter = _loop.After;
            UpdateNotice();
            _loop.SetPaused(false);
            return;
        }

        _loop.SetPaused(true);
        if (HasResult)
            _ = ShowStillAsync();
    }

    private bool CanSelectWholeVideo() => HasSelection && IsIdle;

    [RelayCommand(CanExecute = nameof(CanSelectWholeVideo))]
    private void SelectWholeVideo()
    {
        SetRange(0, DurationSeconds);
        RestartLoop();
    }

    partial void OnTargetChanged(UpscaleTarget value) => OnOptionsChanged();

    partial void OnFrameRateChanged(UpscaleFrameRate value) => OnOptionsChanged();

    partial void OnMethodChanged(UpscaleMethod value) => OnOptionsChanged();

    partial void OnEncoderChanged(UpscaleEncoder value) => OnOptionsChanged();

    /// <summary>Mudar opções nunca processa nada; no máximo mostra ou esconde um resultado pronto.</summary>
    private void OnOptionsChanged()
    {
        NotifyStage();
        bool showsResult = PreviewAfter is not null;
        if (HasResult != showsResult)
            RestartLoop();
        else
            UpdateNotice();
    }

    private void NotifyStage()
    {
        OnPropertyChanged(nameof(CanExport));
        OnPropertyChanged(nameof(HasResult));
        OnPropertyChanged(nameof(IsSelecting));
        OnPropertyChanged(nameof(IsReviewing));
        RenderClipCommand.NotifyCanExecuteChanged();
    }

    private void UpdateNotice()
    {
        if (!HasSelection || HasResult)
            PreviewNotice = string.Empty;
        else if (IsExporting)
            PreviewNotice = "Processando. Cancele para voltar a selecionar o trecho.";
        else if (GetSizeProblem() is { } problem)
            PreviewNotice = problem;
        else if (NeedsInstall)
            PreviewNotice = "Este tratamento usa o Real-ESRGAN. Baixe-o uma única vez no botão acima.";
        else
            PreviewNotice = $"Original. Escolha o trecho e clique em \"{ProcessLabel}\".";
    }

    partial void OnIsExportingChanged(bool value) => UpdateNotice();
    private string? GetSizeProblem()
    {
        if (SelectedItem is not { Video: var video })
            return "Nenhum vídeo selecionado.";
        if (video.Width <= 0 || video.Height <= 0)
            return "Resolução do vídeo desconhecida.";
        var (width, height) = Target.GetOutputSize(video.Width, video.Height);
        if (Math.Max(width, height) > UpscaleTarget.MaxDimension)
            return $"O resultado passaria de {UpscaleTarget.MaxDimension} pixels. Escolha uma opção menor.";
        if (Method.AiModel is { } model &&
            Math.Max(video.Width, video.Height) * model.GetScale(Target, video.Width, video.Height)
                > UpscaleTarget.MaxDimension)
        {
            return "O vídeo é grande demais para esta IA. Escolha outro tratamento.";
        }

        if (Target.KeepsResolution)
        {
            return FrameRate.IsInterpolated || Method.AiModel is not null
                ? null
                : "Escolha uma resolução maior, 60 fps ou um tratamento com IA.";
        }

        return Math.Min(width, height) <= Math.Min(video.Width, video.Height)
            ? "O vídeo já tem essa resolução ou maior. Escolha uma opção maior."
            : null;
    }

    [RelayCommand]
    private async Task InstallAiAsync()
    {
        try
        {
            var progress = new Progress<double>(percent =>
            {
                if (NeedsInstall)
                    ReportLoad($"Baixando Real-ESRGAN: {percent:F0}%");
            });
            ReportLoad("Baixando Real-ESRGAN...");
            var token = _installCancellation.Token;
            await Task.Run(() => _realEsrgan.InstallAsync(progress, token), token);
            ReportLoad("Real-ESRGAN instalado.");
        }
        catch (OperationCanceledException) when (_installCancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            ReportLoad($"Não foi possível instalar o Real-ESRGAN: {ex.Message}");
        }

        OnPropertyChanged(nameof(NeedsInstall));
        NotifyStage();
        UpdateNotice();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoadAsync()
    {
        // Aceita também o caminho de um arquivo, com ou sem aspas.
        string path = Location.Trim().Trim('"');
        string? fileToSelect = File.Exists(path) ? Path.GetFullPath(path) : null;
        string? folder = fileToSelect is null ? path : Path.GetDirectoryName(fileToSelect);
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            StatusMessage = "Localização não encontrada. Informe uma pasta ou o caminho de um vídeo.";
            return;
        }

        _loadCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        _loadCancellation = cancellation;
        var token = cancellation.Token;

        SelectedItem = null;
        Videos.Clear();
        IsLoading = true;
        ReportLoad("Procurando vídeos...");

        try
        {
            var progress = new Progress<(int Processed, int Total, string Current)>(report =>
            {
                if (!token.IsCancellationRequested && Videos.Count == 0)
                    ReportLoad($"Lendo vídeos {report.Processed}/{report.Total}...");
            });
            bool includeSubfolders = IncludeSubfolders;
            var found = await Task.Run(
                () => _scanner.ScanFolderAsync(folder, includeSubfolders, progress, token), token);
            token.ThrowIfCancellationRequested();

            foreach (var video in found.OrderBy(v => v.FullPath, StringComparer.CurrentCultureIgnoreCase))
                Videos.Add(new UpscaleItem(video));

            if (fileToSelect is not null)
            {
                SelectedItem = Videos.FirstOrDefault(item => string.Equals(
                    item.Video.FullPath, fileToSelect, StringComparison.OrdinalIgnoreCase));
            }

            string summary = Videos.Count switch
            {
                0 => "Nenhum vídeo encontrado nesta localização.",
                1 => "1 vídeo encontrado.",
                _ => $"{Videos.Count} vídeos encontrados."
            };
            ReportLoad(summary);

            await Parallel.ForEachAsync(
                Videos.ToList(),
                new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = token },
                async (item, itemToken) =>
                {
                    try
                    {
                        item.Thumbnail = await _upscaler.GetThumbnailAsync(item.Video, itemToken);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // Sem miniatura, o vídeo continua disponível na lista.
                        Debug.WriteLine($"Miniatura indisponível para {item.Video.FullPath}: {ex.Message}");
                    }
                });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ReportLoad($"Não foi possível listar os vídeos: {ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(_loadCancellation, cancellation))
                IsLoading = false;
        }
    }

    // O andamento da conversão tem prioridade na barra de status.
    private void ReportLoad(string message)
    {
        if (!IsExporting)
            StatusMessage = message;
    }

    private async Task RefreshPreviewAsync()
    {
        _previewCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        _previewCancellation = cancellation;
        var token = cancellation.Token;
        _stillCancellation?.Cancel();
        NotifyStage();
        _loop.SetPaused(true);

        if (SelectedItem is not { Video: var video })
        {
            _ = _loop.Stop();
            PreviewNotice = string.Empty;
            PreviewMessage = "Selecione um vídeo na lista para ver a prévia.";
            return;
        }

        if (video.Width <= 0 || video.Height <= 0)
        {
            _ = _loop.Stop();
            PreviewNotice = string.Empty;
            PreviewMessage = GetSizeProblem() ?? string.Empty;
            return;
        }

        try
        {
            await StartLoopAsync(video, token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            PreviewBefore = null;
            PreviewAfter = null;
            PreviewMessage = $"Não foi possível gerar a prévia: {ex.Message}";
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Prévia descartada: {ex.Message}");
        }
    }

    private async Task StartLoopAsync(VideoFile video, CancellationToken token)
    {
        // Agrupa mudanças rápidas, como arrastar os seletores.
        await Task.Delay(250, token);

        var options = Options;
        string? rendered = FindRendered(video)?.File;
        var start = TimeSpan.FromSeconds(RangeStart);
        var length = TimeSpan.FromSeconds(RangeEnd - RangeStart);
        var (before, after) = await Task.Run(
            () => _upscaler.GetLoopStreamsAsync(
                video, start, length, options, rendered, token), token);
        token.ThrowIfCancellationRequested();

        _loop.Start(before, after, length);
        _loop.SetPaused(!IsPlaying);
        PreviewBefore = _loop.Before;
        PreviewAfter = _loop.After;
        PreviewMessage = string.Empty;
        UpdateNotice();
    }

    /// <summary>Mostra o quadro pausado em resolução completa, lido do trecho já processado.</summary>
    private async Task ShowStillAsync()
    {
        if (SelectedItem is not { Video: var video } || FindRendered(video) is not { } clip)
            return;

        _stillCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        _stillCancellation = cancellation;
        var token = cancellation.Token;

        // O último instante pode não ter mais nenhum quadro.
        double offset = Math.Clamp(PlaybackSeconds - RangeStart, 0, Math.Max(0, RangeEnd - RangeStart - 0.3));
        var position = TimeSpan.FromSeconds(RangeStart + offset);
        try
        {
            var (before, after) = await Task.Run(async () =>
            {
                var images = await _upscaler.GetStillAsync(
                    video, position, clip.File, TimeSpan.FromSeconds(offset), token);
                return (Decode(images.Before), Decode(images.After));
            }, token);
            token.ThrowIfCancellationRequested();
            PreviewBefore = before;
            PreviewAfter = after;
        }
        catch (Exception ex)
        {
            // O quadro do loop continua na tela.
            if (!token.IsCancellationRequested)
                PreviewNotice = $"Não foi possível abrir o quadro em resolução completa: {ex.Message}";
        }
    }
    private RenderedClip? FindRendered(VideoFile video) =>
        _rendered is { } clip &&
        clip.VideoPath == video.FullPath &&
        clip.Start == RangeStart &&
        clip.End == RangeEnd &&
        clip.Options == Options &&
        File.Exists(clip.File)
            ? clip
            : null;

    /// <summary>Evita gastar processamento enquanto outra aba está à frente.</summary>
    public void SetPreviewVisible(bool visible) => _loop.SetSuspended(!visible);

    private static string FormatTime(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)time.TotalHours:D2}:{time:mm\\:ss}";
    }

    /// <summary>Aceita segundos, mm:ss ou hh:mm:ss.</summary>
    private static bool TryParseTime(string? text, out double seconds)
    {
        seconds = 0;
        string[] parts = (text ?? string.Empty).Trim().Replace(',', '.').Split(':');
        if (parts.Length > 3)
            return false;

        foreach (string part in parts)
        {
            if (!double.TryParse(
                    part,
                    System.Globalization.NumberStyles.AllowDecimalPoint,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out double value))
            {
                return false;
            }

            seconds = seconds * 60 + value;
        }

        return true;
    }

    private static BitmapSource Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }

    private bool CanRenderClip() => CanExport && !HasResult;

    /// <summary>Processa o trecho escolhido e passa para a comparação.</summary>
    [RelayCommand(CanExecute = nameof(CanRenderClip))]
    private async Task RenderClipAsync()
    {
        if (SelectedItem is not { Video: var video })
            return;

        string file = Path.Combine(SampleDirectory, $"amostra_{Guid.NewGuid():N}{ResultExtension}");
        try
        {
            Directory.CreateDirectory(SampleDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"Não foi possível iniciar o processamento: {ex.Message}";
            return;
        }

        var clip = new RenderedClip(video.FullPath, RangeStart, RangeEnd, Options, file);
        if (!await RunExportAsync(video, file, ProcessLabel.Replace("Processar", "Processando")))
            return;

        string? previousFile = _rendered?.File;
        _rendered = clip;
        StatusMessage = "Pronto. Compare o resultado e salve, ou selecione outro trecho.";
        RestartLoop();
        if (previousFile is not null)
            TryDeleteFile(previousFile);
    }

    /// <summary>Descarta o resultado e volta à escolha do trecho.</summary>
    [RelayCommand]
    private async Task DiscardResultAsync()
    {
        string? file = _rendered?.File;
        _rendered = null;
        StatusMessage = "Selecione o trecho e clique em processar.";

        // O FFmpeg do loop precisa liberar o arquivo antes da remoção.
        var closed = _loop.Stop();
        RestartLoop();
        await closed;
        if (file is not null)
            TryDeleteFile(file);
    }

    /// <summary>Salva o resultado já processado.</summary>
    public async Task SaveResultAsync(string outputPath)
    {
        if (SelectedItem is not { Video: var video } || FindRendered(video) is not { } clip)
            return;

        if (!Path.GetExtension(outputPath).Equals(ResultExtension, StringComparison.OrdinalIgnoreCase))
            outputPath += ResultExtension;
        if (string.Equals(Path.GetFullPath(outputPath), video.FullPath, StringComparison.OrdinalIgnoreCase))
        {
            StatusMessage = "Escolha um arquivo diferente do original.";
            return;
        }

        try
        {
            StatusMessage = "Salvando...";
            await Task.Run(() => File.Copy(clip.File, outputPath, overwrite: true));
            StatusMessage = $"Salvo: {outputPath}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"Falha ao salvar: {ex.Message}";
        }
    }
    private async Task<bool> RunExportAsync(
        VideoFile video,
        string outputPath,
        string label)
    {
        var start = TimeSpan.FromSeconds(IsWholeVideo ? 0 : RangeStart);
        TimeSpan? length = IsWholeVideo ? null : TimeSpan.FromSeconds(RangeEnd - RangeStart);
        IsExporting = true;
        ExportProgress = 0;
        StatusMessage = $"{label}...";
        using var cancellation = new CancellationTokenSource();
        _exportCancellation = cancellation;

        try
        {
            var clock = Stopwatch.StartNew();
            var progress = new Progress<double>(percent =>
            {
                if (_exportCancellation != cancellation || cancellation.IsCancellationRequested)
                    return;

                ExportProgress = percent;
                string remaining = string.Empty;
                if (percent > 0 && clock.Elapsed.TotalSeconds > 5)
                {
                    var time = TimeSpan.FromSeconds(clock.Elapsed.TotalSeconds * (100 - percent) / percent);
                    remaining = $" – faltam {(int)time.TotalHours:D2}:{time:mm\\:ss}";
                }

                StatusMessage = $"{label}: {percent:F1}%{remaining}";
            });

            var options = Options;
            var task = Task.Run(() => _upscaler.UpscaleAsync(
                video, outputPath, options, start, length, progress, cancellation.Token));
            _exportTask = task;
            await task;
            ExportProgress = 100;
            return true;
        }
        catch (OperationCanceledException)
        {
            ExportProgress = 0;
            StatusMessage = "Processamento cancelado. Selecione o trecho novamente.";
            return false;
        }
        catch (Exception ex)
        {
            ExportProgress = 0;
            StatusMessage = $"Falha no processamento: {ex.Message}";
            return false;
        }
        finally
        {
            _exportCancellation = null;
            _exportTask = null;
            IsExporting = false;
        }
    }

    [RelayCommand(CanExecute = nameof(IsExporting))]
    private void CancelExport()
    {
        StatusMessage = "Cancelando...";
        _exportCancellation?.Cancel();
    }

    /// <summary>Encerra os processos do FFmpeg e aguarda a remoção do arquivo parcial.</summary>
    public void Shutdown()
    {
        _installCancellation.Cancel();
        _loadCancellation?.Cancel();
        _previewCancellation?.Cancel();
        _stillCancellation?.Cancel();
        _exportCancellation?.Cancel();
        var loopClosed = _loop.Stop();
        try
        {
            loopClosed.Wait(TimeSpan.FromSeconds(3));
            _exportTask?.Wait(TimeSpan.FromSeconds(5));
        }
        catch (AggregateException)
        {
            // Cancelamento esperado.
        }

        if (_rendered is not null)
            TryDeleteFile(_rendered.File);
    }

    private static void TryDeleteFile(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Prévia temporária não removida: {ex.Message}");
        }
    }
}
