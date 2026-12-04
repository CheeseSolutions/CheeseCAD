using CheeseCAD.Sketch.Interop;

namespace CheeseCAD.Sketch;

/// <summary>A scalar unknown (or fixed value) in a <see cref="ConstraintSystem"/>.</summary>
public readonly record struct Param(int Index);

/// <summary>A point made of two <see cref="Param"/>s.</summary>
public readonly record struct SolverPoint(int Id, Param X, Param Y);

public readonly record struct SolverLine(int Id, SolverPoint P1, SolverPoint P2);

public readonly record struct SolverCircle(int Id, SolverPoint Center, Param Radius);

/// <summary>Counter-clockwise arc from <see cref="Start"/> to <see cref="End"/>.</summary>
public readonly record struct SolverArc(int Id, SolverPoint Center, SolverPoint Start, SolverPoint End, Param Radius, Param StartAngle, Param EndAngle);

public enum CurveKind
{
    Line = 0,
    Circle = 1,
    Arc = 2,
}

/// <summary>Any solver curve, for constraints that accept lines, circles and arcs.</summary>
public readonly record struct SolverCurve(CurveKind Kind, int Id)
{
    public static implicit operator SolverCurve(SolverLine line) => new(CurveKind.Line, line.Id);

    public static implicit operator SolverCurve(SolverCircle circle) => new(CurveKind.Circle, circle.Id);

    public static implicit operator SolverCurve(SolverArc arc) => new(CurveKind.Arc, arc.Id);
}

/// <summary>Outcome of <see cref="ConstraintSystem.Solve"/>.</summary>
public enum SolveStatus
{
    /// <summary>All constraints are satisfied.</summary>
    Success = 0,
    /// <summary>The error was minimised but not zeroed (e.g. conflicting constraints).</summary>
    Converged = 1,
    Failed = 2,
    /// <summary>Solved, but the resulting geometry is invalid.</summary>
    SolutionInvalid = 3,
}

/// <param name="Status">Whether the solve succeeded.</param>
/// <param name="DegreesOfFreedom">Remaining degrees of freedom; 0 means fully constrained.</param>
/// <param name="Conflicting">Tags of constraints that conflict with each other.</param>
/// <param name="Redundant">Tags of constraints that are implied by others.</param>
public sealed record SolveResult(SolveStatus Status, int DegreesOfFreedom, IReadOnlyList<int> Conflicting, IReadOnlyList<int> Redundant)
{
    /// <summary>Parameters the constraints leave free (empty when fully constrained).</summary>
    public IReadOnlySet<Param> FreeParams { get; init; } = new HashSet<Param>();

    public bool Succeeded => Status == SolveStatus.Success;
}

/// <summary>
/// Thin managed wrapper over the PlaneGCS solver: low-level parameters, geometry and
/// constraints. The sketch model (M2) builds on top of this. Not thread-safe.
/// </summary>
public sealed class ConstraintSystem : IDisposable
{
    private readonly SystemHandle _handle;

    public ConstraintSystem()
    {
        _handle = GcsNative.SystemNew();
        if (_handle.IsInvalid)
        {
            throw new SolverException(-2, GcsNative.LastError());
        }
    }

    // ---------------------------------------------------------------- parameters and geometry

    public Param AddParam(double value, bool isFixed = false) =>
        new(GcsNative.Check(GcsNative.AddParam(_handle, value, isFixed ? 1 : 0)));

    public double this[Param param]
    {
        get
        {
            GcsNative.Check(GcsNative.GetParam(_handle, param.Index, out var value));
            return value;
        }
        set => GcsNative.Check(GcsNative.SetParam(_handle, param.Index, value));
    }

    public void SetFixed(Param param, bool isFixed) =>
        GcsNative.Check(GcsNative.SetParamFixed(_handle, param.Index, isFixed ? 1 : 0));

    public SolverPoint AddPoint(double x, double y, bool isFixed = false)
    {
        var px = AddParam(x, isFixed);
        var py = AddParam(y, isFixed);
        return new SolverPoint(GcsNative.Check(GcsNative.AddPoint(_handle, px.Index, py.Index)), px, py);
    }

    public (double X, double Y) Position(SolverPoint point) => (this[point.X], this[point.Y]);

