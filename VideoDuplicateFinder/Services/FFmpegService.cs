
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using VideoDuplicateFinder.Models;

namespace VideoDuplicateFinder.Services;

public class FFmpegService
{
    public async Task<VideoFile> GetVideoInfoAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "ffprobe",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        startInfo.ArgumentList.Add("-v");
        startInfo.ArgumentList.Add("error");

        startInfo.ArgumentList.Add("-show_entries");
        startInfo.ArgumentList.Add(
            "format=duration:stream=codec_type,codec_name,width,height");

        startInfo.ArgumentList.Add("-of");
        startInfo.ArgumentList.Add("json");

        startInfo.ArgumentList.Add(filePath);

        using var process = new Process
        {
            StartInfo = startInfo
        };

        process.Start();
        ChildProcessJob.Add(process);

        var outputTask = process.StandardOutput.ReadToEndAsync(
            cancellationToken);

        var errorTask = process.StandardError.ReadToEndAsync(
            cancellationToken);

        await process.WaitForExitAsync(cancellationToken);

        string output = await outputTask;
        string error = await errorTask;

        if (process.ExitCode != 0)
        {
            throw new Exception(
                string.IsNullOrWhiteSpace(error)
                    ? "Não foi possível analisar o vídeo."
                    : error);
        }

        using var document = JsonDocument.Parse(output);

        var root = document.RootElement;

        double duration = 0;

        if (root.TryGetProperty("format", out var format) &&
            format.TryGetProperty("duration", out var durationElement))
        {
            double.TryParse(
                durationElement.GetString(),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out duration);
        }

        int width = 0;
        int height = 0;

        string codec = string.Empty;
        bool hasVideo = false;
        bool hasAudio = false;

        if (root.TryGetProperty("streams", out var streams))
        {
            foreach (var stream in streams.EnumerateArray())
            {
                if (!stream.TryGetProperty("codec_type", out var type))
                    continue;

                if (type.GetString() == "audio")
                    hasAudio = true;

                if (hasVideo || type.GetString() != "video")
                    continue;

                hasVideo = true;

                if (stream.TryGetProperty("width", out var w))
                    width = w.GetInt32();

                if (stream.TryGetProperty("height", out var h))
                    height = h.GetInt32();

                if (stream.TryGetProperty("codec_name", out var c))
                    codec = c.GetString() ?? string.Empty;
            }
        }

        var fileInfo = new FileInfo(filePath);

        return new VideoFile
        {
            FullPath = fileInfo.FullName,
            FileName = fileInfo.Name,
            Extension = fileInfo.Extension,
            FileSize = fileInfo.Length,
            Duration = TimeSpan.FromSeconds(duration),
            Width = width,
            Height = height,
            Codec = codec,
            HasAudio = hasAudio
        };
    }
}
