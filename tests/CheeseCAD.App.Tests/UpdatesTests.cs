using CheeseSolutions.Platform;
using CheeseSolutions.Updater;

namespace CheeseCAD.App.Tests;

public sealed class UpdatesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("cheesecad-updates-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void A_development_build_does_not_update_itself()
    {
        var flow = AppUpdates.Create(Settings.Load(Path.Combine(_dir, "settings.json")));
        Assert.Equal(UpdateMode.None, flow.Service.Mode);
        Assert.False(flow.CanCheck);
    }

    [Fact]
    public void The_update_state_lives_in_the_settings_file()
    {
        var path = Path.Combine(_dir, "settings.json");
        var settings = Settings.Load(path);
        var state = settings.Updates.Bind(settings.Save);
        (state.SkippedVersion, state.PendingNotes, state.PendingNotesVersion, state.NightlyBuilds, state.CheckForUpdates) = ("0.2.0", "## Fixes", "0.3.0", true, false);
        state.Save();

        var text = File.ReadAllText(path);
        Assert.Contains("\"skippedVersion\": \"0.2.0\"", text, StringComparison.Ordinal);
        Assert.Contains("\"nightlyBuilds\": true", text, StringComparison.Ordinal);
        Assert.DoesNotContain("loadProblem", text, StringComparison.Ordinal);
        var again = Settings.Load(path);
        Assert.Equal(("0.2.0", "## Fixes", "0.3.0", true, false),
            (again.Updates.SkippedVersion, again.Updates.PendingNotes, again.Updates.PendingNotesVersion, again.Updates.NightlyBuilds, again.Updates.CheckForUpdates));
    }

    [Fact]
    public void The_update_fields_of_0_3_move_into_updates_once()
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """
            { "theme": "Dark", "checkForUpdates": false, "skippedVersion": "0.4.0", "pendingNotes": "## Fixes",
              "pendingNotesVersion": "0.3.1", "nightlyBuilds": true }
            """);

        var settings = Settings.Load(path);

        Assert.Equal("Dark", settings.Theme);
        Assert.Equal((false, "0.4.0", "## Fixes", "0.3.1", true),
            (settings.Updates.CheckForUpdates, settings.Updates.SkippedVersion, settings.Updates.PendingNotes, settings.Updates.PendingNotesVersion, settings.Updates.NightlyBuilds));
        var text = File.ReadAllText(path);
        Assert.Contains("\"updates\": {", text, StringComparison.Ordinal);
        Assert.Equal("0.4.0", Settings.Load(path).Updates.SkippedVersion);
    }

    [Fact]
    public void A_settings_file_from_0_1_still_reads_and_a_broken_one_is_kept_aside()
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """{ "recentFiles": ["/a.cheesecad"], "autosaveSeconds": 30, "mouse": "fusion" }""");
        var settings = Settings.Load(path);
        Assert.Equal(["/a.cheesecad"], settings.RecentFiles);
        Assert.Equal(30, settings.AutosaveSeconds);
        Assert.Equal("fusion", settings.Mouse);
        Assert.Null(settings.Updates.NightlyBuilds);

        File.WriteAllText(path, "{ not json");
        var broken = Settings.Load(path);
        Assert.NotNull(broken.LoadProblem);
        Assert.Equal(60, broken.AutosaveSeconds);
        Assert.True(File.Exists(path + ".broken"));
    }

    [Fact]
    public void Earlier_folders_move_once_and_the_installed_app_stays()
    {
        var earlierConfig = Directory.CreateDirectory(Path.Combine(_dir, "old-config")).FullName;
        var earlierData = Directory.CreateDirectory(Path.Combine(_dir, "old-data")).FullName;
        File.WriteAllText(Path.Combine(earlierConfig, "settings.json"), "{}");
        Directory.CreateDirectory(Path.Combine(earlierData, "recovery"));
        File.WriteAllText(Path.Combine(earlierData, "recovery", "x.cheesecad"), "design");
        File.WriteAllText(Path.Combine(earlierData, "Update.exe"), ""); // Velopack's install on Windows
        var paths = new AppPaths(Path.Combine(_dir, "new", "config"), Path.Combine(_dir, "new", "data"),
            Path.Combine(_dir, "new", "cache"), Path.Combine(_dir, "new", "data", "logs"));

        var notes = AppFolders.MoveEarlierFolders(earlierConfig, earlierData, paths);

        Assert.Equal(2, notes.Count);
        Assert.True(File.Exists(Path.Combine(paths.Config, "settings.json")));
        Assert.True(File.Exists(Path.Combine(paths.Data, "recovery", "x.cheesecad")));
        Assert.False(Directory.Exists(earlierConfig));
        Assert.True(File.Exists(Path.Combine(earlierData, "Update.exe")));
        Assert.False(Directory.Exists(Path.Combine(earlierData, "recovery")));
        Assert.Empty(AppFolders.MoveEarlierFolders(earlierConfig, earlierData, paths));
    }
}