    public SolverLine AddLine(SolverPoint p1, SolverPoint p2) =>
        new(GcsNative.Check(GcsNative.AddLine(_handle, p1.Id, p2.Id)), p1, p2);

    public SolverCircle AddCircle(SolverPoint center, double radius)
    {
        var r = AddParam(radius);
        return new SolverCircle(GcsNative.Check(GcsNative.AddCircle(_handle, center.Id, r.Index)), center, r);
    }

    /// <summary>
    /// Adds an arc whose start and end points are kept on the circle at the given
    /// angles. Initial angles and radius are taken from the current point positions.
    /// </summary>
    public SolverArc AddArc(SolverPoint center, SolverPoint start, SolverPoint end)
    {
        var (cx, cy) = Position(center);
        var (sx, sy) = Position(start);
        var (ex, ey) = Position(end);
        var a0 = Math.Atan2(sy - cy, sx - cx);
        var a1 = Math.Atan2(ey - cy, ex - cx);
        if (a1 <= a0)
        {
            a1 += 2 * Math.PI;
        }
        var r = AddParam(Math.Sqrt((sx - cx) * (sx - cx) + (sy - cy) * (sy - cy)));
        var pa0 = AddParam(a0);
        var pa1 = AddParam(a1);
        var id = GcsNative.Check(GcsNative.AddArc(_handle, center.Id, start.Id, end.Id, r.Index, pa0.Index, pa1.Index));
        return new SolverArc(id, center, start, end, r, pa0, pa1);
    }

    // ---------------------------------------------------------------- constraints
    // `tag` identifies the constraint in conflict/redundancy reports and for removal; must be > 0.

    public void Coincident(SolverPoint a, SolverPoint b, int tag) => GcsNative.Check(GcsNative.Coincident(_handle, a.Id, b.Id, tag));

    /// <summary>
    /// Pulls <paramref name="point"/> towards <paramref name="target"/> (normally fixed) as far as
    /// the other constraints allow, moving on from the current geometry: a drag. Never
    /// conflicting or redundant.
    /// </summary>
    public void Pull(SolverPoint point, SolverPoint target) => GcsNative.Check(GcsNative.Pull(_handle, point.Id, target.Id));

    public void Horizontal(SolverLine line, int tag) => GcsNative.Check(GcsNative.Horizontal(_handle, line.Id, tag));

    public void Vertical(SolverLine line, int tag) => GcsNative.Check(GcsNative.Vertical(_handle, line.Id, tag));

    public void Parallel(SolverLine a, SolverLine b, int tag) => GcsNative.Check(GcsNative.Parallel(_handle, a.Id, b.Id, tag));

    public void Perpendicular(SolverLine a, SolverLine b, int tag) => GcsNative.Check(GcsNative.Perpendicular(_handle, a.Id, b.Id, tag));

    /// <summary>Two points on a horizontal line.</summary>
    public void Horizontal(SolverPoint a, SolverPoint b, int tag) => GcsNative.Check(GcsNative.HorizontalPoints(_handle, a.Id, b.Id, tag));

    /// <summary>Two points on a vertical line.</summary>
    public void Vertical(SolverPoint a, SolverPoint b, int tag) => GcsNative.Check(GcsNative.VerticalPoints(_handle, a.Id, b.Id, tag));

    /// <summary>Equal length (two lines) or equal radius (circles/arcs).</summary>
    public void Equal(SolverCurve a, SolverCurve b, int tag) => GcsNative.Check(GcsNative.Equal(_handle, (int)a.Kind, a.Id, (int)b.Kind, b.Id, tag));

    public void EqualLength(SolverLine a, SolverLine b, int tag) => Equal(a, b, tag);

    /// <summary>Tangency; which side touches is taken from the current geometry.</summary>
    public void Tangent(SolverCurve a, SolverCurve b, int tag) => GcsNative.Check(GcsNative.Tangent(_handle, (int)a.Kind, a.Id, (int)b.Kind, b.Id, tag));

    /// <summary>
    /// Tangency where <paramref name="a"/> and <paramref name="b"/> meet at the shared end
    /// point <paramref name="at"/>. Prefer this over <see cref="Tangent"/> for connected curves.
    /// </summary>
    public void Tangent(SolverCurve a, SolverCurve b, SolverPoint at, int tag) =>
        GcsNative.Check(GcsNative.TangentAtPoint(_handle, (int)a.Kind, a.Id, (int)b.Kind, b.Id, at.Id, tag));

