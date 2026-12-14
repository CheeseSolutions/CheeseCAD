using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CheeseCAD.Model.Expressions;

/// <summary>
/// An expression-valued field stored in the document, e.g. an extrude distance.
/// Converts implicitly from numbers (in the field's default unit: mm or degrees) and
/// from expression text (<c>"wall + 2 mm"</c>). Serialized as its text.
/// </summary>
[JsonConverter(typeof(ExprJsonConverter))]
public readonly record struct Expr
{
    private readonly Expression? _parsed;

    public Expr(string text)
    {
        Text = text;
        _parsed = Expression.Parse(text);
    }

    public string Text => field ?? "0";

    public Expression Parsed => _parsed ?? Expression.Parse(Text);

    public IReadOnlySet<string> Dependencies => Parsed.Dependencies;

    /// <summary>This expression with parameter <paramref name="name"/> renamed (itself if it doesn't use it).</summary>
    public Expr RenameReference(string name, string newName) =>
        Dependencies.Contains(name) ? new(Expression.RenameReference(Text, name, newName)) : this;

    public static implicit operator Expr(double value) => new(value.ToString("R", CultureInfo.InvariantCulture));

    public static implicit operator Expr(string text) => new(text);

    // Arithmetic builds expression text, so results stay parametric in the document:
    // pcbWidth + 2 * wall  ->  "pcb_w + 2 * wall".
    public static Expr operator +(Expr a, Expr b) => new($"{a.Operand(1)} + {b.Operand(1)}");
    public static Expr operator -(Expr a, Expr b) => new($"{a.Operand(1)} - {b.Operand(2)}");
    public static Expr operator *(Expr a, Expr b) => new($"{a.Operand(2)} * {b.Operand(2)}");
    public static Expr operator /(Expr a, Expr b) => new($"{a.Operand(2)} / {b.Operand(3)}");
    public static Expr operator -(Expr a) => new($"-{a.Operand(3)}");

    /// <summary>The text, parenthesised unless it binds at least as tightly as <paramref name="level"/> (1 sum, 2 product, 3 atom).</summary>
    private string Operand(int level) => Precedence(Text) >= level ? Text : $"({Text})";

    private static int Precedence(string text)
    {
        var depth = 0;
        var lowest = 3;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth--;
            }
            else if (depth == 0 && i > 0 && (c == '+' || c == '-') && !IsExponentSign(text, i))
            {
                return 1;
            }
            else if (depth == 0 && (c == '*' || c == '/'))
            {
                lowest = 2;
            }
            else if (depth == 0 && i == 0 && c == '-')
            {
                lowest = Math.Min(lowest, 2);
            }
        }
        return lowest;
    }

    private static bool IsExponentSign(string text, int i) =>
        i >= 2 && (text[i - 1] == 'e' || text[i - 1] == 'E') && char.IsDigit(text[i - 2]);

    public override string ToString() => Text;
}

/// <summary>A 2D point whose coordinates are expressions (sketch coordinates, mm).</summary>
public readonly record struct Expr2(Expr X, Expr Y)
{
    public static implicit operator Expr2((double X, double Y) p) => new(p.X, p.Y);

    public static implicit operator Expr2((string X, string Y) p) => new(p.X, p.Y);

    public static implicit operator Expr2((string X, double Y) p) => new(p.X, p.Y);

    public static implicit operator Expr2((double X, string Y) p) => new(p.X, p.Y);

    public IEnumerable<string> Dependencies => X.Dependencies.Concat(Y.Dependencies);
}

internal sealed class ExprJsonConverter : JsonConverter<Expr>
{
    public static readonly ExprJsonConverter Instance = new();

    public override Expr Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.String => new Expr(reader.GetString()!),
            JsonTokenType.Number => reader.GetDouble(),
            _ => throw new JsonException("Expected an expression string."),
        };

    public override void Write(Utf8JsonWriter writer, Expr value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Text);
}

/// <summary>
/// Writes every expression through <paramref name="visit"/>: serializing with it reaches each
/// <see cref="Expr"/> of a document, whichever feature or sketch holds it.
/// </summary>
internal sealed class ExprVisitingConverter(Func<Expr, Expr> visit) : JsonConverter<Expr>
{
    public override Expr Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        ExprJsonConverter.Instance.Read(ref reader, typeToConvert, options);

    public override void Write(Utf8JsonWriter writer, Expr value, JsonSerializerOptions options) =>
        writer.WriteStringValue(visit(value).Text);
}
