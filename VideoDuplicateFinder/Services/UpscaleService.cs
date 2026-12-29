using System.Diagnostics;
using System.Globalization;
using System.IO;
using VideoDuplicateFinder.Models;

namespace VideoDuplicateFinder.Services;

public sealed class UpscaleService(RealEsrganService realEsrgan)
{
    // Suficiente para a área da prévia; o quadro pausado usa a resolução completa.
    private const int LoopMaxDimension = 1280;

    public async Task<byte[]> GetThumbnailAsync(VideoFile video, CancellationToken cancellationToken) =>
        await CaptureAsync(
            video.FullPath,
            TimeSpan.FromSeconds(video.Duration.TotalSeconds * 0.1),
            "scale=240:136:force_original_aspect_ratio=decrease",
            "mjpeg",
            cancellationToken).ConfigureAwait(false);

    /// <summary>Extrai o mesmo quadro do original e do trecho já processado.</summary>
    public async Task<(byte[] Before, byte[] After)> GetStillAsync(
        VideoFile video,
        TimeSpan position,
        string renderedPath,
        TimeSpan renderedPosition,
        CancellationToken cancellationToken)
    {
        var source = await SourceInfo.ReadAsync(video, cancellationToken).ConfigureAwait(false);
        var before = CaptureAsync(
            video.FullPath, position, $"{source.TagFilter},format=yuv420p", "bmp", cancellationToken);
        var after = CaptureAsync(renderedPath, renderedPosition, "format=yuv420p", "bmp", cancellationToken);
        await Task.WhenAll(before, after).ConfigureAwait(false);
        return (await before, await after);
    }

