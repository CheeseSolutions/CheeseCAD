using CheeseSolutions.Avalonia.Updates;

namespace CheeseCAD.App;

/// <summary>
/// CheeseCAD's names for the suite updater (CheeseSolutions.Updater; CheeseHub docs/standards/updater.md). Only a copy
/// that Velopack installed updates itself (the AppImage, the Windows install, the macOS app); a .deb, .rpm, tar.gz or a
/// development build is updated by its package manager or by hand. <c>CHEESECAD_UPDATE_SOURCE</c> (a folder or URL
/// with vpk's output) replaces GitHub, to try an update before publishing it.
/// </summary>
public static class AppUpdates
{
    /// <summary>This build's version, without the commit the SDK appends.</summary>
    public static string Version { get; } = typeof(AppUpdates).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
        .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion is { } v
            ? v.Split('+')[0]
            : "0.0.0";

    public static UpdaterOptions Options { get; } = new(AppFolders.AppName, "CheeseSolutions/CheeseCAD", Version)
    {
        HowToUpdate = "This copy of CheeseCAD is updated by its package manager or by hand; the AppImage and the Windows and macOS installs update themselves.",
    };

    /// <summary>The updater for this copy: Velopack when it installed it, else nothing.</summary>
    public static UpdateFlow Create(Settings settings) =>
        new(CheeseUpdates.Create(Options, settings.NightlyBuilds), new SettingsUpdateState(settings), Version);

    /// <summary>
    /// The update banner, What's new and the Updates settings (CheeseSolutions.Avalonia <see cref="UpdateBannerViewModel"/>,
    /// CheeseHub ADR 0018) on <paramref name="settings"/>; <paramref name="service"/> replaces this copy's updater in tests.
    /// </summary>
    public static UpdateBannerViewModel CreateBanner(Settings settings, IUpdateHost host, IUpdateService? service = null) =>
        new(Options, service is null ? Create(settings) : new UpdateFlow(service, new SettingsUpdateState(settings), Version), host);
}

/// <summary>
/// What the update banner needs from the main window. Before "Restart now" installs, unsaved changes are offered for
/// saving (<paramref name="confirmDiscard"/>: the window's Save / Don't save / Cancel); Cancel keeps CheeseCAD running and
/// the update stays downloaded for "When I quit". <paramref name="restarting"/> is told when the restart goes ahead (true:
/// don't ask again on close) and when it failed (false).
/// </summary>
public sealed class AppUpdateHost(Func<Task<bool>> confirmDiscard, Action<bool> restarting, Action<string> notify, Func<string, Task> openUrl) : IUpdateHost
{
    public async Task<bool> PrepareRestartAsync()
    {
        if (!await confirmDiscard().ConfigureAwait(true))
        {
            return false;
        }
        restarting(true);
        return true;
    }

    public void RestartFailed() => restarting(false);

    public void Notify(string message) => notify(message);

    public Task OpenUrlAsync(string url) => openUrl(url);
}

/// <summary>The updater's state in <see cref="Settings"/>.</summary>
public sealed class SettingsUpdateState(Settings settings) : IUpdateState
{
    public bool CheckForUpdates
    {
        get => settings.CheckForUpdates;
        set => settings.CheckForUpdates = value;
    }

    public string? SkippedVersion
    {
        get => settings.SkippedVersion;
        set => settings.SkippedVersion = value;
    }

    public string? PendingNotes
    {
        get => settings.PendingNotes;
        set => settings.PendingNotes = value;
    }

    public string? PendingNotesVersion
    {
        get => settings.PendingNotesVersion;
        set => settings.PendingNotesVersion = value;
    }

    public bool? NightlyBuilds
    {
        get => settings.NightlyBuilds;
        set => settings.NightlyBuilds = value;
    }

    public void Save() => settings.Save();
}
