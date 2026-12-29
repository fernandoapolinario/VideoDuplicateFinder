
namespace VideoDuplicateFinder.Models;

public class DuplicateGroup
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public List<VideoFile> Videos { get; set; } = new();

    public double Similarity { get; set; }

    public double? VisualSimilarity { get; set; }

    public double? AudioSimilarity { get; set; }

    public long RecoverableSpace { get; set; }

    /// <summary>
    /// Vídeo sugerido para manter. Nulo quando a escolha faria perder conteúdo ou faltam informações.
    /// </summary>
    public VideoFile? SuggestedKeep
    {
        get
        {
            if (Videos.Count != 2)
                return null;

            bool firstIsBetter = VideoQualityComparer.Instance.Compare(Videos[0], Videos[1]) <= 0;
            var keep = Videos[firstIsBetter ? 0 : 1];
            var discard = Videos[firstIsBetter ? 1 : 0];

            if (PixelCount(keep) == 0 || PixelCount(discard) == 0)
                return null;

            // O outro vídeo tem áudio, e este não.
            if (keep.HasAudio == false && discard.HasAudio == true)
                return null;

            // O outro vídeo é mais longo: este pode estar cortado.
            double tolerance = Math.Max(2, discard.Duration.TotalSeconds * 0.01);
            return (discard.Duration - keep.Duration).TotalSeconds > tolerance ? null : keep;
        }
    }

    public VideoFile? SuggestedDiscard => SuggestedKeep is { } keep
        ? Videos.First(video => video != keep)
        : null;

    public VideoAdvantages FirstAdvantages => GetAdvantages(0);

    public VideoAdvantages SecondAdvantages => GetAdvantages(1);

    internal static long PixelCount(VideoFile video) => (long)video.Width * video.Height;

    private VideoAdvantages GetAdvantages(int index)
    {
        if (Videos.Count != 2)
            return new VideoAdvantages(false, false, false, false);

        var video = Videos[index];
        var other = Videos[1 - index];
        return new VideoAdvantages(
            SuggestedKeep == video,
            PixelCount(video) > PixelCount(other),
            video.FileSize > other.FileSize,
            // Compara como aparece na tela, em segundos inteiros.
            Math.Floor(video.Duration.TotalSeconds) > Math.Floor(other.Duration.TotalSeconds));
    }
}

/// <summary>O que um vídeo tem de melhor que o outro do par.</summary>
public sealed record VideoAdvantages(
    bool IsSuggestedKeep,
    bool HasBestResolution,
    bool HasLargestSize,
    bool HasLongestDuration);