    public void PointOnCurve(SolverPoint p, SolverCurve curve, int tag) =>
        GcsNative.Check(GcsNative.PointOnCurve(_handle, p.Id, (int)curve.Kind, curve.Id, tag));

    public void PointOnLine(SolverPoint p, SolverLine line, int tag) => PointOnCurve(p, line, tag);

    public void PointOnCircle(SolverPoint p, SolverCircle circle, int tag) => PointOnCurve(p, circle, tag);

    public void Midpoint(SolverPoint p, SolverLine line, int tag) => GcsNative.Check(GcsNative.Midpoint(_handle, p.Id, line.Id, tag));

    /// <summary><paramref name="a"/> and <paramref name="b"/> mirror each other about <paramref name="axis"/>.</summary>
    public void Symmetric(SolverPoint a, SolverPoint b, SolverLine axis, int tag) =>
        GcsNative.Check(GcsNative.SymmetricLine(_handle, a.Id, b.Id, axis.Id, tag));

    /// <summary><paramref name="a"/> and <paramref name="b"/> mirror each other about <paramref name="center"/>.</summary>
    public void Symmetric(SolverPoint a, SolverPoint b, SolverPoint center, int tag) =>
        GcsNative.Check(GcsNative.SymmetricPoint(_handle, a.Id, b.Id, center.Id, tag));

    /// <summary>Point-to-point distance driven by a (usually fixed) parameter.</summary>
    public void Distance(SolverPoint a, SolverPoint b, Param value, int tag) =>
        GcsNative.Check(GcsNative.Distance(_handle, a.Id, b.Id, value.Index, tag));

    /// <summary>Distance from a point to the infinite line through <paramref name="line"/>.</summary>
    public void Distance(SolverPoint p, SolverLine line, Param value, int tag) =>
        GcsNative.Check(GcsNative.PointLineDistance(_handle, p.Id, line.Id, value.Index, tag));

    /// <summary>second − first = value.</summary>
    public void Difference(Param first, Param second, Param value, int tag) =>
        GcsNative.Check(GcsNative.Difference(_handle, first.Index, second.Index, value.Index, tag));

    public void Radius(SolverCurve curve, Param value, int tag) =>
        GcsNative.Check(GcsNative.Radius(_handle, (int)curve.Kind, curve.Id, value.Index, tag));

    public void Diameter(SolverCurve curve, Param value, int tag) =>
        GcsNative.Check(GcsNative.Diameter(_handle, (int)curve.Kind, curve.Id, value.Index, tag));

    /// <summary>Angle from line <paramref name="a"/> to line <paramref name="b"/>, in radians.</summary>
    public void Angle(SolverLine a, SolverLine b, Param value, int tag) => GcsNative.Check(GcsNative.Angle(_handle, a.Id, b.Id, value.Index, tag));

    public void RemoveConstraints(int tag) => GcsNative.Check(GcsNative.RemoveConstraints(_handle, tag));

    // ---------------------------------------------------------------- solving

    public SolveResult Solve()
    {
        GcsNative.Check(GcsNative.Solve(_handle, out var status, out var dofs));
        return new SolveResult((SolveStatus)status, dofs, ReadTags(conflicting: true), ReadTags(conflicting: false))
        {
            FreeParams = ReadFreeParams(),
        };
    }

    private unsafe HashSet<Param> ReadFreeParams()
    {
        GcsNative.Check(GcsNative.FreeParams(_handle, null, 0, out var count));
        var indices = new int[count];
        fixed (int* p = indices)
        {
            GcsNative.Check(GcsNative.FreeParams(_handle, p, count, out _));
        }
        return [.. indices.Select(i => new Param(i))];
    }

    private unsafe int[] ReadTags(bool conflicting)
    {
        GcsNative.Check(conflicting
            ? GcsNative.Conflicting(_handle, null, 0, out var count)
            : GcsNative.Redundant(_handle, null, 0, out count));
        var tags = new int[count];
        fixed (int* t = tags)
        {
            GcsNative.Check(conflicting
                ? GcsNative.Conflicting(_handle, t, count, out _)
                : GcsNative.Redundant(_handle, t, count, out _));
        }
        return tags;
    }

    public void Dispose() => _handle.Dispose();
}