    /// <summary>
    /// Descreve a reprodução em loop do trecho original e, quando houver, do trecho já processado.
    /// </summary>
    public async Task<(PreviewStream Before, PreviewStream? After)> GetLoopStreamsAsync(
        VideoFile video,
        TimeSpan start,
        TimeSpan length,
        UpscaleOptions options,
        string? renderedPath,
        CancellationToken cancellationToken)
    {
        var source = await SourceInfo.ReadAsync(video, cancellationToken).ConfigureAwait(false);
        int framesPerSecond = renderedPath is not null && options.FrameRate.IsInterpolated
            ? UpscaleFrameRate.Interpolated
            : FfmpegPreviewPlayer.FramesPerSecond;

        var (width, height) = source.IsRotated ? (video.Height, video.Width) : (video.Width, video.Height);
        double scale = LoopMaxDimension / (double)Math.Max(width, height);
        width = Math.Max(2, (int)Math.Round(width * scale / 2) * 2);
        height = Math.Max(2, (int)Math.Round(height * scale / 2) * 2);

        var before = new PreviewStream(
            video.FullPath, start, length, width, height, framesPerSecond,
            $"{source.TagFilter},fps={framesPerSecond}:start_time=0", "bilinear");
        return (before, renderedPath is null
            ? null
            : before with { Path = renderedPath, Start = TimeSpan.Zero, Filter = null });
    }
    /// <summary>
    /// Gera o vídeo ampliado. O resultado só recebe o nome final quando termina com sucesso.
    /// </summary>
    public async Task UpscaleAsync(
        VideoFile video,
        string outputPath,
        UpscaleOptions options,
        TimeSpan start,
        TimeSpan? length,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        outputPath = Path.GetFullPath(outputPath);
        if (string.Equals(outputPath, Path.GetFullPath(video.FullPath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Escolha um arquivo de saída diferente do original.");

        var source = await SourceInfo.ReadAsync(video, cancellationToken).ConfigureAwait(false);
        var frameRate = options.FrameRate;
        if (frameRate.IsInterpolated && source.FramesPerSecond >= UpscaleFrameRate.Interpolated - 1)
        {
            if (options.Target.KeepsResolution && options.Method.AiModel is null)
                throw new InvalidOperationException("O vídeo já tem 60 fps ou mais.");
            frameRate = UpscaleFrameRate.All[0];
        }

        string partialPath = Path.Combine(
            Path.GetDirectoryName(outputPath)!,
            $"{Path.GetFileNameWithoutExtension(outputPath)}.{Guid.NewGuid():N}.parcial{Path.GetExtension(outputPath)}");

        var input = new List<string>();
        if (start > TimeSpan.Zero)
            input.AddRange(["-ss", Seconds(start)]);
        if (length is { } limit)
            input.AddRange(["-t", Seconds(limit)]);
        input.AddRange(["-i", video.FullPath]);

        double totalSeconds = Math.Max(0.1, (length ?? video.Duration - start).TotalSeconds);

        try
        {
            if (options.Method.AiModel is { } model)
            {
                await UpscaleWithAiAsync(
                    video, partialPath, options, frameRate, model, source, input, totalSeconds,
                    progress, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                string[] arguments =
                [
                    "-hide_banner", "-nostdin", "-nostats", "-loglevel", "error", "-progress", "pipe:1",
                    .. input,
                    "-map", "0:V:0",
                    "-vf", $"{source.TagFilter},{options.Method.BuildFilter(options.Target, frameRate)}",
                    .. GetOutputArguments(video, partialPath, options.Encoder, source, 0)
                ];
                await ProcessRunner.RunAsync(
                    "ffmpeg",
                    arguments,
                    output => ReadProgressAsync(output, totalSeconds, progress),
                    cancellationToken).ConfigureAwait(false);
            }

            File.Move(partialPath, outputPath, overwrite: true);
        }
        finally
        {
            try
            {
                File.Delete(partialPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine($"Arquivo parcial não removido: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Decodifica, amplia e codifica em lotes. Só um ou dois lotes de quadros ocupam o disco por vez.
    /// </summary>
    private async Task UpscaleWithAiAsync(
        VideoFile video,
        string outputPath,
        UpscaleOptions options,
        UpscaleFrameRate frameRate,
        UpscaleAiModel model,
        SourceInfo source,
        IReadOnlyList<string> input,
        double totalSeconds,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        int scale = model.GetScale(options.Target, video.Width, video.Height);
        double totalFrames = Math.Max(1, totalSeconds * source.FramesPerSecond);
        string workDirectory = CreateWorkDirectory();

        string[] decodeArguments =
        [
            "-hide_banner", "-nostdin", "-loglevel", "error",
            .. input,
            "-map", "0:V:0",
            // Taxa constante: os quadros viajam sem horário, e o áudio precisa continuar sincronizado.
            "-vf", $"{source.TagFilter},fps={source.FrameRate}:start_time=0,format=rgb24",
            "-c:v", "png", "-compression_level", "1", "-f", "image2pipe", "pipe:1"
        ];
        string[] encodeArguments =
        [
            "-hide_banner", "-nostats", "-loglevel", "error",
            "-f", "image2pipe", "-framerate", source.FrameRate, "-c:v", "png", "-i", "pipe:0",
            .. input,
            "-map", "0:v:0", "-map_metadata", "1",
            "-vf", BuildAiOutputFilter(options.Target, scale, source, frameRate),
            .. GetOutputArguments(video, outputPath, options.Encoder, source, 1)
        ];

        try
        {
            await ProcessRunner.RunAsync(
                "ffmpeg",
                decodeArguments,
                decoded => ProcessRunner.RunAsync(
                    "ffmpeg",
                    encodeArguments,
                    output => output.CopyToAsync(Stream.Null, CancellationToken.None),
                    cancellationToken,
                    encoder => ProcessBatchesAsync(decoded, encoder)),
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            RealEsrganService.TryDeleteDirectory(workDirectory);
        }

        async Task ProcessBatchesAsync(Stream decoded, Stream encoder)
        {
            var reader = new BufferedStream(decoded, 1 << 16);
            int framesDone = 0;
            var pendingWrite = Task.CompletedTask;
            try
            {
                for (int batch = 0; ; batch++)
                {
                    string inputDirectory = Path.Combine(workDirectory, $"e{batch}");
                    string outputDirectory = Path.Combine(workDirectory, $"s{batch}");
                    Directory.CreateDirectory(inputDirectory);

                    int count = 0;
                    while (count < model.BatchSize &&
                        await PngStream.CopyImageAsync(
                            reader, GetFramePath(inputDirectory, count), cancellationToken).ConfigureAwait(false))
                    {
                        count++;
                    }

                    if (count == 0)
                        break;

                    int previousFrames = framesDone;
                    await realEsrgan.UpscaleDirectoryAsync(
                        inputDirectory,
                        outputDirectory,
                        model.Name,
                        scale,
                        ready => progress?.Report(
                            Math.Min(99.9, (previousFrames + ready) * 100 / totalFrames)),
                        cancellationToken).ConfigureAwait(false);
                    RealEsrganService.TryDeleteDirectory(inputDirectory);
                    framesDone += count;

                    // A codificação deste lote corre junto com a ampliação do próximo.
                    await pendingWrite.ConfigureAwait(false);
                    pendingWrite = WriteFramesAsync(outputDirectory, count, encoder, cancellationToken);

                    if (count < model.BatchSize)
                        break;
                }
            }
            finally
            {
                await pendingWrite.ConfigureAwait(false);
            }

            if (framesDone == 0)
                throw new InvalidOperationException("Nenhum quadro foi lido do vídeo.");
        }
    }

    private static async Task WriteFramesAsync(
        string directory,
        int count,
        Stream encoder,
        CancellationToken cancellationToken)
    {
        for (int index = 0; index < count; index++)
        {
            await using var frame = File.OpenRead(GetFramePath(directory, index));
            await frame.CopyToAsync(encoder, cancellationToken).ConfigureAwait(false);
        }

        RealEsrganService.TryDeleteDirectory(directory);
    }

    private static string BuildAiOutputFilter(
        UpscaleTarget target,
        int scale,
        SourceInfo source,
        UpscaleFrameRate frameRate) =>
        $"scale={target.GetScaleArguments(scale)}:flags=lanczos:out_color_matrix={source.Matrix}:out_range=tv," +
        $"format=yuv420p,{frameRate.Filter}setsar={source.PixelAspect}," +
        $"setparams=range=tv:colorspace={source.Matrix}" +
        $":color_primaries={source.Primaries}:color_trc={source.Transfer}";

    private static List<string> GetOutputArguments(
        VideoFile video,
        string outputPath,
        UpscaleEncoder encoder,
        SourceInfo source,
        int sourceInput)
    {
        bool isMatroska = Path.GetExtension(outputPath).Equals(".mkv", StringComparison.OrdinalIgnoreCase);
        var arguments = new List<string> { "-map", $"{sourceInput}:a?" };

        // As legendas do MKV cabem em outro MKV; os demais casos exigiriam conversão.
        if (isMatroska && video.Extension.Equals(".mkv", StringComparison.OrdinalIgnoreCase))
            arguments.AddRange(["-map", $"{sourceInput}:s?", "-c:s", "copy"]);

        arguments.AddRange(encoder.Arguments);
        arguments.AddRange(["-pix_fmt", "yuv420p"]);

        if (isMatroska || source.AudioCodecs.All(codec => codec is "aac" or "mp3" or "ac3" or "eac3"))
            arguments.AddRange(["-c:a", "copy"]);
        else
            arguments.AddRange(["-c:a", "aac", "-b:a", "256k"]);

        if (!isMatroska)
        {
            arguments.AddRange(["-movflags", "+faststart"]);
            if (encoder.IsHevc)
                arguments.AddRange(["-tag:v", "hvc1"]);
        }

        arguments.Add(outputPath);
        return arguments;
    }

    private static async Task ReadProgressAsync(Stream output, double totalSeconds, IProgress<double>? progress)
    {
        using var reader = new StreamReader(output);
        while (await reader.ReadLineAsync(CancellationToken.None).ConfigureAwait(false) is { } line)
        {
            if (line.StartsWith("out_time_us=", StringComparison.Ordinal) &&
                long.TryParse(line.AsSpan(12), CultureInfo.InvariantCulture, out long microseconds))
            {
                progress?.Report(Math.Clamp(microseconds / 1e6 / totalSeconds * 100, 0, 100));
            }
        }
    }

    private static async Task<byte[]> CaptureAsync(
        string path,
        TimeSpan position,
        string filter,
        string codec,
        CancellationToken cancellationToken)
    {
        using var image = new MemoryStream();
        await ProcessRunner.RunAsync(
            "ffmpeg",
            [
                "-hide_banner", "-nostdin", "-loglevel", "error",
                "-ss", Seconds(position), "-i", path,
                "-map", "0:V:0", "-frames:v", "1", "-vf", filter,
                "-c:v", codec, "-f", "image2pipe", "pipe:1"
            ],
            output => output.CopyToAsync(image, CancellationToken.None),
            cancellationToken).ConfigureAwait(false);

        if (image.Length == 0)
            throw new InvalidOperationException("Não há imagem nesta posição do vídeo.");
        return image.ToArray();
    }

    private static string CreateWorkDirectory() =>
        Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"VideoDuplicateFinder_ia_{Guid.NewGuid():N}")).FullName;

    private static string GetFramePath(string directory, int index) =>
        Path.Combine(directory, $"{index:D8}.png");

    private static string Seconds(TimeSpan time) =>
        Math.Max(0, time.TotalSeconds).ToString("0.###", CultureInfo.InvariantCulture);

    private sealed record SourceInfo(
        string FrameRate,
        double FramesPerSecond,
        string Matrix,
        string Primaries,
        string Transfer,
        string PixelAspect,
        bool IsRotated,
        IReadOnlyList<string> AudioCodecs)
    {
        // Sem esta marcação, um vídeo SD ampliado para HD teria as cores lidas com a matriz errada.
        public string TagFilter => $"setparams=colorspace={Matrix}";

        public static async Task<SourceInfo> ReadAsync(VideoFile video, CancellationToken cancellationToken)
        {
            var properties = await ProbeAsync(
                video.FullPath,
                "V:0",
                "avg_frame_rate,r_frame_rate,color_space,color_primaries,color_transfer,sample_aspect_ratio:stream_side_data=rotation",
                cancellationToken).ConfigureAwait(false);
            var audio = await ProbeAsync(video.FullPath, "a", "codec_name", cancellationToken)
                .ConfigureAwait(false);

            string Find(string key) => properties.FirstOrDefault(item => item.Key == key).Value ?? string.Empty;
            string Known(string key) => Find(key) is "" or "unknown" or "reserved" ? "unknown" : Find(key);

            string frameRate = Find("avg_frame_rate");
            double framesPerSecond = ParseFraction(frameRate, '/');
            if (framesPerSecond is <= 0 or > 240)
            {
                frameRate = Find("r_frame_rate");
                framesPerSecond = ParseFraction(frameRate, '/');
            }

            if (framesPerSecond is <= 0 or > 240)
                (frameRate, framesPerSecond) = ("30/1", 30);

            string matrix = Find("color_space");
            if (matrix is not ("bt709" or "smpte170m" or "bt470bg" or "bt2020nc" or "smpte240m" or "fcc"))
                matrix = Math.Min(video.Width, video.Height) >= 720 ? "bt709" : "smpte170m";

            string aspect = Find("sample_aspect_ratio");
            return new SourceInfo(
                frameRate,
                framesPerSecond,
                matrix,
                Known("color_primaries"),
                Known("color_transfer"),
                ParseFraction(aspect, ':') > 0 ? aspect.Replace(':', '/') : "1/1",
                double.TryParse(Find("rotation"), CultureInfo.InvariantCulture, out double rotation) &&
                    Math.Abs(rotation) % 180 == 90,
                audio.Select(item => item.Value).ToArray());
        }

        private static double ParseFraction(string text, char separator)
        {
            string[] parts = text.Split(separator);
            return parts.Length == 2 &&
                double.TryParse(parts[0], CultureInfo.InvariantCulture, out double numerator) &&
                double.TryParse(parts[1], CultureInfo.InvariantCulture, out double denominator) &&
                denominator > 0
                    ? numerator / denominator
                    : 0;
        }

        private static async Task<List<KeyValuePair<string, string>>> ProbeAsync(
            string path,
            string streams,
            string entries,
            CancellationToken cancellationToken)
        {
            string text = string.Empty;
            await ProcessRunner.RunAsync(
                "ffprobe",
                [
                    "-v", "error", "-select_streams", streams, "-show_entries", $"stream={entries}",
                    "-of", "default=noprint_wrappers=1", path
                ],
                async output =>
                {
                    using var reader = new StreamReader(output);
                    text = await reader.ReadToEndAsync(CancellationToken.None).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);

            return text
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(line => line.Split('=', 2))
                .Where(parts => parts.Length == 2)
                .Select(parts => KeyValuePair.Create(parts[0], parts[1]))
                .ToList();
        }
    }
}
