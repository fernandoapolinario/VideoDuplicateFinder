
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace VideoDuplicateFinder.Models;

public class VideoFile : ObservableObject
{
    private bool _isSelected;

    /// <summary>Marcado para exclusão; vale em todos os pares em que o vídeo aparece.</summary>
    [JsonIgnore]
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public string FullPath { get; set; } = string.Empty;

    public string FolderPath => System.IO.Path.GetDirectoryName(FullPath) ?? string.Empty;

    public string FileName { get; set; } = string.Empty;

    public string Extension { get; set; } = string.Empty;

    public long FileSize { get; set; }

    public TimeSpan Duration { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }

    public string Codec { get; set; } = string.Empty;

    /// <summary>Nulo em metadados gravados antes de esta informação existir.</summary>
    public bool? HasAudio { get; set; }

    public byte[]? ThumbnailData { get; set; }

    /// <summary>Lida do disco a cada análise, fora do cache.</summary>
    [JsonIgnore]
    public DateTime? CreatedAt { get; set; }

    public string CreatedAtFormatted => CreatedAt is { } created
        ? created.ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture)
        : "desconhecida";

    public string Resolution => $"{Width}x{Height}";

    public string DurationFormatted =>
        Duration.ToString(@"hh\:mm\:ss");

    public string FileSizeFormatted
    {
        get
        {
            string[] sizes = { "B", "KB", "MB", "GB", "TB" };

            double size = FileSize;
            int index = 0;

            while (size >= 1024 && index < sizes.Length - 1)
            {
                size /= 1024;
                index++;
            }

            return $"{size:N2} {sizes[index]}";
        }
    }
}
