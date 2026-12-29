namespace VideoDuplicateFinder.Models;

/// <summary>
/// Ordena do melhor para o pior: maior resolução, maior arquivo e criação mais antiga.
/// O caminho desempata, para a ordem ser a mesma em todos os pares.
/// </summary>
public sealed class VideoQualityComparer : IComparer<VideoFile>
{
    public static VideoQualityComparer Instance { get; } = new();

    public int Compare(VideoFile? x, VideoFile? y)
    {
        if (ReferenceEquals(x, y))
            return 0;
        if (x is null)
            return 1;
        if (y is null)
            return -1;

        int result = DuplicateGroup.PixelCount(y).CompareTo(DuplicateGroup.PixelCount(x));
        if (result == 0)
            result = y.FileSize.CompareTo(x.FileSize);
        if (result == 0)
            result = (x.CreatedAt ?? DateTime.MaxValue).CompareTo(y.CreatedAt ?? DateTime.MaxValue);

        return result != 0
            ? result
            : StringComparer.OrdinalIgnoreCase.Compare(x.FullPath, y.FullPath);
    }
}
