using CheeseSolutions.Platform;

namespace CheeseCAD.App;

/// <summary>
/// CheeseCAD's folders (CheeseHub config-paths standard, CheeseSolutions.Platform <c>AppPaths</c>): settings in
/// <see cref="AppPaths.Config"/>, crash recovery and logs in <see cref="AppPaths.Data"/>. <c>CHEESECAD_HOME</c> (or
/// <c>CHEESEHUB_HOME</c>) moves them all, for tests and reviews.
/// </summary>
public static class AppFolders
{
    public const string AppName = "CheeseCAD";

    public static AppPaths Paths { get; } = AppPaths.For(AppName);

    /// <summary>Where CheeseCAD 0.1 kept its settings: <c>%APPDATA%\CheeseCAD</c>, else <c>$XDG_CONFIG_HOME/cheesecad</c>.</summary>
    public static string EarlierConfig => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName)
        : Path.Combine(XdgHome("XDG_CONFIG_HOME", ".config"), "cheesecad");

    /// <summary>
    /// Where CheeseCAD 0.1 kept crash recovery (<c>recovery/</c>): <c>%LOCALAPPDATA%\CheeseCAD</c>, which is also
    /// Velopack's install folder on Windows, else <c>$XDG_DATA_HOME/cheesecad</c>.
    /// </summary>
    public static string EarlierData => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName)
        : Path.Combine(XdgHome("XDG_DATA_HOME", Path.Combine(".local", "share")), "cheesecad");

    /// <summary>
    /// Moves what CheeseCAD 0.1 left in its own folders into the suite's, once (when the new folder does not exist
    /// yet). Only the recovery folder leaves the old data folder: on Windows the rest is the installed app. Skipped
    /// when <c>CHEESECAD_HOME</c> or <c>CHEESEHUB_HOME</c> points elsewhere. Returns lines for the log.
    /// </summary>
    public static IReadOnlyList<string> MoveEarlierFolders() =>
        Environment.GetEnvironmentVariable(AppPaths.HomeVariable(AppName)) is { Length: > 0 } ||
        Environment.GetEnvironmentVariable("CHEESEHUB_HOME") is { Length: > 0 }
            ? []
            : MoveEarlierFolders(EarlierConfig, EarlierData, Paths);

    public static IReadOnlyList<string> MoveEarlierFolders(string earlierConfig, string earlierData, AppPaths paths)
    {
        var notes = new List<string>();
        foreach (var result in new[]
                 {
                     FolderMove.MoveOnce(earlierConfig, paths.Config),
                     FolderMove.MoveOnce(earlierData, paths.Data, ["recovery"]),
                 })
        {
            if (result.Note is { } note)
            {
                notes.Add(note);
            }
        }
        return notes;
    }

    private static string XdgHome(string variable, string fallback) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } dir && Path.IsPathRooted(dir)
            ? dir
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), fallback);
}
