using CheeseCAD.Model.Expressions;

namespace CheeseCAD.Model.Tests;

public sealed class ExpressionTests
{
    private static Quantity Eval(string text, params (string Name, string Expr)[] parameters) =>
        ParameterEvaluator.Evaluate([.. parameters.Select(p => new Parameter { Name = p.Name, Expression = p.Expr })])
            .Evaluate(text);

    [Theory]
    [InlineData("10", 10)]
    [InlineData("10 mm", 10)]
    [InlineData("1.5cm", 15)]
    [InlineData("2 in", 50.8)]
    [InlineData("1e3 um", 1)]
    [InlineData("2 * 3 mm + 1 mm", 7)]
    [InlineData("(1 + 2) * 3", 9)]
    [InlineData("-2^2", -4)]
    [InlineData("2^-1", 0.5)]
    [InlineData("sqrt(16 mm^2)", 16)]
    [InlineData("sqrt(16 * 1 mm^2)", 4)]
    [InlineData("max(1 mm, 3 mm, 2)", 3)]
    [InlineData("10 mm + 5", 15)]
    public void Evaluates_lengths_in_millimetres(string text, double expected)
    {
        Assert.Equal(expected, Eval(text).As(ValueKind.Length), 1e-9);
    }

    [Theory]
    [InlineData("90", 90)]
    [InlineData("90 deg", 90)]
    [InlineData("45°", 45)]
    [InlineData("pi * 1 rad", 180)]
    [InlineData("atan(1)", 45)]
    [InlineData("30 deg + 15", 45)]
    public void Evaluates_angles_with_degrees_as_default(string text, double expectedDegrees)
    {
        Assert.Equal(expectedDegrees * Math.PI / 180, Eval(text).As(ValueKind.Angle), 1e-9);
    }

    [Fact]
    public void Parameters_reference_each_other()
    {
        var v = Eval("width", ("pcb_w", "50 mm"), ("wall", "2 mm"), ("width", "pcb_w + 2 * wall"));
        Assert.Equal(54, v.As(ValueKind.Length), 1e-9);
    }

    [Fact]
    public void Trig_takes_angles()
    {
        Assert.Equal(0.5, Eval("sin(30 deg)").As(ValueKind.Scalar), 1e-12);
        Assert.Equal(0.5, Eval("sin(30)").As(ValueKind.Scalar), 1e-12);
    }

    [Theory]
    [InlineData("1 mm + 1 deg", "Can't add")]
    [InlineData("1 +", "Unexpected end")]
    [InlineData("2 parsecs", "Unknown unit")]
    [InlineData("foo", "Unknown parameter 'foo'")]
    [InlineData("mm", "needs a number")]
    [InlineData("1 / 0", "Division by zero")]
    public void Reports_errors(string text, string message)
    {
        var e = Assert.ThrowsAny<ExpressionException>(() => Eval(text));
        Assert.Contains(message, e.Message);
    }

    [Fact]
    public void Wrong_kind_is_rejected()
    {
        var e = Assert.Throws<ExpressionException>(() => Eval("10 deg").As(ValueKind.Length));
        Assert.Contains("Expected length", e.Message);
    }

    [Fact]
    public void Cycles_are_reported()
    {
        var e = Assert.Throws<ExpressionException>(() => Eval("a", ("a", "b + 1"), ("b", "a * 2")));
        Assert.Contains("cycle", e.Message);
    }

    [Fact]
    public void Dependencies_are_collected()
    {
        Assert.Equal(["a", "b"], Expression.Parse("a * 2 + max(b, 3 mm)").Dependencies.Order());
    }

    [Fact]
    public void Overrides_replace_parameter_values()
    {
        var values = ParameterEvaluator.Evaluate(
            [new Parameter { Name = "wall", Expression = "2 mm" }, new Parameter { Name = "w", Expression = "wall * 10" }],
            new Dictionary<string, Expr> { ["wall"] = "3 mm" });
        Assert.Equal(30, values["w"].As(ValueKind.Length), 1e-9);
    }
}
