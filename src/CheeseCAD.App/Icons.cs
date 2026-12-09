using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using CheeseSolutions.Avalonia;

namespace CheeseCAD.App;

/// <summary>
/// CheeseCAD's own icon set: vector paths on a 24×24 grid, drawn in a few roles
/// (outline, accent for what the command makes, body fill, ...), so they stay crisp
/// at any size and match the dark theme.
/// </summary>
public static class Icons
{
    // Layer roles: s = outline, a = accent stroke (the new/affected part), d = dashed outline,
    // e = dashed accent, f = body fill (with outline), F = accent fill, p = point (accent fill),
    // r = red stroke, g = green stroke, o = orange (construction) dashed.
    private static readonly Dictionary<string, (char Role, string Path)[]> Definitions = new(StringComparer.Ordinal)
    {
        // ------------------------------------------------------------ file / edit
        ["new"] = [('s', "M6,3 H14 L19,8 V21 H6 Z"), ('s', "M14,3 V8 H19"), ('a', "M12.5,12 V18 M9.5,15 H15.5")],
        ["open"] = [('s', "M3,6 H9 L11,8 H20 V19 H3 Z"), ('F', "M3,19 L6,11 H22 L19,19 Z")],
        ["save"] = [('s', "M4,4 H17 L20,7 V20 H4 Z"), ('s', "M8,4 V9 H15 V4"), ('a', "M7,20 V14 H17 V20")],
        ["undo"] = [('s', "M5,10 H15 A5,5 0 0,1 15,20 H10"), ('a', "M9,6 L5,10 L9,14")],
        ["redo"] = [('s', "M19,10 H9 A5,5 0 0,0 9,20 H14"), ('a', "M15,6 L19,10 L15,14")],

        // ------------------------------------------------------------ solid
        ["sketch"] = [('s', "M2,17 L8,11 H22 L16,17 Z"), ('a', "M9,15 L18,6 L20,8 L11,17 L8,18 Z"), ('a', "M16,8 L18,10")],
        ["extrude"] = [('f', "M5,12 L12,8.5 L19,12 V17 L12,20.5 L5,17 Z"), ('s', "M5,12 L12,15.5 L19,12 M12,15.5 V20.5"), ('a', "M12,12 V2 M8.8,5.2 L12,2 L15.2,5.2")],
        ["revolve"] = [('d', "M9,2 V22"), ('F', "M12,4 H18 V14 H12 Z"), ('a', "M3.5,16 A6.5,3 0 0,0 15,18.6"), ('a', "M12,16.8 L15,18.6 L12.6,21.3")],
        ["hole"] = [('f', "M3,10 L12,6 L21,10 L21,16 L12,20 L3,16 Z"), ('s', "M3,10 L12,14 L21,10 M12,14 V20"), ('a', "M9.5,10 A2.6,1.3 0 1,0 14.5,10 A2.6,1.3 0 1,0 9.5,10 Z"), ('a', "M9.5,10 V14 M14.5,10 V14")],
        ["fillet"] = [('f', "M4,20 V11 A7,7 0 0,1 11,4 H20 V20 Z"), ('a', "M4,11 A7,7 0 0,1 11,4")],
        ["chamfer"] = [('f', "M4,20 V10 L10,4 H20 V20 Z"), ('a', "M4,10 L10,4")],
        ["shell"] = [('f', "M4,7 L12,3 L20,7 V17 L12,21 L4,17 Z"), ('a', "M7,8.5 L12,6 L17,8.5 V15 L12,17.5 L7,15 Z")],
        ["combine"] = [('f', "M3,9 H14 V20 H3 Z"), ('F', "M10,4 H21 V15 H10 Z")],
        ["linear"] = [('f', "M2,9 H8 V15 H2 Z"), ('d', "M9,9 H15 V15 H9 Z M16,9 H22 V15 H16 Z"), ('a', "M5,19 H19 M16.5,17 L19,19 L16.5,21")],
        ["circular"] = [('f', "M10,2.5 H14 V6.5 H10 Z"), ('d', "M17.5,10 H21.5 V14 H17.5 Z M10,17.5 H14 V21.5 H10 Z M2.5,10 H6.5 V14 H2.5 Z"), ('a', "M17,5 A8,8 0 0,1 19.5,8"), ('p', "M11,12 A1,1 0 1,0 13,12 A1,1 0 1,0 11,12 Z")],
        ["mirror"] = [('d', "M12,2 V22"), ('f', "M3,7 L9,12 L3,17 Z"), ('F', "M21,7 L15,12 L21,17 Z")],
        ["plane"] = [('s', "M2,19 L7,14 H22 L17,19 Z"), ('F', "M2,10 L7,5 H22 L17,10 Z"), ('a', "M12,17 V11")],
        ["script"] = [('a', "M9,4 C6,4 7.5,9 7,10.5 C6.7,11.5 5.5,12 4,12 C5.5,12 6.7,12.5 7,13.5 C7.5,15 6,20 9,20"), ('a', "M15,4 C18,4 16.5,9 17,10.5 C17.3,11.5 18.5,12 20,12 C18.5,12 17.3,12.5 17,13.5 C16.5,15 18,20 15,20"), ('p', "M11,12 A1,1 0 1,0 13,12 A1,1 0 1,0 11,12 Z")],
        ["import"] = [('f', "M6,11 L13,8 L20,11 V18 L13,21 L6,18 Z"), ('a', "M2,4 L9,11 M9,6 V11 H4")],
        ["export"] = [('f', "M4,11 L11,8 L18,11 V18 L11,21 L4,18 Z"), ('a', "M14,9 L21,2 M16,2 H21 V7")],
        ["measure"] = [('s', "M2,16 L16,2 L22,8 L8,22 Z"), ('a', "M6,12 L8,14 M9,9 L12,12 M12,6 L14,8 M15,3 L18,6")],
        ["parameters"] = [('s', "M4,6 H20 M4,12 H20 M4,18 H20"), ('a', "M14,4 V8 M8,10 V14 M16,16 V20")],
        ["settings"] = [('s', "M12,2.5 L14,5 L17.5,4.5 L18,8 L21,10 L19.5,13 L21,16 L18,17 L17.5,20 L14,19.5 L12,22 L10,19.5 L6.5,20 L6,17 L3,16 L4.5,13 L3,10 L6,8 L6.5,4.5 L10,5 Z"), ('a', "M9,12 A3,3 0 1,0 15,12 A3,3 0 1,0 9,12 Z")],

        // ------------------------------------------------------------ sketch tools
        ["select"] = [('s', "M6,3 V19 L10,15 L13,21 L15.5,20 L12.5,14 H18 Z")],
        ["lasso"] = [('e', "M12,3 C18,3 21,6 21,9 C21,12.5 17,15 12,15 C7,15 3,12.5 3,9 C3,6 6,3 12,3 Z"), ('s', "M7,14 C4,17 9,18 6,22")],
        ["line"] = [('s', "M5,19 L19,5"), ('p', "M3,17 H7 V21 H3 Z M17,3 H21 V7 H17 Z")],
        ["rectangle"] = [('s', "M4,6 H20 V18 H4 Z"), ('p', "M2.5,4.5 H5.5 V7.5 H2.5 Z M18.5,16.5 H21.5 V19.5 H18.5 Z")],
        ["center-rectangle"] = [('s', "M4,6 H20 V18 H4 Z"), ('d', "M4,6 L20,18"), ('p', "M10.5,10.5 H13.5 V13.5 H10.5 Z M18.5,16.5 H21.5 V19.5 H18.5 Z")],
        ["circle"] = [('s', "M4,12 A8,8 0 1,0 20,12 A8,8 0 1,0 4,12 Z"), ('d', "M12,12 H20"), ('p', "M10.5,10.5 H13.5 V13.5 H10.5 Z")],
        ["polygon"] = [('d', "M3,12 A9,9 0 1,0 21,12 A9,9 0 1,0 3,12 Z"), ('s', "M21,12 L16.5,19.8 H7.5 L3,12 L7.5,4.2 H16.5 Z"), ('p', "M10.5,10.5 H13.5 V13.5 H10.5 Z")],
        ["polygon-circumscribed"] = [('d', "M4.5,12 A7.5,7.5 0 1,0 19.5,12 A7.5,7.5 0 1,0 4.5,12 Z"), ('s', "M20.7,12 L16.3,19.5 H7.7 L3.3,12 L7.7,4.5 H16.3 Z"), ('p', "M10.5,10.5 H13.5 V13.5 H10.5 Z")],
        ["arc"] = [('s', "M4,17 A8,8 0 0,1 20,17"), ('d', "M4,17 H20"), ('p', "M10.5,15.5 H13.5 V18.5 H10.5 Z")],
        ["three-point-arc"] = [('s', "M3,18 A10,10 0 0,1 21,18"), ('p', "M1.5,16.5 H4.5 V19.5 H1.5 Z M10.5,6.5 H13.5 V9.5 H10.5 Z M19.5,16.5 H22.5 V19.5 H19.5 Z")],
        ["tangent-arc"] = [('s', "M2,19 H11"), ('a', "M11,19 A7,7 0 0,0 18,12 A7,7 0 0,0 11,5"), ('p', "M9.5,17.5 H12.5 V20.5 H9.5 Z")],
        ["point"] = [('d', "M12,3 V21 M3,12 H21"), ('p', "M9.5,9.5 H14.5 V14.5 H9.5 Z")],
        ["sketch-fillet"] = [('s', "M5,3 V11 M13,19 H21"), ('a', "M5,11 A8,8 0 0,0 13,19"), ('d', "M5,11 V19 H13")],
        ["trim"] = [('s', "M8,3 V21 M16,3 V21 M3,12 H8 M16,12 H21"), ('r', "M9.5,12 H14.5"), ('r', "M10,9 L14,15 M14,9 L10,15")],
        ["extend"] = [('s', "M3,12 H12 M20,3 V21"), ('e', "M12,12 H19"), ('a', "M16,9 L19,12 L16,15")],
        ["offset"] = [('s', "M3,20 C6,10 18,10 21,20"), ('a', "M3,14 C6,4 18,4 21,14"), ('d', "M12,12.5 V7.5")],
        ["sketch-mirror"] = [('d', "M12,2 V22"), ('s', "M3,7 L9,12 L3,17 Z"), ('a', "M21,7 L15,12 L21,17 Z")],
        ["project"] = [('f', "M7,4 L12,2 L17,4 V8 L12,10 L7,8 Z"), ('a', "M12,11 V17 M9.5,14.5 L12,17 L14.5,14.5"), ('s', "M2,21 L6,18 H22 L18,21 Z")],
        ["dimension"] = [('s', "M3,8 V19 M21,8 V19"), ('a', "M3,15 H21 M6,12.5 L3,15 L6,17.5 M18,12.5 L21,15 L18,17.5"), ('s', "M9,10 V5 M9,5 L7.5,6.5 M13,5 H15.5 V7 H13 V10 H15.5")],
        ["construction"] = [('o', "M4,20 L20,4"), ('p', "M2,18 H6 V22 H2 Z M18,2 H22 V6 H18 Z")],
        ["delete"] = [('s', "M5,7 H19 M10,7 V4 H14 V7 M7,7 L8,21 H16 L17,7"), ('r', "M10.5,11 V17 M13.5,11 V17")],
        ["finish"] = [('g', "M4,12.5 L9.5,18 L20,6")],

        // ------------------------------------------------------------ constraints
        ["coincident"] = [('s', "M3,20 L12,12 L21,17"), ('a', "M9,12 A3,3 0 1,0 15,12 A3,3 0 1,0 9,12 Z")],
        ["horizontal"] = [('a', "M3,12 H21"), ('s', "M3,7 V17 M21,7 V17")],
        ["vertical"] = [('a', "M12,3 V21"), ('s', "M7,3 H17 M7,21 H17")],
        ["parallel"] = [('a', "M4,18 L14,4 M10,20 L20,6")],
        ["perpendicular"] = [('s', "M4,20 H20"), ('a', "M12,20 V4"), ('s', "M12,16 H16 V20")],
        ["tangent"] = [('s', "M6,14 A6,6 0 1,0 18,14 A6,6 0 1,0 6,14 Z"), ('a', "M2,8 H22")],
        ["equal"] = [('a', "M5,9 H19 M5,15 H19")],
        ["concentric"] = [('s', "M3,12 A9,9 0 1,0 21,12 A9,9 0 1,0 3,12 Z"), ('a', "M7.5,12 A4.5,4.5 0 1,0 16.5,12 A4.5,4.5 0 1,0 7.5,12 Z")],
        ["midpoint"] = [('s', "M3,17 L21,7"), ('a', "M12,8 L15,14 H9 Z")],
        ["symmetric"] = [('d', "M12,2 V22"), ('a', "M5,10 L8,12 L5,14 M19,10 L16,12 L19,14"), ('p', "M3,10.5 H6 V13.5 H3 Z M18,10.5 H21 V13.5 H18 Z")],
        ["fix"] = [('s', "M6,11 H18 V21 H6 Z"), ('a', "M8.5,11 V8 A3.5,3.5 0 0,1 15.5,8 V11"), ('a', "M12,14.5 V17.5")],
    };

