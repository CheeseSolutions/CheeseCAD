using CheeseSolutions.Avalonia;
using CheeseSolutions.Platform;

namespace CheeseCAD.App.Tests;

public sealed class LauncherEntryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("cheesecad-launcher-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private DesktopEntryViewModel Entry(string? appImage = "/opt/CheeseCAD.AppImage") =>
        new(LauncherEntry.Info, typeof(MainWindow).Assembly, _ => { }) { AppImagePath = appImage, DataHome = Path.Combine(_dir, "xdg") };

    [Fact]
    public void An_AppImage_not_in_the_menu_hints_once_and_remembers()
    {
        var path = Path.Combine(_dir, "settings.json");
        Assert.True(LauncherEntry.ShouldHint(Entry(), Settings.Load(path)));
        Assert.True(Settings.Load(path).DesktopEntryHinted);
        Assert.False(LauncherEntry.ShouldHint(Entry(), Settings.Load(path)));
    }

    [Fact]
    public void Other_installs_never_hint()
    {
        var settings = Settings.Load(Path.Combine(_dir, "settings.json"));
        Assert.False(LauncherEntry.ShouldHint(Entry(appImage: null), settings));
        Assert.False(settings.DesktopEntryHinted);
    }

    [Fact]
    public void The_entry_opens_one_design_and_matches_the_window()
    {
        var entry = Entry();
        Assert.True(entry.Check());
        Assert.Equal(DesktopEntryStatus.Missing, entry.Status);
        var text = DesktopEntryText(LauncherEntry.Info, "/opt/CheeseCAD.AppImage", Path.Combine(_dir, "xdg"));
        Assert.Contains("Exec=/opt/CheeseCAD.AppImage %f\n", text, StringComparison.Ordinal);
        Assert.Contains("StartupWMClass=io.github.CheeseSolutions.CheeseCAD\n", text, StringComparison.Ordinal);
        Assert.Contains("Categories=Graphics;3DGraphics;Engineering;\n", text, StringComparison.Ordinal);
    }

    private static string DesktopEntryText(DesktopEntryInfo info, string appImage, string dataHome)
    {
        DesktopEntry.Register(info, appImage, dataHome, [1]);
        return File.ReadAllText(DesktopEntry.DesktopFilePath(info, dataHome));
    }
}
