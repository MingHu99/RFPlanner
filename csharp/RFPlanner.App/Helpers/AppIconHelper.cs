using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RFPlanner.App.Helpers;

/// <summary>
/// Shares the executable's multi-resolution icon across WPF windows.
/// </summary>
public static class AppIconHelper
{
    private static readonly IconBitmapDecoder Icon = new(
        new Uri("pack://application:,,,/RFPlanner;component/Assets/RFPlanner.ico", UriKind.Absolute),
        BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

    public static ImageSource CreateAppIcon(int size = 64) =>
        Icon.Frames.MinBy(frame => Math.Abs(frame.PixelWidth - size))!;
}
