using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace VideoDuplicateFinder.Services;

/// <summary>
/// Toca o áudio de um vídeo seguindo o relógio da imagem: quem reproduz informa a posição em
/// <see cref="UpdateClock"/>, e o áudio pula trechos ou insere silêncio quando se afasta dela.
/// </summary>
public sealed class AudioPreviewPlayer : IAsyncDisposable
{
    private const int SampleRate = 48000;
    private const int Channels = 2;
    private const int ChunkMilliseconds = 20;
    private const int ChunkSamples = SampleRate / 1000 * ChunkMilliseconds * Channels;

    private readonly object _clockLock = new();
    private TimeSpan _clockPosition;
    private long _clockTimestamp;
    private bool _clockRunning;
    private double _volume = 0.7;
    private Session? _session;

    public event Action<string>? Failed;

    /// <summary>De 0 a 1.</summary>
    public double Volume
    {
        get => Volatile.Read(ref _volume);
        set => Volatile.Write(ref _volume, Math.Clamp(value, 0, 1));
    }

    public void UpdateClock(TimeSpan position, bool running)
    {
        lock (_clockLock)
        {
            _clockPosition = position;
            _clockTimestamp = Stopwatch.GetTimestamp();
            _clockRunning = running;
        }
    }

    public async Task StartAsync(string path, TimeSpan position)
    {
        await StopAsync();
        _session = await Task.Run(() => new Session(this, path, position));
    }

