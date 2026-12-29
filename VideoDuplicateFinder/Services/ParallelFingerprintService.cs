using System.Collections.Concurrent;
using VideoDuplicateFinder.Models;

namespace VideoDuplicateFinder.Services;

public class ParallelFingerprintService
{
    // Medido: mais leituras simultâneas num HD mecânico reduzem a velocidade total.
    private const int RotationalDiskParallelism = 2;

    private readonly VideoFingerprintService _fingerprintService = new();
    private readonly AnalysisCacheService _cache = AnalysisCacheService.Shared;

    /// <summary>Quantos vídeos da última análise vieram do cache.</summary>
    public int CachedCount { get; private set; }

    public async Task<List<VideoFingerprint>> GenerateAllAsync(
        List<VideoFile> videos,
        int frameCount,
        int cpuPercent,
        CancellationToken cancellationToken,
        IProgress<(int Index, int Processed, VideoFingerprint? Fingerprint, bool IsComplete)>? progress = null,
        Func<int, VideoFingerprint, CancellationToken, Task>? fingerprintGenerated = null)
    {
        int maxDegreeOfParallelism = CalculateThreadCount(cpuPercent);
        if (videos.Count > 0 && DiskInfo.IsRotational(videos[0].FullPath))
            maxDegreeOfParallelism = Math.Min(maxDegreeOfParallelism, RotationalDiskParallelism);

        var fingerprints = new VideoFingerprint[videos.Count];
        var failed = new ConcurrentDictionary<int, Exception>();
        var cachedCount = 0;
        CachedCount = 0;
        var processedCount = 0;

        var options = new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = maxDegreeOfParallelism
        };

        try
        {
            await Parallel.ForAsync(0, videos.Count, options, async (i, ct) =>
            {
                VideoFingerprint fingerprint;
                bool needsCaching;

                try
                {
                    var video = videos[i];

                    var cached = _cache.GetAnalysis(video.FullPath);
                    if (cached is { HasCurrentFrames: true })
                    {
                        fingerprint = cached.Fingerprint;
                        fingerprint.VideoPath = video.FullPath;
                        video.ThumbnailData = cached.Thumbnail;
                        needsCaching = false;
                        Interlocked.Increment(ref cachedCount);
                    }
                    else
                    {
                        fingerprint = await _fingerprintService.GenerateAsync(
                            video,
                            frameCount,
                            cached,
                            ct);
                        if (cached is not null)
                            Interlocked.Increment(ref cachedCount);
                        needsCaching = true;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    failed.TryAdd(i, ex);
                    progress?.Report((i, Interlocked.Increment(ref processedCount), null, false));
                    return;
                }

                fingerprints[i] = fingerprint;
                if (fingerprintGenerated is not null)
                    await fingerprintGenerated(i, fingerprint, ct);

                if (needsCaching)
                    _cache.SaveAnalysis(videos[i].FullPath, new(fingerprint, videos[i].ThumbnailData, CachedAnalysis.CurrentFrameVersion));

                progress?.Report((i, Interlocked.Increment(ref processedCount), fingerprint, false));
            });

            var result = new List<VideoFingerprint>(videos.Count);
            for (int i = 0; i < fingerprints.Length; i++)
            {
                if (fingerprints[i] is not null)
                    result.Add(fingerprints[i]);
            }

            if (failed.Count > 0)
            {
                var failedCount = failed.Count;
                System.Diagnostics.Debug.WriteLine(
                    $"⚠️ {failedCount} vídeos falharam ao gerar fingerprint");
            }

            if (cachedCount > 0)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"✓ {cachedCount} fingerprints recuperados do cache");
            }

            return result;
        }
        finally
        {
            CachedCount = cachedCount;
            progress?.Report((-1, videos.Count, null, true));
        }
    }

    private static int CalculateThreadCount(int cpuPercent)
    {
        int processorCount = Environment.ProcessorCount;

        if (cpuPercent <= 0)
            return 1;

        if (cpuPercent >= 100)
            return processorCount;

        int threads = Math.Max(1, (processorCount * cpuPercent) / 100);
        return Math.Min(threads, processorCount);
    }
}
