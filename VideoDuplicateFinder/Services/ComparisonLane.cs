using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VideoDuplicateFinder.Services;

/// <summary>
/// Um dos vídeos da comparação. Uma nova decodificação, em outra resolução ou depois de uma
/// parada, é aberta alguns instantes à frente e só substitui a atual quando a alcança, sem pausa.
/// Deve ser usada na thread da interface.
/// </summary>
public sealed class ComparisonLane(string path)
{
    private readonly List<Task> _closing = [];
    private Track? _current;
    private Track? _next;
    private int _version;

    public event Action<string>? Failed;

    /// <summary>Uma imagem diferente passou a receber os quadros.</summary>
    public event Action<ImageSource>? ImageChanged;

    public string Path => path;

    /// <summary>Acompanha a reprodução; falso quando está parado no último quadro.</summary>
    public bool IsLive => _current is not null;

    public bool IsSwitching => _next is not null;

    /// <summary>Recomeça em <paramref name="position"/>; a reprodução espera por este vídeo.</summary>
    public async Task RestartAsync(TimeSpan position, int width, int height)
    {
        Stop();
        await Task.WhenAll(_closing.ToList());
        _closing.RemoveAll(task => task.IsCompleted);

        int version = _version;
        var track = new Track(path, position, width, height, OnFailed);
        try
        {
            await track.StartAsync();
        }
        catch
        {
            await track.CloseAsync();
            throw;
        }

        if (version == _version)
            _current = track;
        else
            Close(track);
    }

    /// <summary>Prepara a troca de resolução, ou a volta de um vídeo parado, em <paramref name="position"/>.</summary>
    public void SwitchAt(TimeSpan position, int width, int height)
    {
        CancelSwitch();
        _closing.RemoveAll(task => task.IsCompleted);
        _closing.Add(OpenNextAsync(++_version, new Track(path, position, width, height, OnFailed)));
    }

    private async Task OpenNextAsync(int version, Track track)
    {
        try
        {
            await track.StartAsync();
        }
        catch (Exception ex)
        {
            await track.CloseAsync();
            OnFailed(ex.Message);
            return;
        }

        if (version == _version)
            _next = track;
        else
            await track.CloseAsync();
    }

    public void CancelSwitch()
    {
        _version++;
        if (_next is { } next)
            Close(next);
        _next = null;
    }

    /// <summary>Para de decodificar e mantém o último quadro na tela.</summary>
    public void Stop()
    {
        CancelSwitch();
        if (_current is { } current)
            Close(current);
        _current = null;
    }

    /// <summary>Para e aguarda a liberação do arquivo.</summary>
    public async Task StopAsync()
    {
        Stop();
        await Task.WhenAll(_closing.ToList());
    }

    public bool IsReadyFor(TimeSpan position) => _current?.IsReadyFor(position) ?? true;

    public void Display(TimeSpan position)
    {
        if (_next is { } next && position >= next.Start)
        {
            // Atrasado, descarta quadros até alcançar; enquanto isso, o atual continua.
            bool caughtUp = next.IsReadyFor(position);
            next.Display(position);
            if (caughtUp)
            {
                if (_current is { } previous)
                    Close(previous);
                _current = next;
                _next = null;
                next.IsShown = true;
                ImageChanged?.Invoke(next.Bitmap);
                return;
            }
        }

        if (_current is { } current && current.Display(position) && !current.IsShown)
        {
            current.IsShown = true;
            ImageChanged?.Invoke(current.Bitmap);
        }
    }

    private void Close(Track track) => _closing.Add(track.CloseAsync());

    private void OnFailed(string error) => Failed?.Invoke(error);

    private sealed class Track
    {
        private readonly FfmpegPreviewPlayer _player = new();
        private readonly PreviewStream _stream;

        public Track(string path, TimeSpan start, int width, int height, Action<string> onFailed)
        {
            _stream = new PreviewStream(path, start, Width: width, Height: height);
            Bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
            _player.PlaybackFailed += onFailed;
        }

        public TimeSpan Start => _stream.Start;

        public WriteableBitmap Bitmap { get; }

        public bool IsShown { get; set; }

        public Task StartAsync() => _player.StartAsync(_stream);

        public Task CloseAsync() => _player.DisposeAsync().AsTask();

        public bool IsReadyFor(TimeSpan position) => _player.IsReadyFor(GetFrameIndex(position));

        public bool Display(TimeSpan position) => _player.TryDisplayFrame(
            GetFrameIndex(position),
            frame => Bitmap.WritePixels(
                new Int32Rect(0, 0, _stream.Width, _stream.Height), frame, _stream.Width * 4, 0));

        private long GetFrameIndex(TimeSpan position) =>
            (long)Math.Floor((position - _stream.Start).TotalSeconds * _stream.FramesPerSecond + 0.001);
    }
}