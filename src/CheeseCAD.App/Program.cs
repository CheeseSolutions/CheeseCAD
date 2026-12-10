using Avalonia;
using CheeseSolutions.Platform;
using Microsoft.Extensions.Logging;

namespace CheeseCAD.App;

internal static partial class Program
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
        // Called here, not through CheeseUpdates.RunStartupHooks (same settings): `vpk pack` checks that Main calls
        // VelopackApp.Build().Run() and refuses a JIT build without it (AOT apps are not checked).
        Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        // The release packages start this executable (the AppImage, the Windows and macOS installs), so
        // `CheeseCAD.AppImage export part.cheesecad -o part.step` runs the command, not the app.
        if (args.Length > 0 && CliVerbs.Contains(args[0]))
        {
            return RunCli(args);
        }
        var moved = AppFolders.MoveEarlierFolders();
        using var logs = AppLog.Create(AppFolders.AppName, AppFolders.Paths.Logs);
        Logs = logs;
        var log = logs.CreateLogger("Session");
        var version = AppUpdates.Version;
        var os = System.Runtime.InteropServices.RuntimeInformation.OSDescription;
        Started(log, version, os, AppFolders.Paths.Data);
        foreach (var note in moved)
        {
            Moved(log, note);
        }
        var exit = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        Closed(log);
        return exit;
    }

    /// <summary>The app's log (CheeseSolutions.Platform <c>AppLog</c>: daily files in the data folder's <c>logs</c>).</summary>
    public static ILoggerFactory Logs { get; private set; } = Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance;

    [LoggerMessage(Level = LogLevel.Information, Message = "CheeseCAD {Version} started on {Os}, data {Data}")]
    private static partial void Started(ILogger log, string version, string os, string data);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Note}")]
    private static partial void Moved(ILogger log, string note);

    [LoggerMessage(Level = LogLevel.Information, Message = "Closed")]
    private static partial void Closed(ILogger log);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Start-up update check failed")]
    internal static partial void UpdateCheckFailed(ILogger log, Exception error);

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
