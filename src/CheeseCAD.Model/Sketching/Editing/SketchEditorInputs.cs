using System.Globalization;
using CheeseCAD.Kernel;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.Features;

namespace CheeseCAD.Model.Sketching.Editing;

/// <summary>
/// One size of the shape being drawn (a line's length or angle, a rectangle's width or
/// height, a circle's diameter, an arc's radius), shown as a value box next to the preview.
/// </summary>
/// <param name="Name">"Length", "Angle", "Width", "Height", "Diameter" or "Radius".</param>
/// <param name="IsAngle">An angle in degrees (else a length in mm).</param>
/// <param name="Value">The current value: the typed one when locked, else as the cursor makes it.</param>
/// <param name="Locked">The typed expression, when the user typed one: the size stays there and becomes a dimension.</param>
/// <param name="Anchor">Where the box goes, in sketch coordinates.</param>
public sealed record DrawInput(string Name, bool IsAngle, double Value, string? Locked, Vec2 Anchor)
{
    /// <summary>The value as shown in the box, e.g. "12.5 mm" or "30 deg".</summary>
    public string Text => Locked ?? $"{Math.Round(Value, 2).ToString("0.##", CultureInfo.InvariantCulture)} {(IsAngle ? "deg" : "mm")}";
}

public sealed partial class SketchEditor
{
    private readonly Dictionary<string, (string Text, double Value)> _locked = new(StringComparer.Ordinal);

    /// <summary>Which of <see cref="DrawInputs"/> typing goes to (Tab moves on).</summary>
    public int ActiveInput { get; private set; }

    /// <summary>The sizes of the shape being drawn that can be typed; empty when nothing is being drawn.</summary>
    public IReadOnlyList<DrawInput> DrawInputs
    {
        get
        {
            if (_clicks.Count == 0 || Snap is not { } snap)
            {
                return [];
            }
            var a = _clicks[^1];
            var p = snap.Position;
            var off = 22 * _pixel;
            switch (_tool)
            {
                case SketchTool.Line:
                {
                    var d = p - a;
                    var length = d.Length;
                    var angle = Math.Atan2(d.Y, d.X) * 180 / Math.PI;
                    var unit = length > 1e-12 ? d / length : new Vec2(1, 0);
                    var normal = new Vec2(-unit.Y, unit.X);
                    // The angle box sits between the X direction and the line, near its start.
                    var half = angle / 2 * Math.PI / 180;
                    return
                    [
                        Input("Length", false, length, (a + p) / 2 + normal * off),
                        Input("Angle", true, angle, a + new Vec2(Math.Cos(half), Math.Sin(half)) * Math.Max(3 * off, Math.Min(length / 2, 6 * off))),
                    ];
                }
                case SketchTool.Rectangle or SketchTool.CenterRectangle:
                {
                    var (c0, c1) = _tool == SketchTool.CenterRectangle ? (a - (p - a), p) : (a, p);
                    var (sx, sy) = (Math.Sign(c1.X - c0.X), Math.Sign(c1.Y - c0.Y));
                    var mid = (c0 + c1) / 2;
                    return
                    [
                        // Width under/over the side next to the first corner, height beside the far side.
                        Input("Width", false, Math.Abs(c1.X - c0.X), new Vec2(mid.X, c0.Y - (sy == 0 ? 1 : sy) * off)),
                        Input("Height", false, Math.Abs(c1.Y - c0.Y), new Vec2(c1.X + (sx == 0 ? 1 : sx) * 2.5 * off, mid.Y)),
                    ];
                }
                case SketchTool.Circle:
                {
                    var r = (p - a).Length;
                    var u = r > 1e-12 ? (p - a) / r : new Vec2(1, 0);
                    return [Input("Diameter", false, 2 * r, a + u * (r / 2) + new Vec2(-u.Y, u.X) * off)];
                }
                case SketchTool.Arc when _clicks.Count == 1:
                {
                    var r = (p - a).Length;
                    var u = r > 1e-12 ? (p - a) / r : new Vec2(1, 0);
                    return [Input("Radius", false, r, a + u * (r / 2) + new Vec2(-u.Y, u.X) * off)];
                }
                default:
                    return [];
            }
        }
    }

    private DrawInput Input(string name, bool angle, double value, Vec2 anchor) =>
        _locked.TryGetValue(name, out var locked)
            ? new DrawInput(name, angle, locked.Value, locked.Text, anchor)
            : new DrawInput(name, angle, value, null, anchor);

    /// <summary>
    /// Fixes a size of the shape being drawn to a typed value or expression (plain numbers are
    /// mm, or degrees for angles); empty text frees it again. The shape follows the cursor
    /// only in what's still free, and the fixed sizes become dimensions.
    /// </summary>
    public bool LockInput(int index, string text)
    {
        var inputs = DrawInputs;
        if (index < 0 || index >= inputs.Count)
        {
            return false;
        }
        var input = inputs[index];
        text = text.Trim();
        if (text.Length == 0)
        {
            _locked.Remove(input.Name);
            UpdateDrawing();
            return true;
        }
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        {
            text = $"{text} {(input.IsAngle ? "deg" : "mm")}";
        }
        double value;
        try
        {
            value = _parameters().Evaluate(new Expr(text), input.IsAngle ? ValueKind.Angle : ValueKind.Length);
        }
        catch (Exception e) when (e is ExpressionException or ModelException)
        {
            Message = $"{input.Name}: {e.Message}";
            Changed?.Invoke();
            return false;
        }
        if (input.IsAngle)
        {
            value = value * 180 / Math.PI;
        }
        else if (value <= 1e-9)
        {
            Message = $"{input.Name} must be more than zero.";
            Changed?.Invoke();
            return false;
        }
        _locked[input.Name] = (text, value);
        Message = null;
        UpdateDrawing();
        return true;
    }

