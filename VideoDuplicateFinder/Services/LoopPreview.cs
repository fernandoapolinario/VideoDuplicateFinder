using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace VideoDuplicateFinder.Services;

/// <summary>
/// Reproduz em loop um trecho original e, opcionalmente, o resultado, no mesmo relógio.
/// O próximo ciclo é aberto com antecedência, para a repetição não ter pausa.
/// Deve ser usada na thread da interface.
/// </summary>
public sealed class LoopPreview
{
    // Limita o avanço por renderização para nunca ultrapassar a fila de quadros.
    private static readonly TimeSpan MaxClockStep = TimeSpan.FromMilliseconds(100);

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly HashSet<Cycle> _openCycles = [];
    private readonly Stopwatch _clock = new();
    private PreviewStream? _beforeStream;
    private PreviewStream? _afterStream;
    private Cycle? _current;
    private Cycle? _next;
    private TimeSpan _length;
    private bool _isRendering;
    private bool _isPaused;
    private bool _isSuspended;

    public event Action<string>? Failed;

    public event Action<TimeSpan>? PositionChanged;

    public WriteableBitmap? Before { get; private set; }

    public WriteableBitmap? After { get; private set; }

    public TimeSpan Position { get; private set; }

    public void Start(PreviewStream before, PreviewStream? after, TimeSpan length)
    {
        Stop();
        _beforeStream = before;
        _afterStream = after;
        _length = length;
        _isPaused = false;
        Position = TimeSpan.Zero;
        Before = CreateBitmap(before);
        After = after is null ? null : CreateBitmap(after);
        _current = OpenCycle();
        _next = OpenCycle();
        UpdateRendering();
    }

    /// <summary>A tarefa termina quando o FFmpeg tiver liberado os arquivos.</summary>
    public Task Stop()
    {
        _current = null;
        _next = null;
        UpdateRendering();
        return Task.WhenAll(_openCycles.ToList().Select(CloseCycle));
    }

    /// <summary>Pausa sem encerrar: com a fila cheia, o FFmpeg fica parado sem gastar CPU.</summary>
    public void SetPaused(bool paused)
    {
        _isPaused = paused;
        UpdateRendering();
    }

    /// <summary>Interrompe temporariamente enquanto a prévia não está visível.</summary>
    public void SetSuspended(bool suspended)
    {
        _isSuspended = suspended;
        UpdateRendering();
    }

    private static WriteableBitmap CreateBitmap(PreviewStream stream) =>
        new(stream.Width, stream.Height, 96, 96, PixelFormats.Bgr32, null);

    private Cycle OpenCycle()
    {
        var cycle = new Cycle(_beforeStream!, _afterStream);
        cycle.Failed += message => _dispatcher.BeginInvoke(() =>
        {
            // Falhas de ciclos já encerrados não interessam mais.
            if (cycle != _current && cycle != _next)
                return;
            Stop();
            Failed?.Invoke(message);
        });
        _openCycles.Add(cycle);
        cycle.Open();
        return cycle;
    }

    private Task CloseCycle(Cycle cycle)
    {
        _openCycles.Remove(cycle);
        return Task.Run(cycle.CloseAsync);
    }

    private void UpdateRendering()
    {
        bool shouldRender = _current is not null && !_isPaused && !_isSuspended;
        if (shouldRender == _isRendering)
            return;

        _isRendering = shouldRender;
        if (shouldRender)
        {
            _clock.Restart();
            CompositionTarget.Rendering += OnRendering;
        }
        else
        {
            CompositionTarget.Rendering -= OnRendering;
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var elapsed = _clock.Elapsed;
        _clock.Restart();
        if (_current is null)
            return;

        var position = Position + (elapsed < MaxClockStep ? elapsed : MaxClockStep);
        if (position >= _length)
        {
            if (_next is null || !_next.IsReadyFor(0))
                return;

            CloseCycle(_current);
            _current = _next;
            _next = OpenCycle();
            position = TimeSpan.Zero;
        }

        long frame = (long)(position.TotalSeconds * _beforeStream!.FramesPerSecond);
        if (!_current.IsReadyFor(frame))
            return;

        _current.Display(frame, Before!, After);
        Position = position;
        PositionChanged?.Invoke(position);
    }

    private sealed class Cycle
    {
        private readonly PreviewStream _beforeStream;
        private readonly PreviewStream? _afterStream;
        private readonly FfmpegPreviewPlayer _before = new();
        private readonly FfmpegPreviewPlayer _after = new();
        private volatile bool _isOpen;

        public Cycle(PreviewStream before, PreviewStream? after)
        {
            _beforeStream = before;
            _afterStream = after;
            _before.PlaybackFailed += message => Failed?.Invoke(message);
            _after.PlaybackFailed += message => Failed?.Invoke(message);
        }

        public event Action<string>? Failed;

        public void Open() => _ = Task.Run(async () =>
        {
            try
            {
                await Task.WhenAll(
                    _before.StartAsync(_beforeStream),
                    _afterStream is null ? Task.CompletedTask : _after.StartAsync(_afterStream));
                _isOpen = true;
            }
            catch (ObjectDisposedException)
            {
                // Encerrado enquanto abria.
            }
            catch (Exception ex)
            {
                Failed?.Invoke(ex.Message);
            }
        });

        public bool IsReadyFor(long frame) =>
            _isOpen && _before.IsReadyFor(frame) && (_afterStream is null || _after.IsReadyFor(frame));

        public void Display(long frame, WriteableBitmap before, WriteableBitmap? after)
        {
            _before.TryDisplayFrame(frame, pixels => Write(before, pixels));
            if (after is not null)
                _after.TryDisplayFrame(frame, pixels => Write(after, pixels));
        }

        public async Task CloseAsync() =>
            await Task.WhenAll(_before.DisposeAsync().AsTask(), _after.DisposeAsync().AsTask());

        private static void Write(WriteableBitmap bitmap, byte[] pixels) =>
            bitmap.WritePixels(
                new Int32Rect(0, 0, bitmap.PixelWidth, bitmap.PixelHeight),
                pixels,
                bitmap.PixelWidth * 4,
                0);
    }
}
