namespace CheeseCAD.App;

/// <summary>
/// In-app updates through Velopack, from the GitHub releases (CheeseHub docs/standards/updater.md). Only a copy that
/// Velopack installed updates itself (the AppImage, the Windows install, the macOS app); a .deb, .rpm, tar.gz or a
/// development build is updated by its package manager or by hand. A nightly install (channel <c>&lt;rid&gt;-nightly</c>)
/// also reads prereleases, so it moves to newer nightlies; a stable install never sees them. To be replaced by the
/// suite's CheeseSolutions.Updater (CheeseHub P4).
/// </summary>
public sealed class Updates
{
    public const string RepositoryUrl = "https://github.com/CheeseSolutions/CheeseCAD";

    // Null where VelopackApp.Run() did not start (tests, other hosts): nothing to update.
    private readonly Velopack.UpdateManager? _manager;

    public Updates()
    {
        if (!Velopack.Locators.VelopackLocator.IsCurrentSet)
        {
            return;
        }
        // CHEESECAD_UPDATE_SOURCE: a folder or URL with vpk's output, to try an update before publishing it.
        var source = Environment.GetEnvironmentVariable("CHEESECAD_UPDATE_SOURCE");
        _manager = string.IsNullOrEmpty(source)
            ? new(new Velopack.Sources.GithubSource(RepositoryUrl, null, IsNightlyChannel(InstalledChannel)))
            : new(source);
    }

    /// <summary>Whether this copy can update itself: Velopack installed it.</summary>
    public bool CanUpdate => _manager?.IsInstalled == true;

    /// <summary>The newest release when it is newer than this copy, downloaded and ready to apply; otherwise null.</summary>
    public async Task<Velopack.UpdateInfo?> DownloadNewerAsync()
    {
        if (_manager is not { IsInstalled: true })
        {
            return null;
        }
        var update = await _manager.CheckForUpdatesAsync();
        if (update is null)
        {
            return null;
        }
        await _manager.DownloadUpdatesAsync(update);
        return update;
    }

    /// <summary>Installs <paramref name="update"/> and starts the new version; this process exits.</summary>
    public void ApplyAndRestart(Velopack.UpdateInfo update) => _manager?.ApplyUpdatesAndRestart(update.TargetFullRelease);

    /// <summary>Installs <paramref name="update"/> once this process has exited, without starting it.</summary>
    public void ApplyOnExit(Velopack.UpdateInfo update) =>
        _manager?.WaitExitThenApplyUpdates(update.TargetFullRelease, silent: true, restart: false);

    /// <summary>The release page of <paramref name="update"/>.</summary>
    public static Uri ReleasePage(Velopack.UpdateInfo update) => new($"{RepositoryUrl}/releases/tag/v{update.TargetFullRelease.Version}");

    /// <summary>Nightlies are packed on the channel <c>&lt;rid&gt;-nightly</c> and published as GitHub prereleases.</summary>
    public static bool IsNightlyChannel(string? channel) =>
        channel is not null && channel.EndsWith("-nightly", StringComparison.Ordinal);

    /// <summary>The channel this copy was packed on; null when Velopack did not install it.</summary>
    private static string? InstalledChannel =>
        Velopack.Locators.VelopackLocator.IsCurrentSet ? Velopack.Locators.VelopackLocator.Current.Channel : null;
}
