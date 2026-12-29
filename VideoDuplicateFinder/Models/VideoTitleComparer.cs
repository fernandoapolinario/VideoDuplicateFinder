using System.Runtime.InteropServices;

namespace VideoDuplicateFinder.Models;

/// <summary>Ordem alfabética do Windows Explorer ("vídeo 2" antes de "vídeo 10"); nomes iguais seguem a pasta.</summary>
public sealed class VideoTitleComparer : IComparer<VideoFile>
{
    public static VideoTitleComparer Instance { get; } = new();

    public int Compare(VideoFile? x, VideoFile? y)
    {
        int byTitle = StrCmpLogicalW(x?.FileName ?? "", y?.FileName ?? "");
        return byTitle != 0 ? byTitle : StrCmpLogicalW(x?.FullPath ?? "", y?.FullPath ?? "");
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int StrCmpLogicalW(string x, string y);
}