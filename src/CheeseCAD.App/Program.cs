using Avalonia;

namespace CheeseCAD.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            // Native Wayland when a compositor is available, else X11/XWayland.
            .UseWaylandWithFallback()
            .LogToTrace();
}
