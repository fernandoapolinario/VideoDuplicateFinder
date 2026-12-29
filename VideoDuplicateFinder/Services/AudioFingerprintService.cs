using System.IO;

namespace VideoDuplicateFinder.Services;

public class AudioFingerprintService
{
    /// <param name="hasAudio">Nulo quando os metadados, de um cache antigo, não informam.</param>
    public async Task<string?> GenerateAsync(
        string videoPath,
        bool? hasAudio,
        CancellationToken cancellationToken = default)
    {
        if (!(hasAudio ?? await HasAudioStreamAsync(videoPath, cancellationToken).ConfigureAwait(false)))
            return null;

        using var fingerprint = new MemoryStream();
        await ProcessRunner.RunAsync(
            "ffmpeg",
            [
                "-nostdin",
                "-v", "error",
                "-i", videoPath,
                "-map", "0:a:0",
                "-f", "chromaprint",
                "-fp_format", "raw",
                "pipe:1"
            ],
            output => output.CopyToAsync(fingerprint, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        return fingerprint.Length >= 4 && fingerprint.Length % 4 == 0
            ? Convert.ToBase64String(fingerprint.GetBuffer(), 0, (int)fingerprint.Length)
            : null;
    }

    private static async Task<bool> HasAudioStreamAsync(
        string videoPath,
        CancellationToken cancellationToken)
    {
        using var streams = new MemoryStream();
        await ProcessRunner.RunAsync(
            "ffprobe",
            [
                "-v", "error",
                "-select_streams", "a:0",
                "-show_entries", "stream=index",
                "-of", "csv=p=0",
                videoPath
            ],
            output => output.CopyToAsync(streams, cancellationToken),
            cancellationToken).ConfigureAwait(false);
        return streams.Length > 0;
    }
}