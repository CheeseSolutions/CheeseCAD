using Avalonia;

namespace CheeseCAD.App;

internal static class Program
{
    /// <summary>
    /// The app id: also the X11 WM_CLASS and the Wayland app_id, so desktops match windows to
    /// the desktop file (<c>StartupWMClass</c>) and show the right icon.
    /// </summary>
    public const string AppId = "io.github.CheeseSolutions.CheeseCAD";

    [STAThread]
    public static void Main(string[] args) =>
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace()
            .With(new X11PlatformOptions { WmClass = AppId })
            .With(new WaylandPlatformOptions { AppId = AppId });
        // Native Wayland when a compositor is available, else X11/XWayland.
        // CHEESECAD_X11=1 forces X11 (XWayland), e.g. to tell backend problems from ours.
        return Environment.GetEnvironmentVariable("CHEESECAD_X11") is null ? builder.UseWaylandWithFallback() : builder;
    }
}