    public async Task StopAsync()
    {
        var session = _session;
        _session = null;
        if (session is not null)
            await Task.Run(session.StopAsync);
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private bool TryGetClock(out TimeSpan position)
    {
        lock (_clockLock)
        {
            // Entre duas atualizações o relógio avança sozinho; sem elas, a imagem está esperando.
            var elapsed = Stopwatch.GetElapsedTime(_clockTimestamp);
            position = _clockPosition + elapsed;
            return _clockRunning && elapsed < TimeSpan.FromMilliseconds(100);
        }
    }

    private sealed class Session
    {
        private const int DeviceBufferCount = 6;
        private const int QueuedChunkCount = 100;
        private static readonly TimeSpan MaximumDrift = TimeSpan.FromMilliseconds(60);
        private static readonly TimeSpan ChunkLength = TimeSpan.FromMilliseconds(ChunkMilliseconds);

        private readonly AudioPreviewPlayer _owner;
        private readonly BlockingCollection<short[]> _chunks = new(QueuedChunkCount);
        private readonly CancellationTokenSource _cancellation = new();
        private readonly Process _process;
        private readonly Task<string> _errorReader;
        private readonly Task _reader;
        private readonly Task _feeder;
        private TimeSpan _nextPosition;
        private TimeSpan _drift;
        private bool _isSynchronizing = true;
        private double _gain;

        public Session(AudioPreviewPlayer owner, string path, TimeSpan position)
        {
            _owner = owner;
            _nextPosition = position;
            _process = new Process
            {
                StartInfo = new ProcessStartInfo("ffmpeg",
                [
                    "-nostdin", "-v", "error",
                    "-ss", position.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture),
                    "-i", path,
                    "-map", "0:a:0",
                    "-af", "aresample=async=1:first_pts=0",
                    "-ac", Channels.ToString(CultureInfo.InvariantCulture),
                    "-ar", SampleRate.ToString(CultureInfo.InvariantCulture),
                    "-f", "s16le",
                    "pipe:1"
                ])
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
            _reader = Task.Factory.StartNew(
                ReadChunks, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            _feeder = Task.Factory.StartNew(
                FeedDevice, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        public async Task StopAsync()
        {
            _cancellation.Cancel();
            try
            {
                _process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // O processo já terminou.
            }

            await Task.WhenAll(_reader, _feeder, _errorReader).ConfigureAwait(false);
            await _process.WaitForExitAsync().ConfigureAwait(false);
            _process.Dispose();
        }

        private void ReadChunks()
        {
            try
            {
                var output = _process.StandardOutput.BaseStream;
                while (true)
                {
                    var chunk = new short[ChunkSamples];
                    var bytes = MemoryMarshal.AsBytes(chunk.AsSpan());
                    if (output.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false) == 0)
                        break;
                    _chunks.Add(chunk, _cancellation.Token);
                }

                _process.WaitForExit();
                string error = _errorReader.GetAwaiter().GetResult().Trim();
                if (!_cancellation.IsCancellationRequested && _process.ExitCode != 0)
                {
                    Report(error.Contains("matches no streams", StringComparison.Ordinal)
                        ? "Este vídeo não tem som."
                        : $"Não foi possível abrir o som: {error}");
                }
            }
            catch (Exception) when (_cancellation.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                Report($"Não foi possível abrir o som: {ex.Message}");
            }
            finally
            {
                _chunks.CompleteAdding();
            }
        }

        private void FeedDevice()
        {
            using var bufferDone = new AutoResetEvent(false);
            var format = new WaveFormat
            {
                FormatTag = 1,
                Channels = Channels,
                SamplesPerSecond = SampleRate,
                AverageBytesPerSecond = SampleRate * Channels * sizeof(short),
                BlockAlign = Channels * sizeof(short),
                BitsPerSample = 16
            };
            if (waveOutOpen(
                    out IntPtr device, uint.MaxValue, ref format,
                    bufferDone.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CallbackEvent) != 0)
            {
                Report("Nenhum dispositivo de som disponível.");
                return;
            }

            int headerSize = Marshal.SizeOf<WaveHeader>();
            var headers = new IntPtr[DeviceBufferCount];
            try
            {
                for (int i = 0; i < headers.Length; i++)
                {
                    headers[i] = Marshal.AllocHGlobal(headerSize + ChunkSamples * sizeof(short));
                    Marshal.StructureToPtr(new WaveHeader
                    {
                        Data = headers[i] + headerSize,
                        BufferLength = ChunkSamples * sizeof(short)
                    }, headers[i], false);
                    waveOutPrepareHeader(device, headers[i], headerSize);
                }

                while (!_cancellation.IsCancellationRequested)
                {
                    foreach (IntPtr header in headers)
                    {
                        if (IsQueued(header))
                            continue;
                        if (!_owner.TryGetClock(out var clock))
                            break;

                        // O bloco só será ouvido depois dos que já estão no dispositivo.
                        var audibleAt = clock + headers.Count(IsQueued) * ChunkLength;
                        if (!TryGetNextChunk(audibleAt, out short[]? chunk))
                            break;

                        ApplyVolume(chunk);
                        Marshal.Copy(chunk, 0, header + headerSize, chunk.Length);
                        if (waveOutWrite(device, header, headerSize) != 0)
                        {
                            Report("O dispositivo de som foi desconectado.");
                            return;
                        }
                    }

                    bufferDone.WaitOne(10);
                }
            }
            finally
            {
                waveOutReset(device);
                foreach (IntPtr header in headers.Where(header => header != IntPtr.Zero))
                {
                    waveOutUnprepareHeader(device, header, headerSize);
                    Marshal.FreeHGlobal(header);
                }

                waveOutClose(device);
            }
        }

        private bool TryGetNextChunk(TimeSpan audibleAt, out short[] chunk)
        {
            chunk = [];
            _drift = audibleAt - _nextPosition;
            if (_drift.Duration() > MaximumDrift)
                _isSynchronizing = true;

            if (_isSynchronizing && _drift <= -ChunkLength)
            {
                // Adiantado: silêncio até a imagem alcançar.
                chunk = new short[ChunkSamples];
                return true;
            }

            while (_isSynchronizing && audibleAt - _nextPosition >= ChunkLength)
            {
                if (!_chunks.TryTake(out _))
                    return false;
                _nextPosition += ChunkLength;
            }

            if (!_chunks.TryTake(out var next))
                return false;

            _isSynchronizing = false;
            _nextPosition += ChunkLength;
            chunk = next;
            return true;
        }

        /// <summary>Aplica o volume em rampa, para mudanças não estalarem.</summary>
        private void ApplyVolume(short[] chunk)
        {
            // Ao quadrado, o controle acompanha melhor a percepção do ouvido.
            double target = _owner.Volume * _owner.Volume;
            double step = (target - _gain) / chunk.Length;
            for (int i = 0; i < chunk.Length; i++)
            {
                _gain += step;
                chunk[i] = (short)(chunk[i] * _gain);
            }

            _gain = target;
        }

        private void Report(string message)
        {
            if (!_cancellation.IsCancellationRequested)
                _owner.Failed?.Invoke(message);
        }

        private static bool IsQueued(IntPtr header) =>
            (Marshal.PtrToStructure<WaveHeader>(header).Flags & HeaderInQueue) != 0;
    }

    private const uint CallbackEvent = 0x00050000;
    private const uint HeaderInQueue = 0x10;

    [DllImport("winmm.dll")]
    private static extern int waveOutOpen(
        out IntPtr device, uint deviceId, ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);

    [DllImport("winmm.dll")]
    private static extern int waveOutPrepareHeader(IntPtr device, IntPtr header, int size);

    [DllImport("winmm.dll")]
    private static extern int waveOutUnprepareHeader(IntPtr device, IntPtr header, int size);

    [DllImport("winmm.dll")]
    private static extern int waveOutWrite(IntPtr device, IntPtr header, int size);

    [DllImport("winmm.dll")]
    private static extern int waveOutReset(IntPtr device);

    [DllImport("winmm.dll")]
    private static extern int waveOutClose(IntPtr device);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WaveFormat
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSecond;
        public uint AverageBytesPerSecond;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort ExtraSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public IntPtr Data;
        public int BufferLength;
        public int BytesRecorded;
        public IntPtr UserData;
        public uint Flags;
        public uint Loops;
        public IntPtr Next;
        public IntPtr Reserved;
    }
}