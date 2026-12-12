using CheeseSolutions.Avalonia;
using CheeseSolutions.Platform;

namespace CheeseCAD.App;

/// <summary>
/// The AppImage's applications-menu entry (CheeseSolutions.Avalonia <see cref="DesktopEntryViewModel"/>): an AppImage has
/// no installer, so Help ▸ Add to applications menu writes the entry. Its text is the SDK's <see cref="CheeseApp"/>
/// (the metainfo's and the desktop file's GenericName), the same as the packages'.
/// </summary>
public static class LauncherEntry
{
    public static DesktopEntryInfo Info { get; } = new(
        CheeseApp.Id,
        CheeseApp.Id + ".desktop",
        CheeseApp.Name,
        CheeseApp.GenericName,
        CheeseApp.Summary,
        CheeseApp.Categories,
        CheeseApp.Keywords)
    {
        ExecArguments = "%f",
    };

    /// <summary>On start: true once, when this AppImage is not in the launcher, to point at the Help menu.</summary>
    public static bool ShouldHint(DesktopEntryViewModel entry, Settings settings)
    {
        if (!entry.Check() || settings.DesktopEntryHinted)
        {
            return false;
        }
        settings.DesktopEntryHinted = true;
        settings.Save();
        return true;
    }
}
