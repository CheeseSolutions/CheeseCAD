using System.Runtime.InteropServices;

namespace CheeseCAD.Sketch.Interop;

/// <summary>P/Invoke declarations for native/cheese_gcs/cheese_gcs.h.</summary>
internal static partial class GcsNative
{
    private const string Library = "cheese_gcs";

    public const int Ok = 0;

    [LibraryImport(Library, EntryPoint = "cc_gcs_last_error")]
    private static partial IntPtr LastErrorPtr();

    public static string LastError() => Marshal.PtrToStringUTF8(LastErrorPtr()) ?? string.Empty;

    [LibraryImport(Library, EntryPoint = "cc_gcs_system_new")]
    public static partial SystemHandle SystemNew();

    [LibraryImport(Library, EntryPoint = "cc_gcs_system_free")]
    public static partial void SystemFree(IntPtr system);

    [LibraryImport(Library, EntryPoint = "cc_gcs_add_param")]
    public static partial int AddParam(SystemHandle system, double value, int @fixed);

    [LibraryImport(Library, EntryPoint = "cc_gcs_get_param")]
    public static partial int GetParam(SystemHandle system, int param, out double value);

    [LibraryImport(Library, EntryPoint = "cc_gcs_set_param")]
    public static partial int SetParam(SystemHandle system, int param, double value);

    [LibraryImport(Library, EntryPoint = "cc_gcs_set_param_fixed")]
    public static partial int SetParamFixed(SystemHandle system, int param, int @fixed);

    [LibraryImport(Library, EntryPoint = "cc_gcs_add_point")]
    public static partial int AddPoint(SystemHandle system, int xParam, int yParam);

    [LibraryImport(Library, EntryPoint = "cc_gcs_add_line")]
    public static partial int AddLine(SystemHandle system, int p1, int p2);

    [LibraryImport(Library, EntryPoint = "cc_gcs_add_circle")]
    public static partial int AddCircle(SystemHandle system, int center, int radiusParam);

    [LibraryImport(Library, EntryPoint = "cc_gcs_coincident")]
    public static partial int Coincident(SystemHandle system, int p1, int p2, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_pull")]
    public static partial int Pull(SystemHandle system, int point, int target);

    [LibraryImport(Library, EntryPoint = "cc_gcs_horizontal")]
    public static partial int Horizontal(SystemHandle system, int line, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_vertical")]
    public static partial int Vertical(SystemHandle system, int line, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_parallel")]
    public static partial int Parallel(SystemHandle system, int l1, int l2, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_perpendicular")]
    public static partial int Perpendicular(SystemHandle system, int l1, int l2, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_add_arc")]
    public static partial int AddArc(SystemHandle system, int center, int start, int end, int radiusParam, int startAngleParam, int endAngleParam);

    [LibraryImport(Library, EntryPoint = "cc_gcs_horizontal_points")]
    public static partial int HorizontalPoints(SystemHandle system, int p1, int p2, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_vertical_points")]
    public static partial int VerticalPoints(SystemHandle system, int p1, int p2, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_equal")]
    public static partial int Equal(SystemHandle system, int kind1, int id1, int kind2, int id2, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_tangent")]
    public static partial int Tangent(SystemHandle system, int kind1, int id1, int kind2, int id2, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_tangent_at_point")]
    public static partial int TangentAtPoint(SystemHandle system, int kind1, int id1, int kind2, int id2, int p, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_point_on_curve")]
    public static partial int PointOnCurve(SystemHandle system, int p, int kind, int id, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_midpoint")]
    public static partial int Midpoint(SystemHandle system, int p, int line, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_symmetric_line")]
    public static partial int SymmetricLine(SystemHandle system, int p1, int p2, int line, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_symmetric_point")]
    public static partial int SymmetricPoint(SystemHandle system, int p1, int p2, int center, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_distance")]
    public static partial int Distance(SystemHandle system, int p1, int p2, int valueParam, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_point_line_distance")]
    public static partial int PointLineDistance(SystemHandle system, int p, int line, int valueParam, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_difference")]
    public static partial int Difference(SystemHandle system, int param1, int param2, int valueParam, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_radius")]
    public static partial int Radius(SystemHandle system, int kind, int id, int valueParam, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_diameter")]
    public static partial int Diameter(SystemHandle system, int kind, int id, int valueParam, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_angle")]
    public static partial int Angle(SystemHandle system, int l1, int l2, int valueParam, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_remove_constraints")]
    public static partial int RemoveConstraints(SystemHandle system, int tag);

    [LibraryImport(Library, EntryPoint = "cc_gcs_solve")]
    public static partial int Solve(SystemHandle system, out int status, out int dofs);

    [LibraryImport(Library, EntryPoint = "cc_gcs_free_params")]
    public static unsafe partial int FreeParams(SystemHandle system, int* @params, int capacity, out int count);

    [LibraryImport(Library, EntryPoint = "cc_gcs_conflicting")]
    public static unsafe partial int Conflicting(SystemHandle system, int* tags, int capacity, out int count);

    [LibraryImport(Library, EntryPoint = "cc_gcs_redundant")]
    public static unsafe partial int Redundant(SystemHandle system, int* tags, int capacity, out int count);

    /// <summary>Returns <paramref name="result"/> if it's a valid id/index, throws otherwise.</summary>
    public static int Check(int result)
    {
        if (result < Ok)
        {
            throw new SolverException(result, LastError());
        }
        return result;
    }
}

internal sealed class SystemHandle() : SafeHandle(IntPtr.Zero, ownsHandle: true)
{
    public override bool IsInvalid => handle == IntPtr.Zero;

    protected override bool ReleaseHandle()
    {
        GcsNative.SystemFree(handle);
        return true;
    }
}
