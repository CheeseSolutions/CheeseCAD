using System.Text.Json;
using System.Text.Json.Serialization;
using CheeseCAD.Model;
using CheeseSolutions.Avalonia;
using CheeseSolutions.Platform;

namespace CheeseCAD.App;

/// <summary>
/// User settings, stored as JSON in <c>settings.json</c> in the suite's config folder (<see cref="AppFolders"/>):
/// <c>$XDG_CONFIG_HOME/CheeseHub/CheeseCAD</c>, <c>%APPDATA%\CheeseHub\CheeseCAD</c>,
/// <c>~/Library/Application Support/CheeseHub/CheeseCAD</c>. A broken file is kept as <c>settings.json.broken</c> and
/// the defaults are used (CheeseSolutions.Platform <c>JsonSettingsStore</c>).
/// </summary>
public sealed class Settings
{
    private JsonSettingsStore<Settings>? _store;

    public List<string> RecentFiles { get; set; } = [];

    /// <summary>Seconds between autosaves of unsaved work (0 turns autosave off).</summary>
    public int AutosaveSeconds { get; set; } = 60;

    public bool ShowGrid { get; set; } = true;

    /// <summary>Look for a new release at start (installs that update themselves: AppImage, Windows, macOS).</summary>
    public bool CheckForUpdates { get; set; } = true;
    public bool Orthographic { get; set; }

    /// <summary>System, Light, Dark or High contrast (CheeseSolutions.Avalonia <c>CheeseTheme.Choices</c>).</summary>
    public string Theme { get; set; } = "System";

    /// <summary>The release "Skip" was pressed for; not offered at start again.</summary>
    public string? SkippedVersion { get; set; }

    /// <summary>Notes of a downloaded update, shown once by the version they belong to.</summary>
    public string? PendingNotes { get; set; }
    public string? PendingNotesVersion { get; set; }

    /// <summary>Follow the nightly builds (installed copies; from the next start). Null: as the install was packed.</summary>
    public bool? NightlyBuilds { get; set; }

    /// <summary>The main window's last size, position and maximized state (CheeseSolutions.Avalonia); null: the default size, centred.</summary>
    public WindowPlacement? Window { get; set; }

    /// <summary>Last export choices: format extension, quality name, one file per body.</summary>
    public string ExportFormat { get; set; } = ".3mf";
    public string ExportQuality { get; set; } = "normal";
    public bool ExportSeparateFiles { get; set; }

    /// <summary>
    /// Keyboard shortcut overrides: command name (as in the menus, e.g. "Extrude") to a
    /// gesture such as "Ctrl+Shift+E", or "" to remove the shortcut.
    /// </summary>
    public Dictionary<string, string> Shortcuts { get; set; } = [];

    /// <summary>"orbit-middle": middle-drag orbits, right-drag pans. "fusion": middle-drag pans, Shift+middle orbits.</summary>
    public string Mouse { get; set; } = "orbit-middle";

    /// <summary>SHA-256 hashes of script code allowed to run (written here, or allowed when a design was opened).</summary>
    public HashSet<string> TrustedScripts { get; set; } = [];

    public static string FilePath => Path.Combine(AppFolders.Paths.Config, "settings.json");

    /// <summary>What went wrong reading the file (it was kept as <c>.broken</c>); null when it read fine or was new.</summary>
    [JsonIgnore]
    public string? LoadProblem => _store?.LoadProblem;

    public static Settings Load() => Load(FilePath);

    public static Settings Load(string path)
    {
        var store = JsonSettingsStore.Load(path, SettingsJson.Default.Settings);
        store.Settings._store = store;
        return store.Settings;
    }

    /// <summary>Writes the file. Settings are a convenience: a failure is ignored.</summary>
    public void Save() => _store?.Save();

    public void AddRecent(string path)
    {
        path = Path.GetFullPath(path);
        RecentFiles.Remove(path);
        RecentFiles.Insert(0, path);
        if (RecentFiles.Count > 10)
        {
            RecentFiles.RemoveRange(10, RecentFiles.Count - 10);
        }
        Save();
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(Settings))]
internal sealed partial class SettingsJson : JsonSerializerContext;

/// <summary>
/// Autosave for crash recovery: unsaved work is written to <c>recovery</c> in the suite's data folder
/// (<see cref="AppFolders"/>: <c>$XDG_DATA_HOME/CheeseHub/CheeseCAD</c>, <c>%LOCALAPPDATA%\CheeseHub\CheeseCAD</c>) now and then, and
/// removed when the document is saved or closed normally. Files left behind after a
/// crash are offered for recovery at the next start.
/// </summary>
public static class Recovery
{
    public sealed record Entry(string File, string? OriginalPath, DateTime SavedAt);

    private sealed record Meta(string? OriginalPath, DateTime SavedAt);

    public static string Directory => Path.Combine(AppFolders.Paths.Data, "recovery");

    /// <summary>A recovery file name for this run of the app (unique per process).</summary>
    public static string NewSlot() =>
        Path.Combine(Directory, $"{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}.cheesecad");

    public static void Write(string slot, Document document, string? originalPath)
    {
        System.IO.Directory.CreateDirectory(Directory);
        document.Save(slot);
        File.WriteAllText(slot + ".meta", JsonSerializer.Serialize(new Meta(originalPath, DateTime.Now)));
    }

    public static void Delete(string slot)
    {
        try
        {
            File.Delete(slot);
            File.Delete(slot + ".meta");
        }
        catch (IOException)
        {
        }
    }

    /// <summary>Recovery files left by earlier runs that are no longer running.</summary>
    public static IReadOnlyList<Entry> Leftovers()
    {
        if (!System.IO.Directory.Exists(Directory))
        {
            return [];
        }
        var entries = new List<Entry>();
        foreach (var file in System.IO.Directory.GetFiles(Directory, "*.cheesecad"))
        {
            // Another CheeseCAD still running owns its file.
            if (Path.GetFileNameWithoutExtension(file).Split('-') is [_, _, var pid] && int.TryParse(pid, out var id) && IsRunning(id))
            {
                continue;
            }
            Meta? meta = null;
            try
            {
                meta = JsonSerializer.Deserialize<Meta>(File.ReadAllText(file + ".meta"));
            }
            catch (Exception e) when (e is IOException or JsonException)
            {
            }
            entries.Add(new Entry(file, meta?.OriginalPath, meta?.SavedAt ?? File.GetLastWriteTime(file)));
        }
        return [.. entries.OrderByDescending(e => e.SavedAt)];
    }

    private static bool IsRunning(int pid)
    {
        if (pid == Environment.ProcessId)
        {
            return false;
        }
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            // Started as an apphost ("CheeseCAD.App") or through "dotnet CheeseCAD.App.dll".
            return !process.HasExited && (process.ProcessName.Contains("cheesecad", StringComparison.OrdinalIgnoreCase) || process.ProcessName == "dotnet");
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
