using System.Globalization;

namespace CheeseCAD.Model.Expressions;

/// <summary>Physical dimension as exponents of length and angle.</summary>
public readonly record struct Dimension(int Length, int Angle)
{
    public static Dimension None => new(0, 0);
    public static Dimension LengthDim => new(1, 0);
    public static Dimension AngleDim => new(0, 1);

    public bool IsNone => Length == 0 && Angle == 0;

    public static Dimension operator +(Dimension a, Dimension b) => new(a.Length + b.Length, a.Angle + b.Angle);
    public static Dimension operator -(Dimension a, Dimension b) => new(a.Length - b.Length, a.Angle - b.Angle);

    public override string ToString() => this switch
    {
        { Length: 0, Angle: 0 } => "unitless",
        { Length: 1, Angle: 0 } => "length",
        { Length: 2, Angle: 0 } => "area",
        { Length: 3, Angle: 0 } => "volume",
        { Length: 0, Angle: 1 } => "angle",
        _ => $"mm^{Length}·rad^{Angle}",
    };
}

/// <summary>What a value is used as; decides how unitless numbers are read.</summary>
public enum ValueKind
{
    /// <summary>Millimetres; a bare number means mm.</summary>
    Length,
    /// <summary>Radians internally; a bare number means degrees.</summary>
    Angle,
    /// <summary>A plain number (counts, ratios).</summary>
    Scalar,
}

/// <summary>A value in base units (mm, rad) with its dimension.</summary>
public readonly record struct Quantity(double Value, Dimension Dimension)
{
    public static Quantity Scalar(double value) => new(value, Dimension.None);
    public static Quantity Millimetres(double value) => new(value, Dimension.LengthDim);
    public static Quantity Radians(double value) => new(value, Dimension.AngleDim);
    public static Quantity Degrees(double value) => Radians(value * Math.PI / 180);

    /// <summary>
    /// The value in base units for use as <paramref name="kind"/>. Unitless values take
    /// the kind's default unit (mm, degrees).
    /// </summary>
    public double As(ValueKind kind) => (kind, Dimension.IsNone) switch
    {
        (ValueKind.Scalar, true) => Value,
        (ValueKind.Length, true) => Value,
        (ValueKind.Angle, true) => Value * Math.PI / 180,
        (ValueKind.Length, false) when Dimension == Dimension.LengthDim => Value,
        (ValueKind.Angle, false) when Dimension == Dimension.AngleDim => Value,
        _ => throw new ExpressionException($"Expected {kind.ToString().ToLowerInvariant()}, got {Dimension}."),
    };

    public override string ToString() => Dimension switch
    {
        { IsNone: true } => Value.ToString("G10", CultureInfo.InvariantCulture),
        { Length: 1, Angle: 0 } => Value.ToString("G10", CultureInfo.InvariantCulture) + " mm",
        { Length: 0, Angle: 1 } => (Value * 180 / Math.PI).ToString("G10", CultureInfo.InvariantCulture) + " deg",
        _ => Value.ToString("G10", CultureInfo.InvariantCulture) + " " + Dimension,
    };
}

public sealed class ExpressionException(string message) : Exception(message);
