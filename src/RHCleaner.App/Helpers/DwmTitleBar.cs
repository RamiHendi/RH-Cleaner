using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace RHCleaner.App.Helpers;

/// <summary>
/// Enables the Windows 10/11 immersive dark title bar and matching Win11 caption color via DWM.
/// </summary>
internal static class DwmTitleBar
{
    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    // COLORREF format: 0x00BBGGRR
    private const int CaptionColorRef = 0x001E1816; // #16181E
    private const int BorderColorRef = 0x003A2F2A;  // #2A2F3A
    private const int TextColorRef = 0x00FFFFFF;    // #FFFFFF

    [DllImport("dwmapi.dll", PreserveSig = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DwmSetWindowAttribute(
        nint hwnd,
        int dwAttribute,
        ref int pvAttribute,
        int cbAttribute);

    public static void ApplyDarkTitleBar(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == nint.Zero)
        {
            window.SourceInitialized += OnSourceInitialized;
            return;
        }

        ApplyToHandle(hwnd);
    }

    private static void OnSourceInitialized(object? sender, EventArgs e)
    {
        if (sender is not Window window)
            return;

        window.SourceInitialized -= OnSourceInitialized;
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != nint.Zero)
            ApplyToHandle(hwnd);
    }

    private static void ApplyToHandle(nint hwnd)
    {
        try
        {
            var useDark = 1;
            var hr = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int));
            if (hr != 0)
            {
                _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeBefore20H1, ref useDark, sizeof(int));
            }

            if (Environment.OSVersion.Version.Build >= 22000)
            {
                var caption = CaptionColorRef;
                _ = DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref caption, sizeof(int));

                var border = BorderColorRef;
                _ = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref border, sizeof(int));

                var text = TextColorRef;
                _ = DwmSetWindowAttribute(hwnd, DwmwaTextColor, ref text, sizeof(int));
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Graceful no-op if DWM attributes are unavailable.
        }
    }
}
