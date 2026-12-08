using Avalonia;
using Slideshow.Core;

namespace Slideshow.Desktop;

internal static class Program
{
    public static LaunchOptions Options { get; private set; } = new(LaunchMode.Configure, false, null);
    public static string? StartupError { get; private set; }
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            Options = LaunchOptions.Parse(args);
            if (!OperatingSystem.IsWindows() && Options.Mode is LaunchMode.ScreenSaver or LaunchMode.EmbeddedPreview)
                throw new PlatformNotSupportedException("Windows screensaver switches require Windows. Use --slideshow or --windowed here.");
        }
        catch (Exception ex) when (ex is ArgumentException or PlatformNotSupportedException or OverflowException) { StartupError = ex.Message; }
        BuildAvaloniaApp().StartWithClassicDesktopLifetime([]);
        return StartupError is null ? 0 : 1;
    }
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont();
}