    /// <summary>Changes with every click or reset of a drawing tool (the value boxes start over).</summary>
    public int DrawStep { get; private set; }

    /// <summary>Typing goes to this size (e.g. its box was clicked).</summary>
    public void SelectInput(int index)
    {
        if (index >= 0 && index < DrawInputs.Count && index != ActiveInput)
        {
            ActiveInput = index;
            Changed?.Invoke();
        }
    }

    /// <summary>Tab: typing goes to the next size.</summary>
    public void NextInput()
    {
        var count = DrawInputs.Count;
        ActiveInput = count == 0 ? 0 : (ActiveInput + 1) % count;
        Changed?.Invoke();
    }

    /// <summary>Enter while drawing: puts the next point where the typed sizes (and the cursor, for the rest) say.</summary>
    public bool PlaceAtInputs()
    {
        if (_clicks.Count == 0 || Snap is not { } snap)
        {
            return false;
        }
        Click(snap);
        return true;
    }

    private void UpdateDrawing()
    {
        if (_clicks.Count > 0 && _tool is not (SketchTool.Select or SketchTool.Dimension or SketchTool.Constrain or SketchTool.Trim or SketchTool.Extend or SketchTool.Fillet))
        {
            Snap = Constrained(SnapAt(_pointer, _clicks[^1]));
            Preview = BuildPreview(Snap.Position);
        }
        Changed?.Invoke();
    }

    private void ClearInputs()
    {
        DrawStep++;
        _locked.Clear();
        ActiveInput = 0;
    }

    private bool Locked(string name, out (string Text, double Value) locked) => _locked.TryGetValue(name, out locked);

    /// <summary>Moves a snapped cursor position so the shape keeps the typed sizes.</summary>
    private SnapResult Constrained(SnapResult snap)
    {
        if (_locked.Count == 0 || _clicks.Count == 0)
        {
            return snap;
        }
        var a = _clicks[^1];
        var p = snap.Position;
        var q = p;
        var keepDirection = true;
        static Vec2 Unit(Vec2 v) => v.Length > 1e-12 ? v / v.Length : new Vec2(1, 0);
        switch (_tool)
        {
            case SketchTool.Line:
            {
                var direction = Unit(p - a);
                if (Locked("Angle", out var angle))
                {
                    var t = angle.Value * Math.PI / 180;
                    direction = new Vec2(Math.Cos(t), Math.Sin(t));
                    keepDirection = false;
                }
                var length = Locked("Length", out var l) ? l.Value
                    : keepDirection ? (p - a).Length : Math.Max(0, SketchGeometry.Dot(p - a, direction));
                q = a + direction * length;
                break;
            }
            case SketchTool.Rectangle or SketchTool.CenterRectangle:
            {
                var scale = _tool == SketchTool.CenterRectangle ? 0.5 : 1;
                var (sx, sy) = (p.X < a.X ? -1 : 1, p.Y < a.Y ? -1 : 1);
                q = new Vec2(
                    Locked("Width", out var w) ? a.X + sx * w.Value * scale : p.X,
                    Locked("Height", out var h) ? a.Y + sy * h.Value * scale : p.Y);
                break;
            }
            case SketchTool.Circle when Locked("Diameter", out var d):
                q = a + Unit(p - a) * (d.Value / 2);
                break;
            case SketchTool.Arc when _clicks.Count == 1 && Locked("Radius", out var r):
                q = a + Unit(p - a) * r.Value;
                break;
        }
        if ((q - p).Length < 1e-9)
        {
            return snap;
        }
        // Moved off whatever it snapped to; a level/plumb snap still holds if only the length changed.
        return new SnapResult(q, Horizontal: keepDirection && snap.Horizontal, Vertical: keepDirection && snap.Vertical);
    }

    /// <summary>Dimensions for the typed sizes of a new line.</summary>
    private void LineDimensions(SketchFeature f, List<SketchConstraint> constraints, string lineId)
    {
        if (Locked("Length", out var length))
        {
            constraints.Add(new DistanceDimension { Id = f.NewConstraintId(), A = $"{lineId}.start", B = $"{lineId}.end", Value = length.Text });
        }
        if (Locked("Angle", out var angle))
        {
            var degrees = Math.Abs(Math.IEEERemainder(angle.Value, 360));
            if (degrees < 1e-9 || Math.Abs(degrees - 180) < 1e-9)
            {
                constraints.Add(new HorizontalConstraint { Id = f.NewConstraintId(), A = lineId });
            }
            else if (Math.Abs(degrees - 90) < 1e-9)
            {
                constraints.Add(new VerticalConstraint { Id = f.NewConstraintId(), A = lineId });
            }
            else
            {
                // The angle dimension holds a size (the side comes from the geometry).
                Expr value = angle.Value >= 0 && angle.Value <= 180 ? angle.Text : $"{Plain(degrees)} deg";
                constraints.Add(new AngleDimension { Id = f.NewConstraintId(), A = "x-axis", B = lineId, Value = value });
            }
        }
    }
}
