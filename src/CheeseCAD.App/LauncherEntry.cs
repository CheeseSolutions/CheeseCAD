using CheeseSolutions.Avalonia;
using CheeseSolutions.Platform;

namespace CheeseCAD.App;

/// <summary>
/// The AppImage's applications-menu entry (CheeseSolutions.Avalonia <see cref="DesktopEntryViewModel"/>): an AppImage has
/// no installer, so Help ▸ Add to applications menu writes the entry. Same text as packaging/linux's desktop file.
/// </summary>
public static class LauncherEntry
{
    public static DesktopEntryInfo Info { get; } = new(
        CheeseApp.Id,
        CheeseApp.Id + ".desktop",
        CheeseApp.Name,
        "Parametric CAD",
        "Parametric solid modelling for 3D printing, with C# scripting",
        "Graphics;3DGraphics;Engineering;",
        "CAD;3D;STEP;STL;3MF;parametric;")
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
