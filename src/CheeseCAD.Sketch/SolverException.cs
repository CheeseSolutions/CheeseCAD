namespace CheeseCAD.Sketch;

/// <summary>The constraint solver rejected a call.</summary>
public sealed class SolverException(int code, string message)
    : Exception(string.IsNullOrEmpty(message) ? $"Solver error {code}" : message)
{
    public int Code { get; } = code;
}
