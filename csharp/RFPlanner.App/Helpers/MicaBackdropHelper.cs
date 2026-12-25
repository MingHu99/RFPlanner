using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace RFPlanner.App.Helpers;

/// <summary>
/// Manages modern Windows 11 rounded corners, immersive Dark/Light DWM titlebar chrome,
/// and matching caption colors seamlessly across Light (Apple Precision Daylight) and
/// Dark (Linear Dark Precision) themes.
/// </summary>
public static class MicaBackdropHelper
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwcpRound = 2;

    // COLORREF is 0x00BBGGRR
    private const int LightCaptionColorRef = 0x00FAF6F3; // #F3F6FA
    private const int DarkCaptionColorRef = 0x00140E0B;  // #0B0E14

    /// <summary>
    /// Applies modern Windows 11 rounded corners and theme-synchronized DWM titlebar chrome
    /// to modal editor/settings dialogs.
    /// </summary>
    public static void ApplyModernDialogChrome(Window window)
    {
        window.Icon = AppIconHelper.CreateAppIcon(32);
        window.SetResourceReference(Window.BackgroundProperty, "BgCanvasBrush");
        window.SetResourceReference(Window.ForegroundProperty, "TextPrimaryBrush");
        double maxH = double.IsFinite(window.MaxHeight) && window.MaxHeight < 4000 ? window.MaxHeight : 840.0;
        double maxW = double.IsFinite(window.MaxWidth) && window.MaxWidth < 4000 ? window.MaxWidth : 1180.0;
        DialogSizing.ClampToWorkArea(window, maxH, maxW);
        window.SourceInitialized += (_, _) => ApplyDwmAttributes(window, ThemeManager.IsDark);
    }

    /// <summary>
    /// Applies modern rounded chrome and crisp flat precision canvas backdrop to the main window.
    /// Dynamically updates DWM dark/light titlebar &amp; caption color on theme switches.
    /// </summary>
    public static void ApplyLightMica(Window window)
    {
        window.SetResourceReference(Window.BackgroundProperty, "BgCanvasBrush");
        window.SetResourceReference(Window.ForegroundProperty, "TextPrimaryBrush");
        window.SourceInitialized += (_, _) => ApplyDwmAttributes(window, ThemeManager.IsDark);
    }

    public static void UpdateWindowTheme(Window window, bool isDark)
    {
        ApplyDwmAttributes(window, isDark);
    }

    private static void ApplyDwmAttributes(Window window, bool isDark)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        int darkFlag = isDark ? 1 : 0;
        _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref darkFlag, sizeof(int));

        int round = DwmwcpRound;
        _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref round, sizeof(int));

        int captionColorRef = isDark ? DarkCaptionColorRef : LightCaptionColorRef;
        _ = DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref captionColorRef, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
