using Avalonia;

namespace CheeseCAD.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
        // Native Wayland when a compositor is available, else X11/XWayland.
        // CHEESECAD_X11=1 forces X11 (XWayland), e.g. to tell backend problems from ours.
        return Environment.GetEnvironmentVariable("CHEESECAD_X11") is null ? builder.UseWaylandWithFallback() : builder;
    }
}
