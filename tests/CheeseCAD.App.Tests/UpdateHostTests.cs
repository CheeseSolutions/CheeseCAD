using CheeseSolutions.Avalonia;
using CheeseSolutions.Avalonia.Updates;
using CheeseSolutions.Updater;

namespace CheeseCAD.App.Tests;

/// <summary>
/// The suite's update banner on CheeseCAD's settings and main-window hooks (<see cref="AppUpdateHost"/>), against a fake
/// release source: "Restart now" asks to save first, and Cancel keeps CheeseCAD running.
/// </summary>
public sealed class UpdateHostTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("cheesecad-update-host-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class FakeUpdates : IUpdateService
    {
        public List<string> Calls { get; } = [];

        public Exception? ApplyFails { get; set; }

        public UpdateMode Mode => UpdateMode.InApp;

        public Task<AvailableUpdate?> CheckAsync(CancellationToken ct = default)
        {
            Calls.Add("check");
            return Task.FromResult<AvailableUpdate?>(new AvailableUpdate("99.0.0", "- New things", "https://example.invalid/99.0.0"));
        }

        public Task DownloadAsync(AvailableUpdate update, Action<int> progress, CancellationToken ct = default)
        {
            Calls.Add("download " + update.Version);
            return Task.CompletedTask;
        }

        public void ApplyAndRestart(AvailableUpdate update)
        {
            if (ApplyFails is { } e)
            {
                throw e;
            }
            Calls.Add("restart " + update.Version);
        }

        public void ApplyOnExit(AvailableUpdate update) => Calls.Add("on-quit " + update.Version);
    }

    /// <summary>The main window's side: the save prompt's answer, and what it was told.</summary>
    private sealed class FakeWindow
    {
        public bool SaveOrDiscard { get; set; } = true;

        public List<string> Calls { get; } = [];

        public AppUpdateHost Host() => new(
            () =>
            {
                Calls.Add("ask to save");
                return Task.FromResult(SaveOrDiscard);
            },
            restarting => Calls.Add(restarting ? "restarting" : "restart failed"),
            message => Calls.Add("notify " + message),
            url =>
            {
                Calls.Add("open " + url);
                return Task.CompletedTask;
            });
    }

    private async Task<UpdateBannerViewModel> Offered(FakeWindow window, FakeUpdates updates)
    {
        var banner = AppUpdates.CreateBanner(Settings.Load(Path.Combine(_dir, "settings.json")), window.Host(), updates);
        await banner.CheckOnStartAsync();
        Assert.True(banner.ShowBanner);
        return banner;
    }

    [Fact]
    public async Task Restart_now_asks_to_save_and_restarts()
    {
        var updates = new FakeUpdates();
        var window = new FakeWindow();
        var banner = await Offered(window, updates);

        await banner.RestartNowCommand.ExecuteAsync();

        Assert.Equal(["ask to save", "restarting"], window.Calls);
        Assert.Equal(["check", "download 99.0.0", "restart 99.0.0"], updates.Calls);
    }

    [Fact]
    public async Task Cancelling_the_save_prompt_keeps_CheeseCAD_running()
    {
        var updates = new FakeUpdates();
        var window = new FakeWindow { SaveOrDiscard = false };
        var banner = await Offered(window, updates);

        await banner.RestartNowCommand.ExecuteAsync();

        Assert.Equal(["ask to save"], window.Calls);
        Assert.DoesNotContain(updates.Calls, c => c.StartsWith("restart", StringComparison.Ordinal));
        // The update stays offered: "When I quit" still installs it.
        await banner.WhenIQuitCommand.ExecuteAsync();
        Assert.Equal("on-quit 99.0.0", updates.Calls[^1]);
    }

    [Fact]
    public async Task A_failed_restart_is_undone_and_reported()
    {
        var updates = new FakeUpdates { ApplyFails = new IOException("locked") };
        var window = new FakeWindow();
        var banner = await Offered(window, updates);

        await banner.RestartNowCommand.ExecuteAsync();

        Assert.Equal(["ask to save", "restarting", "restart failed", "notify Could not install the update: locked"], window.Calls);
    }

    [Fact]
    public void The_window_placement_lives_in_the_settings_file()
    {
        var path = Path.Combine(_dir, "settings.json");
        var settings = Settings.Load(path);
        Assert.Null(settings.Window);
        settings.Window = new WindowPlacement { Width = 1200, Height = 800, X = 40, Y = 60, Maximized = true };
        settings.Save();

        Assert.Contains("\"window\": {", File.ReadAllText(path), StringComparison.Ordinal);
        var again = Settings.Load(path).Window;
        Assert.NotNull(again);
        Assert.Equal((1200d, 800d, (int?)40, (int?)60, true), (again.Width, again.Height, again.X, again.Y, again.Maximized));
    }
}
