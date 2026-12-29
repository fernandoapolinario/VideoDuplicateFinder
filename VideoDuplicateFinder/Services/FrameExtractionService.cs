using System.Globalization;
using System.IO;

namespace VideoDuplicateFinder.Services;

public class FrameExtractionService
{
    /// <summary>
    /// Extrai quadros igualmente espaçados, pulando direto para cada posição em vez de
    /// decodificar o vídeo inteiro. Posições sem quadro ficam fora do resultado.
    /// </summary>
    public async Task<List<(double PositionSeconds, byte[] Image)>> ExtractFramesAsync(
        string videoPath,
        TimeSpan duration,
        int frameCount,
        CancellationToken cancellationToken = default)
    {
        var frames = new List<(double, byte[])>();
        if (duration <= TimeSpan.Zero || frameCount <= 0)
            return frames;

        double[] positions = Enumerable.Range(0, frameCount)
            .Select(i => duration.TotalSeconds * (i + 0.5) / frameCount)
            .ToArray();

        string directory = Path.Combine(
            Path.GetTempPath(),
            $"VideoDuplicateFinder_{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        string GetFramePath(int index) => Path.Combine(directory, $"{index}.jpg");

        try
        {
            var arguments = new List<string> { "-nostdin", "-v", "error" };
            foreach (double position in positions)
            {
                arguments.AddRange(
                [
                    "-threads", "2",
                    "-ss", position.ToString("0.###", CultureInfo.InvariantCulture),
                    "-i", videoPath
                ]);
            }

            for (int i = 0; i < frameCount; i++)
            {
                arguments.AddRange(
                [
                    "-map", $"{i}:v:0",
                    "-frames:v", "1",
                    "-vf", "scale=128:128:force_original_aspect_ratio=decrease",
                    "-q:v", "2",
                    GetFramePath(i)
                ]);
            }

            Exception? failure = null;
            try
            {
                await ProcessRunner.RunAsync(
                    "ffmpeg",
                    arguments,
                    output => output.CopyToAsync(Stream.Null, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                // Um trecho danificado não invalida os demais quadros.
                failure = ex;
            }

            for (int i = 0; i < frameCount; i++)
            {
                var file = new FileInfo(GetFramePath(i));
                if (file.Exists && file.Length > 0)
                {
                    frames.Add((positions[i], await File.ReadAllBytesAsync(file.FullName, cancellationToken)
                        .ConfigureAwait(false)));
                }
            }

            if (frames.Count == 0 && failure is not null)
                throw failure;
            return frames;
        }
        finally
        {
            try
            {
                Directory.Delete(directory, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A limpeza temporária não deve interromper a análise.
            }
        }
    }
}