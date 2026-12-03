using CheeseCAD.Model.Expressions;

namespace CheeseCAD.Model;

/// <summary>A named user parameter, e.g. <c>wall = 2 mm</c>.</summary>
public sealed class Parameter
{
    public required string Name { get; set; }
    public required Expr Expression { get; set; }
    public string? Comment { get; set; }
}

/// <summary>Evaluated parameter values.</summary>
public sealed class ParameterValues
{
    private readonly Dictionary<string, Quantity> _values;

    internal ParameterValues(Dictionary<string, Quantity> values) => _values = values;

    public static ParameterValues Empty { get; } = new([]);

    public IReadOnlyDictionary<string, Quantity> All => _values;

    public Quantity this[string name] =>
        _values.TryGetValue(name, out var q) ? q : throw new ExpressionException($"Unknown parameter '{name}'.");

    public Quantity Evaluate(Expr expr) => expr.Parsed.Evaluate(name => this[name]);

    public double Evaluate(Expr expr, ValueKind kind) => Evaluate(expr).As(kind);
}

public static class ParameterEvaluator
{
    /// <summary>
    /// Evaluates every parameter in dependency order. <paramref name="overrides"/>
    /// replace the expressions of existing parameters (e.g. from the command line).
    /// </summary>
    public static ParameterValues Evaluate(IReadOnlyList<Parameter> parameters, IReadOnlyDictionary<string, Expr>? overrides = null)
    {
        var byName = new Dictionary<string, Expr>(StringComparer.Ordinal);
        foreach (var p in parameters)
        {
            if (!IsValidName(p.Name))
            {
                throw new ExpressionException($"'{p.Name}' is not a valid parameter name.");
            }
            if (!byName.TryAdd(p.Name, p.Expression))
            {
                throw new ExpressionException($"Parameter '{p.Name}' is defined twice.");
            }
        }
        foreach (var (name, expr) in overrides ?? new Dictionary<string, Expr>())
        {
            if (!byName.ContainsKey(name))
            {
                throw new ExpressionException($"Can't override unknown parameter '{name}'.");
            }
            byName[name] = expr;
        }

        var values = new Dictionary<string, Quantity>(StringComparer.Ordinal);
        var visiting = new List<string>();
        Quantity Resolve(string name)
        {
            if (values.TryGetValue(name, out var done))
            {
                return done;
            }
            if (!byName.TryGetValue(name, out var expr))
            {
                throw new ExpressionException($"Unknown parameter '{name}'.");
            }
            if (visiting.Contains(name))
            {
                throw new ExpressionException($"Parameters depend on each other in a cycle: {string.Join(" -> ", visiting.SkipWhile(v => v != name))} -> {name}.");
            }
            visiting.Add(name);
            Quantity value;
            try
            {
                value = expr.Parsed.Evaluate(Resolve);
            }
            catch (ExpressionException e) when (!e.Message.StartsWith("Parameter", StringComparison.Ordinal) && !e.Message.StartsWith("Parameters", StringComparison.Ordinal))
            {
                throw new ExpressionException($"Parameter '{name}': {e.Message}");
            }
            visiting.RemoveAt(visiting.Count - 1);
            values[name] = value;
            return value;
        }

        foreach (var name in byName.Keys)
        {
            Resolve(name);
        }
        return new ParameterValues(values);
    }

    public static bool IsValidName(string name) =>
        name.Length > 0 && (char.IsLetter(name[0]) || name[0] == '_') &&
        name.All(c => char.IsLetterOrDigit(c) || c == '_') && !Expression.IsReserved(name);
}
