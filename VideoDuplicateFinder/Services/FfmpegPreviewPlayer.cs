using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace VideoDuplicateFinder.Services;

/// <param name="Filter">Filtros aplicados antes do ajuste ao tamanho final; devem entregar a taxa pedida.</param>
public sealed record PreviewStream(
    string Path,
    TimeSpan Start,
    TimeSpan? Length = null,
    int Width = FfmpegPreviewPlayer.FrameWidth,
    int Height = FfmpegPreviewPlayer.FrameHeight,
    int FramesPerSecond = FfmpegPreviewPlayer.FramesPerSecond,
    string? Filter = null,
    string ScaleFlags = "fast_bilinear");

/// <summary>
/// Decodifica um vídeo com FFmpeg para uma fila curta de quadros numerados.
/// Quem consome define o ritmo: com a fila cheia, o FFmpeg fica bloqueado no pipe
/// e não gasta CPU, o que também permite pausar sem encerrar o processo.
/// </summary>
public sealed class FfmpegPreviewPlayer : IAsyncDisposable
{
    public const int FrameWidth = 640;
    public const int FrameHeight = 360;
    public const int FramesPerSecond = 30;
    public const int BufferedFrames = 12;

    private Session? _session;
    private volatile bool _disposed;

    public event Action<string>? PlaybackFailed;

    public async Task StartAsync(PreviewStream stream)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await StopAsync();

        if (!File.Exists(stream.Path))
            throw new FileNotFoundException("Arquivo de vídeo não encontrado.", stream.Path);

        // Criar o processo pode levar dezenas de milissegundos; não ocupa a interface.
        var session = await Task.Run(() =>
            new Session(stream, error => PlaybackFailed?.Invoke(error)));
        if (_disposed)
        {
            await Task.Run(session.StopAsync);
            throw new ObjectDisposedException(nameof(FfmpegPreviewPlayer));
        }

        _session = session;
    }

    public async Task StopAsync()
    {
        var session = _session;
        _session = null;
        if (session is not null)
            await Task.Run(session.StopAsync);
    }

    /// <summary>Indica se o quadro já foi decodificado, ou se o vídeo terminou.</summary>
    public bool IsReadyFor(long frameIndex) => _session?.IsReadyFor(frameIndex) ?? true;

    /// <summary>
    /// Entrega o quadro mais recente até <paramref name="frameIndex"/>, descartando os
    /// atrasados. O buffer só é válido durante a chamada de <paramref name="display"/>.
    /// </summary>
    public bool TryDisplayFrame(long frameIndex, Action<byte[]> display) =>
        _session?.TryDisplayFrame(frameIndex, display) ?? false;

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        _disposed = true;
        await StopAsync();
    }

    private sealed class Session
    {
        private readonly object _lock = new();
        private readonly Queue<byte[]> _frames = new();
        private readonly Stack<byte[]> _freeBuffers = new();
        private readonly SemaphoreSlim _freeSlots = new(BufferedFrames, BufferedFrames);
        private readonly CancellationTokenSource _cancellation = new();
        private readonly Action<string> _onFailed;
        private readonly Process _process;
        private readonly Task<string> _errorReader;
        private readonly Task _frameReader;
        private readonly int _frameByteCount;
        private long _firstQueuedIndex;
        private bool _completed;

        public Session(PreviewStream stream, Action<string> onFailed)
        {
            _onFailed = onFailed;
            _frameByteCount = stream.Width * stream.Height * 4;
            string[] length = stream.Length is { } limit ? ["-t", Seconds(limit)] : [];

            string[] arguments =
            [
                "-hide_banner", "-nostdin",
                "-loglevel", "error",
                "-ss", Seconds(stream.Start),
                .. length,
                "-i", stream.Path,
                "-an", "-sn", "-dn",
                "-vf",
                (stream.Filter ?? $"fps={stream.FramesPerSecond}:start_time=0") +
                $",scale={stream.Width}:{stream.Height}:force_original_aspect_ratio=decrease:flags={stream.ScaleFlags}," +
                $"pad={stream.Width}:{stream.Height}:(ow-iw)/2:(oh-ih)/2,format=bgr0",
                "-f", "rawvideo",
                "pipe:1"
            ];

            _process = new Process
            {
                StartInfo = new ProcessStartInfo("ffmpeg", arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
            _process.Start();
            ChildProcessJob.Add(_process);
            _errorReader = _process.StandardError.ReadToEndAsync();

            // Thread dedicada: leituras síncronas evitam milhares de continuações por segundo.
            _frameReader = Task.Factory.StartNew(
                ReadFrames,
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
        }

        private static string Seconds(TimeSpan time) =>
            Math.Max(0, time.TotalSeconds).ToString("0.###", CultureInfo.InvariantCulture);

        public bool IsReadyFor(long frameIndex)        {
            lock (_lock)
                return _completed || _firstQueuedIndex + _frames.Count > frameIndex;
        }

        public bool TryDisplayFrame(long frameIndex, Action<byte[]> display)
        {
            byte[]? frame = null;
            lock (_lock)
            {
                while (_frames.Count > 0 && _firstQueuedIndex <= frameIndex)
                {
                    if (frame is not null)
                        ReleaseBuffer(frame);
                    frame = _frames.Dequeue();
                    _firstQueuedIndex++;
                }
            }

            if (frame is null)
                return false;

            try
            {
                display(frame);
            }
            finally
            {
                lock (_lock)
                    ReleaseBuffer(frame);
            }

            return true;
        }

        public async Task StopAsync()
        {
            _cancellation.Cancel();

            try
            {
                if (!_process.HasExited)
                    _process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            await _frameReader;
            await _errorReader;
            await _process.WaitForExitAsync();
            _process.Dispose();
        }

        private void ReleaseBuffer(byte[] buffer)
        {
            _freeBuffers.Push(buffer);
            _freeSlots.Release();
        }

        private void ReadFrames()
        {
            try
            {
                var output = _process.StandardOutput.BaseStream;
                while (true)
                {
                    _freeSlots.Wait(_cancellation.Token);

                    byte[]? buffer;
                    lock (_lock)
                        _freeBuffers.TryPop(out buffer);
                    buffer ??= new byte[_frameByteCount];

                    int bytesRead = output.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
                    if (bytesRead < buffer.Length)
                        break;

                    lock (_lock)
                        _frames.Enqueue(buffer);
                }

                _process.WaitForExit();
                string error = _errorReader.GetAwaiter().GetResult();

                if (!_cancellation.IsCancellationRequested && _process.ExitCode != 0)
                {
                    _onFailed(string.IsNullOrWhiteSpace(error)
                        ? $"FFmpeg encerrou com código {_process.ExitCode}."
                        : error.Trim());
                }
            }
            catch (Exception) when (_cancellation.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                _onFailed(ex.Message);
            }
            finally
            {
                lock (_lock)
                    _completed = true;
            }
        }
    }
}
