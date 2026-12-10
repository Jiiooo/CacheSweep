using System.Runtime.InteropServices;

namespace CacheSweep.Core.Platform;

public sealed record RecycleBinStats(long Bytes, long ItemCount);

public interface IRecycleBin
{
    /// <summary>Totals across all drives, or null if Windows could not report them.</summary>
    RecycleBinStats? Query();

    /// <summary>Empties the Recycle Bin on all drives without dialogs or sound.</summary>
    bool Empty();

    /// <summary>Moves one file or folder to the Recycle Bin. False if it is still where it was.</summary>
    bool Move(string path);

    /// <summary>False where moving would delete permanently, such as removable drives.</summary>
    bool Supports(string path);
}

public sealed class WindowsRecycleBin : IRecycleBin
{
    /// <summary>
    /// Paths of this length or more do not fit in the Recycle Bin: Windows asks to delete them
    /// permanently, so they must never be handed to it.
    /// </summary>
    public const int PathLimit = 260;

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

    // Default packing is correct for 64-bit processes here too.
    [StructLayout(LayoutKind.Sequential)]
    private struct SHFILEOPSTRUCTW
    {
        public IntPtr hwnd;
        public uint wFunc;
        public IntPtr pFrom;
        public IntPtr pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public IntPtr lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBinW(IntPtr hwnd, string? rootPath, uint flags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref SHFILEOPSTRUCTW operation);

    private const uint SHERB_NOCONFIRMATION = 0x1;
    private const uint SHERB_NOPROGRESSUI = 0x2;
    private const uint SHERB_NOSOUND = 0x4;

    private const uint FO_DELETE = 0x3;
    private const ushort FOF_SILENT = 0x4;
    private const ushort FOF_NOCONFIRMATION = 0x10;
    private const ushort FOF_ALLOWUNDO = 0x40;
    private const ushort FOF_NOERRORUI = 0x400;

    // Without this, a file too large for the Recycle Bin would be deleted permanently and silently.
    private const ushort FOF_WANTNUKEWARNING = 0x4000;

    public bool Empty()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        var result = SHEmptyRecycleBinW(IntPtr.Zero, null, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);

        // Windows reports a failure when the bin was already empty.
        return result == 0 || Query() is { ItemCount: 0 };
    }

    public bool Move(string path)
    {
        // Wildcards would make the shell act on more than the one file that was checked.
        if (!OperatingSystem.IsWindows() || !Path.IsPathFullyQualified(path) || path.Length >= PathLimit || path.Contains('*') || path.Contains('?'))
            return false;

        // The list of source paths ends with two null characters.
        var from = Marshal.StringToHGlobalUni(path + '\0');
        try
        {
            var operation = new SHFILEOPSTRUCTW
            {
                wFunc = FO_DELETE,
                pFrom = from,
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOF_WANTNUKEWARNING
            };

            return SHFileOperationW(ref operation) == 0 && operation.fAnyOperationsAborted == 0 && !Path.Exists(path);
        }
        finally
        {
            Marshal.FreeHGlobal(from);
        }
    }

    public bool Supports(string path)
    {
        var root = Path.GetPathRoot(path);
        return root is [_, ':', ..] && new DriveInfo(root).DriveType == DriveType.Fixed;
    }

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
