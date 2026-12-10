using System.Runtime.InteropServices;

namespace CacheSweep.Core.Platform;

public sealed record RecycleBinStats(long Bytes, long ItemCount);

public interface IRecycleBin
{
    /// <summary>Totals across all drives, or null if Windows could not report them.</summary>
    RecycleBinStats? Query();
}

public sealed class WindowsRecycleBin : IRecycleBin
{
    // Default packing is correct for 64-bit processes, which is the only target (win-x64).
    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBinW(string? rootPath, ref SHQUERYRBINFO info);

    public RecycleBinStats? Query()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBinW(null, ref info) == 0
            ? new RecycleBinStats(info.i64Size, info.i64NumItems)
            : null;
    }
}
