namespace CheeseCAD.Kernel;

/// <summary>A geometry kernel operation failed.</summary>
public sealed class KernelException(int code, string message)
    : Exception(string.IsNullOrEmpty(message) ? $"Kernel error {code}" : message)
{
    /// <summary>The native error code (see cheese_occt.h).</summary>
    public int Code { get; } = code;
}
