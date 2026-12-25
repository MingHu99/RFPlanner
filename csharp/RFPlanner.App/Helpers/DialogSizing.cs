using System.Windows;

namespace RFPlanner.App.Helpers;

/// <summary>
/// Shared dialog work-area clamping &amp; unified severity brush mapping (R2-P0-10, R2-P1-01).
/// Ensures modal dialogs never clip action buttons off-screen on 1366x768 or high-DPI laptops.
/// </summary>
public static class DialogSizing
{
    public static void ClampToWorkArea(Window window, double preferredMaxHeight = 840.0, double preferredMaxWidth = 1180.0)
    {
        void Apply() => ApplyWorkAreaClamp(window, SystemParameters.WorkArea, preferredMaxHeight, preferredMaxWidth);

        Apply();
        window.SourceInitialized += (_, _) => Apply();
    }

    internal static void ApplyWorkAreaClamp(Window window, Rect area, double preferredMaxHeight = 840.0, double preferredMaxWidth = 1180.0)
    {
        double maxH = Math.Max(360.0, Math.Min(preferredMaxHeight, area.Height - 40.0));
        double maxW = Math.Max(420.0, Math.Min(preferredMaxWidth, area.Width - 40.0));
        if (window.MinHeight > maxH) window.MinHeight = maxH;
        if (window.MinWidth > maxW) window.MinWidth = maxW;
        window.MaxHeight = maxH;
        window.MaxWidth = maxW;
        if (!double.IsNaN(window.Height) && window.Height > maxH)
            window.Height = maxH;
        if (!double.IsNaN(window.Width) && window.Width > maxW)
            window.Width = maxW;
    }
}
