
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;

namespace VideoDuplicateFinder.Models;

public class VideoFingerprint
{
    private uint[]? _audioValues;

    public string VideoPath { get; set; } = string.Empty;

    public List<FrameFingerprint> Frames { get; set; } = new();

    public string? AudioFingerprint { get; set; }

    public TimeSpan Duration { get; set; }

    /// <summary>Áudio já decodificado; é comparado com muitos outros vídeos.</summary>
    [JsonIgnore]
    public uint[] AudioValues => _audioValues ??= DecodeAudio();

    private uint[] DecodeAudio()
    {
        if (string.IsNullOrWhiteSpace(AudioFingerprint))
            return [];

        try
        {
            return MemoryMarshal.Cast<byte, uint>(Convert.FromBase64String(AudioFingerprint)).ToArray();
        }
        catch (FormatException)
        {
            return [];
        }
    }
}

public class FrameFingerprint
{
    public double PositionSeconds { get; set; }

    public ulong Hash { get; set; }
}
