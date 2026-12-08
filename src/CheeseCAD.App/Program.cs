using Avalonia;

namespace CheeseCAD.App;

internal static class Program
{
    /// <summary>
    /// The app id: also the X11 WM_CLASS and the Wayland app_id, so desktops match windows to
    /// the desktop file (<c>StartupWMClass</c>) and show the right icon.
    /// </summary>
    public const string AppId = "io.github.CheeseSolutions.CheeseCAD";

    /// <summary>The <c>cheesecad</c> command's verbs: given one, the app hands over to the command next to it.</summary>
    private static readonly string[] CliVerbs = ["info", "export", "set", "help", "--help", "-h"];

    [STAThread]
    public static int Main(string[] args)
    {
        // Must run first: Velopack's install, update and uninstall hooks start the app with special arguments and exit
        // here. No apply on startup: updates are applied by the app itself (CheeseHub docs/standards/updater.md).
        Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        // The release packages start this executable (the AppImage, the Windows and macOS installs), so
        // `CheeseCAD.AppImage export part.cheesecad -o part.step` runs the command, not the app.
        if (args.Length > 0 && CliVerbs.Contains(args[0]))
        {
            return RunCli(args);
        }
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Runs <c>cheesecad</c> from this folder with <paramref name="args"/> and returns its exit code.</summary>
    private static int RunCli(string[] args)
    {
        var cli = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "cheesecad.exe" : "cheesecad");
        if (!File.Exists(cli))
        {
            Console.Error.WriteLine($"error: the cheesecad command is not installed next to the app ({cli}).");
            return 1;
        }
        var start = new System.Diagnostics.ProcessStartInfo(cli) { UseShellExecute = false };
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }
        using var process = System.Diagnostics.Process.Start(start)!;
        process.WaitForExit();
        return process.ExitCode;
    }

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
