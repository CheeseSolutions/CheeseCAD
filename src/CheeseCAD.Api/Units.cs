using CheeseCAD.Model.Expressions;

namespace CheeseCAD.Api;

/// <summary>
/// Unit helpers for writing values with explicit units: <c>3.Mm()</c>, <c>45.Deg()</c>.
/// Plain numbers already mean millimetres (lengths) or degrees (angles).
/// </summary>
public static class Units
{
    public static Expr Mm(this double value) => new($"{Format(value)} mm");
    public static Expr Mm(this int value) => Mm((double)value);
    public static Expr Cm(this double value) => new($"{Format(value)} cm");
    public static Expr Cm(this int value) => Cm((double)value);
    public static Expr In(this double value) => new($"{Format(value)} in");
    public static Expr In(this int value) => In((double)value);
    public static Expr Deg(this double value) => new($"{Format(value)} deg");
    public static Expr Deg(this int value) => Deg((double)value);

    private static string Format(double value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
}
