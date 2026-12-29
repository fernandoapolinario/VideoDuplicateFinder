
using System.IO;
using VideoDuplicateFinder.Models;

namespace VideoDuplicateFinder.Services;

public class VideoScannerService
{
    private readonly FFmpegService _ffmpegService = new();
    private readonly AnalysisCacheService _cache = AnalysisCacheService.Shared;

    private readonly HashSet<string> _supportedExtensions = new(
        StringComparer.OrdinalIgnoreCase)
    {
        ".mp4",
        ".mkv",
        ".avi",
        ".mov",
        ".wmv",
        ".flv",
        ".webm",
        ".m4v",
        ".mpg",
        ".mpeg",
        ".ts",
        ".mts",
        ".m2ts",
        ".3gp",
        ".vob"
    };

    public async Task<List<VideoFile>> ScanFolderAsync(
        string rootFolder,
        bool includeSubfolders,
        IProgress<(int Processed, int Total, string Current)>? progress,
        CancellationToken cancellationToken)
    {
        var files = GetVideoFiles(rootFolder, includeSubfolders);

        var results = new List<VideoFile>();
        var resultsLock = new object();
        int processed = 0;
        int cachedCount = 0;

        // Calculate optimal parallelism for metadata scanning
        // Use half the available cores to leave room for other tasks
        int maxParallelism = Math.Max(1, Environment.ProcessorCount / 2);

        var options = new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = maxParallelism
        };

        var failedFiles = new System.Collections.Concurrent.ConcurrentBag<string>();

        await Parallel.ForEachAsync(files, options, async (file, ct) =>
        {
            try
            {
                // Try cache first
                var cachedVideo = _cache.GetMetadata(file);
                if (cachedVideo != null)
                {
                    cachedVideo.CreatedAt = File.GetCreationTime(file);
                    lock (resultsLock)
                    {
                        results.Add(cachedVideo);
                    }
                    Interlocked.Increment(ref cachedCount);
                }
                else
                {
                    var video = await _ffmpegService.GetVideoInfoAsync(file, ct);
                    video.CreatedAt = File.GetCreationTime(file);

                    lock (resultsLock)
                    {
                        results.Add(video);
                    }

                    // Cache for next time
                    _cache.SaveMetadata(video);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                // Arquivos inválidos ou inacessíveis serão ignorados.
                failedFiles.Add(file);
            }

            Interlocked.Increment(ref processed);

            progress?.Report((
                processed,
                files.Count,
                Path.GetFileName(file)
            ));
        });

        if (cachedCount > 0)
        {
            System.Diagnostics.Debug.WriteLine(
                $"✓ {cachedCount} metadados recuperados do cache");
        }

        return results;
    }

    private List<string> GetVideoFiles(
        string rootFolder,
        bool includeSubfolders)
    {
        var files = new List<string>();

        SearchDirectory(rootFolder, includeSubfolders, files);

        return files;
    }

    private void SearchDirectory(
        string directory,
        bool includeSubfolders,
        List<string> files)
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(directory))
            {
                if (_supportedExtensions.Contains(Path.GetExtension(file)))
                {
                    files.Add(file);
                }
            }

            if (!includeSubfolders)
                return;

            foreach (string subdirectory in Directory.EnumerateDirectories(directory))
            {
                SearchDirectory(subdirectory, true, files);
            }
        }
        catch (UnauthorizedAccessException)
        {
            // Ignora diretórios sem permissão.
        }
        catch (IOException)
        {
            // Ignora diretórios indisponíveis.
        }
    }
}
