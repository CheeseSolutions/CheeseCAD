using CheeseCAD.Sketch.Interop;

namespace CheeseCAD.Sketch;

/// <summary>A scalar unknown (or fixed value) in a <see cref="ConstraintSystem"/>.</summary>
public readonly record struct Param(int Index);

/// <summary>A point made of two <see cref="Param"/>s.</summary>
public readonly record struct SolverPoint(int Id, Param X, Param Y);

public readonly record struct SolverLine(int Id, SolverPoint P1, SolverPoint P2);

public readonly record struct SolverCircle(int Id, SolverPoint Center, Param Radius);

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

    // ---------------------------------------------------------------- constraints
    // `tag` identifies the constraint in conflict/redundancy reports and for removal; must be > 0.

    public void Coincident(SolverPoint a, SolverPoint b, int tag) => GcsNative.Check(GcsNative.Coincident(_handle, a.Id, b.Id, tag));

    public void Horizontal(SolverLine line, int tag) => GcsNative.Check(GcsNative.Horizontal(_handle, line.Id, tag));

    public void Vertical(SolverLine line, int tag) => GcsNative.Check(GcsNative.Vertical(_handle, line.Id, tag));

    public void Parallel(SolverLine a, SolverLine b, int tag) => GcsNative.Check(GcsNative.Parallel(_handle, a.Id, b.Id, tag));

    public void Perpendicular(SolverLine a, SolverLine b, int tag) => GcsNative.Check(GcsNative.Perpendicular(_handle, a.Id, b.Id, tag));

    public void EqualLength(SolverLine a, SolverLine b, int tag) => GcsNative.Check(GcsNative.EqualLength(_handle, a.Id, b.Id, tag));

    public void PointOnLine(SolverPoint p, SolverLine line, int tag) => GcsNative.Check(GcsNative.PointOnLine(_handle, p.Id, line.Id, tag));

    public void PointOnCircle(SolverPoint p, SolverCircle circle, int tag) => GcsNative.Check(GcsNative.PointOnCircle(_handle, p.Id, circle.Id, tag));

    /// <summary>Point-to-point distance driven by a (usually fixed) parameter.</summary>
    public void Distance(SolverPoint a, SolverPoint b, Param value, int tag) =>
        GcsNative.Check(GcsNative.Distance(_handle, a.Id, b.Id, value.Index, tag));

    public void Radius(SolverCircle circle, Param value, int tag) => GcsNative.Check(GcsNative.Radius(_handle, circle.Id, value.Index, tag));

    /// <summary>Angle from line <paramref name="a"/> to line <paramref name="b"/>, in radians.</summary>
    public void Angle(SolverLine a, SolverLine b, Param value, int tag) => GcsNative.Check(GcsNative.Angle(_handle, a.Id, b.Id, value.Index, tag));

    public void RemoveConstraints(int tag) => GcsNative.Check(GcsNative.RemoveConstraints(_handle, tag));

    // ---------------------------------------------------------------- solving

    public SolveResult Solve()
    {
        GcsNative.Check(GcsNative.Solve(_handle, out var status, out var dofs));
        return new SolveResult((SolveStatus)status, dofs, ReadTags(conflicting: true), ReadTags(conflicting: false));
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
