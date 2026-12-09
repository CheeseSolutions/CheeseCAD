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
    public static UpdateFlow Create(Settings settings)
    {
        // Hub 0.7.0-preview.2's Create throws where Program's startup hooks did not run (tests); fixed on hub main,
        // drop this check with the 0.7.0 pin.
        var service = Velopack.Locators.VelopackLocator.IsCurrentSet
            ? CheeseUpdates.Create(Options, settings.NightlyBuilds)
            : (IUpdateService)new NoUpdateService();
        return new(service, new SettingsUpdateState(settings), Version);
    }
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
