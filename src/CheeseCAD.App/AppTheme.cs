using System.Numerics;
using Avalonia;
using Avalonia.Media;
using CheeseSolutions.Avalonia;
using CheeseSolutions.Theme;

namespace CheeseCAD.App;

/// <summary>
/// CheeseCAD's colours: the suite palette (CheeseSolutions.Avalonia, blue accent) and CheeseCAD's own CAD colours
/// (CheeseHub ADR 0017). Every colour in the app comes from here; brushes are the theme's live ones, so they follow a
/// switch. Controls that draw themselves call <see cref="Follow"/> to redraw on one.
/// </summary>
internal static class AppTheme
{
    public const string AxisX = "AxisX";
    public const string AxisY = "AxisY";
    public const string AxisZ = "AxisZ";
    public const string Selection = "Selection";
    public const string PreSelection = "PreSelection";
    public const string Construction = "Construction";

    private static readonly IReadOnlyDictionary<string, VariantColor> AppColors = new Dictionary<string, VariantColor>
    {
        // Dark / light / high contrast. X is danger's red, Y series green, Z the blue accent, construction warning's orange.
        [AxisX] = new(Rgba.Parse("#f05252"), Rgba.Parse("#d02525"), Rgba.Parse("#ff6b6b")),
        [AxisY] = new(Rgba.Parse("#4ade80"), Rgba.Parse("#16a34a"), Rgba.Parse("#86efac")),
        [AxisZ] = new(Rgba.Parse("#5aaaff"), Rgba.Parse("#1d63d8"), Rgba.Parse("#8cc4ff")),
        [Selection] = new(Rgba.Parse("#facc15"), Rgba.Parse("#a16207"), Rgba.Parse("#fde047")),
        [PreSelection] = new(Rgba.Parse("#fef08a"), Rgba.Parse("#ca8a04"), Rgba.Parse("#fef9c3")),
        [Construction] = new(Rgba.Parse("#fb923c"), Rgba.Parse("#c2410c"), Rgba.Parse("#fdba74")),
    };

    /// <summary>
    /// Body colours, in body order: a model's look, the same in every variant (lit and shaded, they read on any
    /// background).
    /// </summary>
    public static Vector3[] BodyColors { get; } =
    [
        new(0.93f, 0.74f, 0.27f),
        new(0.62f, 0.70f, 0.78f),
        new(0.55f, 0.76f, 0.55f),
        new(0.85f, 0.55f, 0.45f),
        new(0.70f, 0.60f, 0.82f),
    ];

    private static CheeseTheme? _current;

    /// <summary>The theme; created by <see cref="Start"/> before any window.</summary>
    public static CheeseTheme Current => _current ?? throw new InvalidOperationException("AppTheme.Start has not run");

    public static void Start(Application app, string? choice) => _current = new CheeseTheme(app, SuiteAccent.Blue, choice, AppColors);

    /// <summary>The live brush for a <see cref="ThemeKeys"/> key or a CheeseCAD colour.</summary>
    public static IBrush Brush(string key) => Current.Brush(key);

    /// <summary>The current colour of a key.</summary>
    public static Color Color(string key) => Current.Color(key);

    /// <summary>The current colour of a key for the OpenGL renderer (0–1 RGB).</summary>
    public static Vector3 Rgb(string key)
    {
        var c = Current.Color(key);
        return new Vector3(c.R / 255f, c.G / 255f, c.B / 255f);
    }

    /// <summary>A key's colour at <paramref name="opacity"/>, as a new brush: for drawing code, which takes a fresh one per frame.</summary>
    public static IBrush Brush(string key, double opacity) => new SolidColorBrush(Current.Color(key), opacity);

    /// <summary>A key's colour at <paramref name="opacity"/> that follows a switch: for controls built once. Not for drawing code (it subscribes).</summary>
    public static IBrush LiveBrush(string key, double opacity)
    {
        var brush = new SolidColorBrush(Current.Color(key), opacity);
        Current.Tick += () => brush.Color = Current.Color(key);
        return brush;
    }

    /// <summary>Calls <paramref name="redraw"/> (default: InvalidateVisual) on every theme change frame while <paramref name="visual"/> is shown.</summary>
    public static void Follow(Visual visual, Action? redraw = null)
    {
        redraw ??= visual.InvalidateVisual;
        void OnTick() => redraw();
        visual.AttachedToVisualTree += (_, _) => Current.Tick += OnTick;
        visual.DetachedFromVisualTree += (_, _) => Current.Tick -= OnTick;
    }
}
