using System.Text.Json;
using System.Text.Json.Serialization;
using CheeseCAD.Model;

namespace CheeseCAD.App;

/// <summary>
/// User settings, stored as JSON in <c>$XDG_CONFIG_HOME/cheesecad/settings.json</c>
/// (<c>~/.config/cheesecad</c>), or <c>%APPDATA%\CheeseCAD</c> on Windows. Unknown or broken files fall back to defaults.
/// </summary>
public sealed class Settings
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public List<string> RecentFiles { get; set; } = [];

    /// <summary>Seconds between autosaves of unsaved work (0 turns autosave off).</summary>
    public int AutosaveSeconds { get; set; } = 60;

    public bool ShowGrid { get; set; } = true;

    /// <summary>Look for a new release at start (installs that update themselves: AppImage, Windows, macOS).</summary>
    public bool CheckForUpdates { get; set; } = true;
    public bool Orthographic { get; set; }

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

    public static string Directory
    {
        get
        {
            if (OperatingSystem.IsWindows())
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CheeseCAD");
            }
            var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (string.IsNullOrEmpty(config))
            {
                config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            }
            return Path.Combine(config, "cheesecad");
        }
    }

    public static string FilePath => Path.Combine(Directory, "settings.json");

    public static Settings Load()
    {
        try
        {
            return File.Exists(FilePath) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new() : new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    public void Save()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Settings are a convenience; never fail the app over them.
        }
    }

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

/// <summary>
/// Autosave for crash recovery: unsaved work is written to
/// <c>$XDG_DATA_HOME/cheesecad/recovery</c> (<c>~/.local/share/...</c>; <c>%LOCALAPPDATA%\CheeseCAD\recovery</c> on Windows) now and then, and
/// removed when the document is saved or closed normally. Files left behind after a
/// crash are offered for recovery at the next start.
/// </summary>
public static class Recovery
{
    public sealed record Entry(string File, string? OriginalPath, DateTime SavedAt);

    private sealed record Meta(string? OriginalPath, DateTime SavedAt);

    public static string Directory
    {
        get
        {
            if (OperatingSystem.IsWindows())
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CheeseCAD", "recovery");
            }
            var data = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (string.IsNullOrEmpty(data))
            {
                data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
            }
            return Path.Combine(data, "cheesecad", "recovery");
        }
    }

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