    private static IBrush Outline => AppTheme.Brush(ThemeKeys.Text);
    private static IBrush Accent => AppTheme.Brush(ThemeKeys.Accent);
    private static IBrush AccentFill => AppTheme.Brush(ThemeKeys.Accent, 0.6);
    private static IBrush BodyFill => AppTheme.Brush(ThemeKeys.TextFaint);
    private static IBrush Red => AppTheme.Brush(ThemeKeys.Danger);
    private static IBrush Green => AppTheme.Brush(ThemeKeys.Success);
    private static IBrush Orange => AppTheme.Brush(AppTheme.Construction);
    private static readonly Dictionary<string, (char Role, Geometry Geometry)[]> Parsed = new(StringComparer.Ordinal);

    public static bool Has(string name) => Definitions.ContainsKey(name);

    /// <summary>An icon control (<paramref name="size"/> px square).</summary>
    public static Control Make(string name, double size = 24) => new IconView(name) { Width = size, Height = size };

    internal static (char Role, Geometry Geometry)[] Layers(string name)
    {
        if (!Parsed.TryGetValue(name, out var layers))
        {
            layers = Definitions.TryGetValue(name, out var definition)
                ? [.. definition.Select(d => (d.Role, (Geometry)StreamGeometry.Parse(d.Path)))]
                : [];
            Parsed[name] = layers;
        }
        return layers;
    }

