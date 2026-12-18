using System.Runtime.InteropServices;

namespace RHCleaner.Core.Optimizers;

/// <summary>
/// Queries and empties the Windows Recycle Bin via official Shell32 APIs.
/// </summary>
public sealed class RecycleBinCleaner
{
    private const uint SherbNoConfirmation = 0x00000001u;
    private const uint SherbNoProgressUi = 0x00000002u;
    private const uint SherbNoSound = 0x00000004u;
    private const uint EmptyFlags = SherbNoConfirmation | SherbNoProgressUi | SherbNoSound;
    private const int HResultUnexpected = unchecked((int)0x8000FFFF);

    // x64 shellapi.h uses default 8-byte packing (24 bytes total: cbSize + 4B pad + i64Size + i64NumItems).
    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SHQueryRecycleBinW(string? pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SHEmptyRecycleBinW(nint hwnd, string? pszRootPath, uint dwFlags);

    /// <summary>
    /// Returns the total byte size and item count currently stored in the Recycle Bin.
    /// </summary>
    public (ulong Bytes, long Items) QueryRecycleBin()
    {
        try
        {
            var info = new SHQUERYRBINFO
            {
                cbSize = Marshal.SizeOf<SHQUERYRBINFO>()
            };

            var hr = SHQueryRecycleBinW(null, ref info);
            if (hr != 0)
                return (0UL, 0L);

            return ((ulong)Math.Max(0L, info.i64Size), Math.Max(0L, info.i64NumItems));
        }
        catch
        {
            return (0UL, 0L);
        }
    }

    /// <summary>
    /// Empties the Recycle Bin silently without confirmation dialogs, progress UI, or sound.
    /// Treats an already-empty Recycle Bin (<c>E_UNEXPECTED</c>) as success.
    /// </summary>
    public bool EmptyRecycleBin(nint hwnd)
    {
        try
        {
            var hr = SHEmptyRecycleBinW(hwnd, null, EmptyFlags);
            return hr == 0 || hr == HResultUnexpected;
        }
        catch
        {
            return false;
        }
    }
}
