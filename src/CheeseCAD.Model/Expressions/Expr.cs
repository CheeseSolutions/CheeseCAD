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

    public static implicit operator Expr(double value) => new(value.ToString("R", CultureInfo.InvariantCulture));

    public static implicit operator Expr(string text) => new(text);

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
