using System.Numerics;
using CheeseCAD.Kernel;
using CheeseCAD.Model;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.References;
using CheeseCAD.Model.Regeneration;
using CheeseCAD.Model.Sketching;
using CheeseCAD.Rendering;
using CheeseSolutions.Avalonia;

namespace CheeseCAD.App;

/// <summary>A clickable helper in the viewport: an origin or construction plane, an origin axis or a sketch line.</summary>
public sealed record Gizmo(SceneBody Body, string Name, PlaneRef? Plane = null, AxisRef? Axis = null);

/// <summary>
/// Builds the clickable reference geometry tools show while they need a plane or an
/// axis: Fusion-style origin planes (squares at the origin, sized to the model),
/// construction planes, origin axes and sketch lines.
/// </summary>
public static class Gizmos
{
    private static Vector3 Red => AppTheme.Rgb(AppTheme.AxisX);
    private static Vector3 Green => AppTheme.Rgb(AppTheme.AxisY);
    private static Vector3 Blue => AppTheme.Rgb(AppTheme.AxisZ);
    private static Vector3 Amber => AppTheme.Rgb(AppTheme.Construction);
    private static Vector3 SketchColor => AppTheme.Rgb(ThemeKeys.Accent);

    /// <summary>Half the side of the origin plane squares: 30% of the model size, at least 10 mm.</summary>
    public static float Size(ModelState? state)
    {
        var size = state?.Bounds?.Size is { } s ? Math.Max(s.X, Math.Max(s.Y, s.Z)) : 0;
        return (float)Math.Max(10, size * 0.3);
    }

    private static Vector3 V(Vec3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    /// <summary>The three origin planes, plus construction planes (named after their features) before <paramref name="beforeIndex"/>.</summary>
    public static List<Gizmo> Planes(Document document, ModelState? state, int beforeIndex = int.MaxValue)
    {
        var h = Size(state);
        // Squares centred on the origin, like Fusion's, so part of each stays visible next to a model sitting on it.
        Gizmo Square(Vector3 u, Vector3 v, Vector3 color, string name, PlaneRef plane) =>
            new(new SceneBody(BodyGeometry.Quad(-(u + v) * h, u * 2 * h, v * 2 * h), color, Opacity: 0.35f, InFront: true), name, Plane: plane);
        var list = new List<Gizmo>
        {
            Square(Vector3.UnitX, Vector3.UnitY, Blue, "XY plane", PlaneRef.XY),
            Square(Vector3.UnitX, Vector3.UnitZ, Green, "XZ plane", PlaneRef.XZ),
            Square(Vector3.UnitY, Vector3.UnitZ, Red, "YZ plane", PlaneRef.YZ),
        };
        if (state is null)
        {
            return list;
        }
        foreach (var feature in document.Root.Features.Take(Math.Min(beforeIndex, document.Root.ActiveCount)).OfType<OffsetPlaneFeature>())
        {
            if (!state.Planes.TryGetValue(feature.Id, out var plane))
            {
                continue;
            }
            var (u, v) = (V(plane.XDirection) * h * 2, V(plane.YDirection) * h * 2);
            var corner = V(plane.Origin) - (u + v) * 0.5f;
            list.Add(new Gizmo(new SceneBody(BodyGeometry.Quad(corner, u, v), Amber, Opacity: 0.35f, InFront: true), feature.Name, Plane: new ConstructionPlaneRef(feature.Id)));
        }
        return list;
    }

    /// <summary>The origin axes, plus the lines of the given sketches (e.g. a revolve profile's construction line).</summary>
    public static List<Gizmo> Axes(Document document, ModelState? state, IEnumerable<string> sketchIds)
    {
        var h = Size(state) * 1.4f;
        var list = new List<Gizmo>
        {
            new(new SceneBody(BodyGeometry.Line(Vector3.Zero, new Vector3(h, 0, 0)), Red), "X axis", Axis: AxisRef.X),
            new(new SceneBody(BodyGeometry.Line(Vector3.Zero, new Vector3(0, h, 0)), Green), "Y axis", Axis: AxisRef.Y),
            new(new SceneBody(BodyGeometry.Line(Vector3.Zero, new Vector3(0, 0, h)), Blue), "Z axis", Axis: AxisRef.Z),
        };
        if (state is null)
        {
            return list;
        }
        foreach (var id in sketchIds.Distinct())
        {
            if (!state.Sketches.TryGetValue(id, out var sketch) || document.Root.Find(id) is not SketchFeature feature)
            {
                continue;
            }
            foreach (var entity in feature.Entities.OfType<SketchLine>())
            {
                if (sketch.Curves.GetValueOrDefault(entity.Id) is LineCurve line)
                {
                    var (a, b) = (V(sketch.Plane.ToWorld(line.Start)), V(sketch.Plane.ToWorld(line.End)));
                    list.Add(new Gizmo(new SceneBody(BodyGeometry.Line(a, b), entity.Construction ? Amber : SketchColor),
                        $"{feature.Name} line {entity.Id}", Axis: new SketchLineAxis(id, entity.Id)));
                }
            }
        }
        return list;
    }

    /// <summary>A short description of a plane reference.</summary>
    public static string Describe(PlaneRef plane, Document document) => plane switch
    {
        OriginPlane o => $"{o.Name} plane",
        ConstructionPlaneRef c => document.Root.Find(c.FeatureId)?.Name ?? c.FeatureId,
        FacePlane => "Face",
        _ => "Plane",
    };

    public static string Describe(AxisRef axis, Document document) => axis switch
    {
        OriginAxis o => $"{o.Name} axis",
        SketchLineAxis s => $"{document.Root.Find(s.SketchId)?.Name ?? s.SketchId} line {s.EntityId}",
        EdgeAxis => "Edge",
        _ => "Axis",
    };
}
