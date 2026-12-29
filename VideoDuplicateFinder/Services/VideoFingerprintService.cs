using VideoDuplicateFinder.Models;

namespace VideoDuplicateFinder.Services;

public class VideoFingerprintService
{
    private readonly FrameExtractionService _frameExtractor = new();
    private readonly PerceptualHashService _hashService = new();
    private readonly AudioFingerprintService _audioService = new();

    /// <param name="cached">Análise anterior cujo áudio ainda vale; só os quadros são refeitos.</param>
    public async Task<VideoFingerprint> GenerateAsync(
        VideoFile video,
        int frameCount,
        CachedAnalysis? cached = null,
        CancellationToken cancellationToken = default)
    {
        var frames = await _frameExtractor.ExtractFramesAsync(
            video.FullPath, video.Duration, frameCount, cancellationToken).ConfigureAwait(false);
        video.ThumbnailData = frames.FirstOrDefault().Image;

        return new VideoFingerprint
        {
            VideoPath = video.FullPath,
            Duration = video.Duration,
            Frames = frames
                .Select(frame => new FrameFingerprint
                {
                    PositionSeconds = frame.PositionSeconds,
                    Hash = _hashService.ComputeHash(frame.Image)
                })
                .ToList(),
            AudioFingerprint = cached is not null
                ? cached.Fingerprint.AudioFingerprint
                : await _audioService.GenerateAsync(
                    video.FullPath, video.HasAudio, cancellationToken).ConfigureAwait(false)
        };
    }
}