    private sealed class IconView : Control
    {
        private readonly string _name;

        public IconView(string name)
        {
            _name = name;
            AppTheme.Follow(this);
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == IsEffectivelyEnabledProperty)
            {
                InvalidateVisual();
            }
        }

        public override void Render(DrawingContext context)
        {
            var scale = Math.Min(Bounds.Width, Bounds.Height) / 24;
            var stroke = 1.6;
            var dim = IsEffectivelyEnabled ? 1.0 : 0.35;
            using var opacity = context.PushOpacity(dim);
            using var transform = context.PushTransform(Matrix.CreateScale(scale, scale));
            foreach (var (role, geometry) in Layers(_name))
            {
                var (fill, pen) = role switch
                {
                    's' => ((IBrush?)null, new Pen(Outline, stroke, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round)),
                    'a' => (null, new Pen(Accent, stroke + 0.3, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round)),
                    'd' => (null, new Pen(Outline, stroke * 0.8, new DashStyle([2, 2], 0), lineCap: PenLineCap.Flat)),
                    'e' => (null, new Pen(Accent, stroke, new DashStyle([2, 1.6], 0), lineCap: PenLineCap.Flat)),
                    'f' => (BodyFill, new Pen(Outline, stroke * 0.9, lineJoin: PenLineJoin.Round)),
                    'F' => (AccentFill, new Pen(Accent, stroke * 0.9, lineJoin: PenLineJoin.Round)),
                    'p' => (Accent, (Pen?)null),
                    'r' => (null, new Pen(Red, stroke + 0.3, lineCap: PenLineCap.Round)),
                    'g' => (null, new Pen(Green, stroke + 1.2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round)),
                    'o' => (null, new Pen(Orange, stroke + 0.2, new DashStyle([2.5, 1.8], 0))),
                    _ => (null, new Pen(Outline, stroke)),
                };
                context.DrawGeometry(fill, pen, geometry);
            }
        }
    }
}
