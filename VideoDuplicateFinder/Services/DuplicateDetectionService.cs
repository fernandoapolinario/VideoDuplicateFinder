
using VideoDuplicateFinder.Models;

namespace VideoDuplicateFinder.Services;

public class DuplicateDetectionService
{
    private readonly PerceptualHashService _hashService = new();
    private readonly AudioFingerprintComparisonService _audioService = new();

    /// <param name="minimumOverall">
    /// Abaixo deste valor o par não interessa; a comparação para assim que ele fica inalcançável.
    /// </param>
    public (double Overall, double? Visual, double? Audio) CompareDetailed(
        VideoFingerprint first,
        VideoFingerprint second,
        bool compareVisual,
        bool compareAudio,
        double minimumOverall = 0)
    {
        if (!compareVisual && !compareAudio)
            return (0, null, null);

        if (first.Duration.TotalSeconds <= 0 ||
            second.Duration.TotalSeconds <= 0)
            return (0, null, null);

        double durationRatio =
            Math.Min(
                first.Duration.TotalSeconds,
                second.Duration.TotalSeconds) /
            Math.Max(
                first.Duration.TotalSeconds,
                second.Duration.TotalSeconds);

        if (durationRatio < 0.85)
            return (0, null, null);

        double? visual = null;
        double? audio = null;

        if (compareVisual &&
            first.Frames.Count > 0 &&
            second.Frames.Count > 0)
        {
            visual = CompareVisual(first, second);
        }

        if (compareAudio &&
            first.AudioValues.Length > 0 &&
            second.AudioValues.Length > 0)
        {
            // Nem um áudio idêntico alcançaria o mínimo.
            if (visual * 0.60 + 0.40 < minimumOverall)
                return (0, visual, null);

            audio = _audioService.Compare(
                first.AudioValues,
                second.AudioValues);
        }

        double overall;

        if (visual.HasValue && audio.HasValue)
        {
            overall = visual.Value * 0.60 +
                      audio.Value * 0.40;
        }
        else if (visual.HasValue)
        {
            overall = visual.Value;
        }
        else if (audio.HasValue)
        {
            overall = audio.Value;
        }
        else
        {
            overall = 0;
        }

        return (overall, visual, audio);
    }

    public double Compare(
        VideoFingerprint first,
        VideoFingerprint second,
        bool compareVisual,
        bool compareAudio)
    {
        return CompareDetailed(
            first,
            second,
            compareVisual,
            compareAudio).Overall;
    }

    private double CompareVisual(
        VideoFingerprint first,
        VideoFingerprint second)
    {
        double firstToSecond = CompareTimeline(first, second);
        double secondToFirst = CompareTimeline(second, first);

        return (firstToSecond + secondToFirst) / 2.0;
    }

    private double CompareTimeline(
        VideoFingerprint source,
        VideoFingerprint target)
    {
        double totalSimilarity = 0;

        var targetFramesNormalized = target.Frames
            .Select(f => (NormalizedPosition: f.PositionSeconds / target.Duration.TotalSeconds, Frame: f))
            .ToList();

        foreach (var sourceFrame in source.Frames)
        {
            double sourcePosition = sourceFrame.PositionSeconds / source.Duration.TotalSeconds;

            var closestFrame = FindClosestFrameBinary(sourcePosition, targetFramesNormalized);

            double similarity = _hashService.CalculateSimilarity(
                sourceFrame.Hash,
                closestFrame.Hash);

            totalSimilarity += similarity;
        }

        return totalSimilarity / source.Frames.Count;
    }

    private FrameFingerprint FindClosestFrameBinary(
        double targetPosition,
        List<(double NormalizedPosition, FrameFingerprint Frame)> frames)
    {
        if (frames.Count == 0)
            throw new InvalidOperationException("Target frames list is empty");

        if (frames.Count == 1)
            return frames[0].Frame;

        int left = 0;
        int right = frames.Count - 1;

        while (left < right)
        {
            int mid = left + (right - left) / 2;

            if (frames[mid].NormalizedPosition < targetPosition)
                left = mid + 1;
            else
                right = mid;
        }

        int closest = left;

        if (left > 0 && Math.Abs(frames[left - 1].NormalizedPosition - targetPosition) <
                        Math.Abs(frames[left].NormalizedPosition - targetPosition))
        {
            closest = left - 1;
        }

        return frames[closest].Frame;
    }
}
