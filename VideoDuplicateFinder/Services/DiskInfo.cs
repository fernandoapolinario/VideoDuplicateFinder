using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace VideoDuplicateFinder.Services;

internal static class DiskInfo
{
    private const uint StorageQueryProperty = 0x002D1400;
    private const int SeekPenaltyProperty = 7;

    /// <summary>
    /// Informa se a pasta está num disco mecânico, em que leituras simultâneas competem entre si.
    /// Na dúvida (rede, unidade virtual), responde que não.
    /// </summary>
    public static bool IsRotational(string path)
    {
        string? root = Path.GetPathRoot(Path.GetFullPath(path));
        if (root is null || root.Length < 2 || root[1] != ':')
            return false;

        // Acesso zero: consulta as propriedades sem abrir o conteúdo nem exigir administrador.
        using var volume = CreateFileW(
            $@"\\.\{root[0]}:", 0, FileShare.ReadWrite, IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero);
        if (volume.IsInvalid)
            return false;

        var query = new PropertyQuery { PropertyId = SeekPenaltyProperty };
        return DeviceIoControl(
                volume,
                StorageQueryProperty,
                ref query,
                Marshal.SizeOf<PropertyQuery>(),
                out SeekPenalty result,
                Marshal.SizeOf<SeekPenalty>(),
                out _,
                IntPtr.Zero) &&
            result.IncursSeekPenalty != 0;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string name, uint access, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device,
        uint code,
        ref PropertyQuery input,
        int inputSize,
        out SeekPenalty output,
        int outputSize,
        out int returned,
        IntPtr overlapped);

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyQuery
    {
        public int PropertyId;
        public int QueryType;
        public int AdditionalParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SeekPenalty
    {
        public int Version;
        public int Size;
        public byte IncursSeekPenalty;
    }
}