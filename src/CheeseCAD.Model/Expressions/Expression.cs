using System.Globalization;

namespace CheeseCAD.Model.Expressions;

/// <summary>
/// A parsed parameter expression such as <c>pcb_w + 2 * wall</c> or <c>3.2 mm</c>.
/// Grammar: + - * / ^, unary minus, parentheses, numbers with optional units
/// (mm cm m um in ft deg rad), parameter names, functions and the constant <c>pi</c>.
/// </summary>
public abstract record Expression
{
    private static readonly Dictionary<string, Quantity> Units = new(StringComparer.Ordinal)
    {
        ["mm"] = Quantity.Millimetres(1),
        ["cm"] = Quantity.Millimetres(10),
        ["m"] = Quantity.Millimetres(1000),
        ["um"] = Quantity.Millimetres(0.001),
        ["in"] = Quantity.Millimetres(25.4),
        ["ft"] = Quantity.Millimetres(304.8),
        ["deg"] = Quantity.Degrees(1),
        ["rad"] = Quantity.Radians(1),
    };

    /// <summary>Names that can't be used for parameters.</summary>
    public static bool IsReserved(string name) => Units.ContainsKey(name) || name == "pi" || Functions.Contains(name);

    private static readonly HashSet<string> Functions =
        ["sin", "cos", "tan", "asin", "acos", "atan", "atan2", "sqrt", "abs", "min", "max", "round", "floor", "ceil"];

    public static Expression Parse(string text) => new Parser(text).ParseAll();

    /// <summary>
    /// <paramref name="text"/> with every reference to parameter <paramref name="name"/> renamed to
    /// <paramref name="newName"/>; everything else (spacing, units, other names) is kept as written.
    /// </summary>
    public static string RenameReference(string text, string name, string newName)
    {
        var parser = new Parser(text);
        parser.ParseAll();
        var result = new System.Text.StringBuilder(text);
        foreach (var start in parser.References.Where(r => r.Name == name).Select(r => r.Start).OrderDescending())
        {
            result.Remove(start, name.Length).Insert(start, newName);
        }
        return result.ToString();
    }

    /// <summary>Parameter names this expression reads.</summary>
    public IReadOnlySet<string> Dependencies
    {
        get
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            Collect(names);
            return names;
        }
    }

    internal abstract void Collect(HashSet<string> names);

    public abstract Quantity Evaluate(Func<string, Quantity> lookup);

    // ---------------------------------------------------------------- AST

    internal sealed record Literal(Quantity Value) : Expression
    {
        internal override void Collect(HashSet<string> names) { }
        public override Quantity Evaluate(Func<string, Quantity> lookup) => Value;
    }

    internal sealed record Reference(string Name) : Expression
    {
        internal override void Collect(HashSet<string> names) => names.Add(Name);
        public override Quantity Evaluate(Func<string, Quantity> lookup) => lookup(Name);
    }

    internal sealed record Negate(Expression Operand) : Expression
    {
        internal override void Collect(HashSet<string> names) => Operand.Collect(names);

        public override Quantity Evaluate(Func<string, Quantity> lookup)
        {
            var v = Operand.Evaluate(lookup);
            return v with { Value = -v.Value };
        }
    }

    internal sealed record Binary(char Op, Expression Left, Expression Right) : Expression
    {
        internal override void Collect(HashSet<string> names)
        {
            Left.Collect(names);
            Right.Collect(names);
        }

        public override Quantity Evaluate(Func<string, Quantity> lookup)
        {
            var a = Left.Evaluate(lookup);
            var b = Right.Evaluate(lookup);
            switch (Op)
            {
                case '+':
                case '-':
                    (a, b) = Harmonize(a, b);
                    return new Quantity(Op == '+' ? a.Value + b.Value : a.Value - b.Value, a.Dimension);
                case '*':
                    return new Quantity(a.Value * b.Value, a.Dimension + b.Dimension);
                case '/':
                    if (b.Value == 0)
                    {
                        throw new ExpressionException("Division by zero.");
                    }
                    return new Quantity(a.Value / b.Value, a.Dimension - b.Dimension);
                default: // '^'
                    if (!b.Dimension.IsNone)
                    {
                        throw new ExpressionException("Exponent must be unitless.");
                    }
                    var n = b.Value;
                    if (!a.Dimension.IsNone && n != Math.Round(n))
                    {
                        throw new ExpressionException("Only whole powers of values with units are allowed.");
                    }
                    var k = (int)n;
                    return new Quantity(Math.Pow(a.Value, n), new Dimension(a.Dimension.Length * k, a.Dimension.Angle * k));
            }
        }

        /// <summary>A unitless operand added to a length/angle takes that unit (mm/deg), as in a dimension field.</summary>
        internal static (Quantity, Quantity) HarmonizePublic(Quantity a, Quantity b) => Harmonize(a, b);

        private static (Quantity, Quantity) Harmonize(Quantity a, Quantity b)
        {
            if (a.Dimension == b.Dimension)
            {
                return (a, b);
            }
            if (a.Dimension.IsNone)
            {
                return (Adopt(a, b.Dimension), b);
            }
            if (b.Dimension.IsNone)
            {
                return (a, Adopt(b, a.Dimension));
            }
            throw new ExpressionException($"Can't add {a.Dimension} and {b.Dimension}.");
        }

        private static Quantity Adopt(Quantity unitless, Dimension dimension) => dimension switch
        {
            { Length: 1, Angle: 0 } => Quantity.Millimetres(unitless.Value),
            { Length: 0, Angle: 1 } => Quantity.Degrees(unitless.Value),
            _ => throw new ExpressionException($"Can't add a plain number to a {dimension} value."),
        };
    }

    internal sealed record Call(string Name, IReadOnlyList<Expression> Arguments) : Expression
    {
        internal override void Collect(HashSet<string> names)
        {
            foreach (var a in Arguments)
            {
                a.Collect(names);
            }
        }

        public override Quantity Evaluate(Func<string, Quantity> lookup)
        {
            var args = Arguments.Select(a => a.Evaluate(lookup)).ToArray();
            void Arity(int n)
            {
                if (args.Length != n)
                {
                    throw new ExpressionException($"{Name}() takes {n} argument(s).");
                }
            }
            switch (Name)
            {
                case "sin":
                case "cos":
                case "tan":
                    Arity(1);
                    var angle = args[0].As(ValueKind.Angle);
                    return Quantity.Scalar(Name switch { "sin" => Math.Sin(angle), "cos" => Math.Cos(angle), _ => Math.Tan(angle) });
                case "asin":
                case "acos":
                case "atan":
                    Arity(1);
                    var x = args[0].As(ValueKind.Scalar);
                    return Quantity.Radians(Name switch { "asin" => Math.Asin(x), "acos" => Math.Acos(x), _ => Math.Atan(x) });
                case "atan2":
                    Arity(2);
                    var (ay, ax) = Binary.HarmonizePublic(args[0], args[1]);
                    return Quantity.Radians(Math.Atan2(ay.Value, ax.Value));
                case "sqrt":
                    Arity(1);
                    var d = args[0].Dimension;
                    if (d.Length % 2 != 0 || d.Angle % 2 != 0)
                    {
                        throw new ExpressionException($"sqrt() of {d} has no unit.");
                    }
                    return new Quantity(Math.Sqrt(args[0].Value), new Dimension(d.Length / 2, d.Angle / 2));
                case "abs":
                    Arity(1);
                    return args[0] with { Value = Math.Abs(args[0].Value) };
                case "round":
                case "floor":
                case "ceil":
                    Arity(1);
                    var v = args[0].Value;
                    return args[0] with { Value = Name switch { "round" => Math.Round(v, MidpointRounding.AwayFromZero), "floor" => Math.Floor(v), _ => Math.Ceiling(v) } };
                case "min":
                case "max":
                    if (args.Length == 0)
                    {
                        throw new ExpressionException($"{Name}() needs at least one argument.");
                    }
                    var best = args[0];
                    foreach (var arg in args.Skip(1))
                    {
                        var (p, q) = Binary.HarmonizePublic(best, arg);
                        best = Name == "min" ? (q.Value < p.Value ? q : p) : (q.Value > p.Value ? q : p);
                    }
                    return best;
                default:
                    throw new ExpressionException($"Unknown function {Name}().");
            }
        }
    }

    // ---------------------------------------------------------------- parser

    private sealed class Parser(string text)
    {
        private int _pos;

        /// <summary>Where each parameter reference starts in the text.</summary>
        public List<(int Start, string Name)> References { get; } = [];

        public Expression ParseAll()
        {
            var e = ParseSum();
            SkipSpace();
            if (_pos < text.Length)
            {
                throw Error($"Unexpected '{text[_pos]}'");
            }
            return e;
        }

        private Expression ParseSum()
        {
            var left = ParseProduct();
            while (TryConsume('+', '-') is { } op)
            {
                left = new Binary(op, left, ParseProduct());
            }
            return left;
        }

        private Expression ParseProduct()
        {
            var left = ParseUnary();
            while (TryConsume('*', '/') is { } op)
            {
                left = new Binary(op, left, ParseUnary());
            }
            return left;
        }

        private Expression ParseUnary()
        {
            if (TryConsume('-') is not null)
            {
                return new Negate(ParseUnary());
            }
            if (TryConsume('+') is not null)
            {
                return ParseUnary();
            }
            return ParsePower();
        }

        private Expression ParsePower()
        {
            var b = ParsePrimary();
            if (TryConsume('^') is not null)
            {
                // Right-associative; exponent may be negative.
                return new Binary('^', b, ParseUnary());
            }
            return b;
        }

        private Expression ParsePrimary()
        {
            SkipSpace();
            if (_pos >= text.Length)
            {
                throw Error("Unexpected end of expression");
            }
            var c = text[_pos];
            if (c == '(')
            {
                _pos++;
                var inner = ParseSum();
                Expect(')');
                return inner;
            }
            if (char.IsDigit(c) || c == '.')
            {
                return ParseNumber();
            }
            if (char.IsLetter(c) || c == '_')
            {
                var nameStart = _pos;
                var name = ReadIdentifier();
                if (name == "pi")
                {
                    return new Literal(Quantity.Scalar(Math.PI));
                }
                SkipSpace();
                if (_pos < text.Length && text[_pos] == '(')
                {
                    if (!Functions.Contains(name))
                    {
                        throw Error($"Unknown function '{name}'");
                    }
                    _pos++;
                    var args = new List<Expression>();
                    SkipSpace();
                    if (_pos < text.Length && text[_pos] == ')')
                    {
                        _pos++;
                        return new Call(name, args);
                    }
                    do
                    {
                        args.Add(ParseSum());
                    }
                    while (TryConsume(',') is not null);
                    Expect(')');
                    return new Call(name, args);
                }
                if (Units.ContainsKey(name))
                {
                    throw Error($"Unit '{name}' needs a number in front of it");
                }
                References.Add((nameStart, name));
                return new Reference(name);
            }
            throw Error($"Unexpected '{c}'");
        }

        private Literal ParseNumber()
        {
            var start = _pos;
            while (_pos < text.Length && (char.IsDigit(text[_pos]) || text[_pos] == '.'))
            {
                _pos++;
            }
            if (_pos < text.Length && (text[_pos] == 'e' || text[_pos] == 'E'))
            {
                var save = _pos;
                _pos++;
                if (_pos < text.Length && (text[_pos] == '+' || text[_pos] == '-'))
                {
                    _pos++;
                }
                if (_pos < text.Length && char.IsDigit(text[_pos]))
                {
                    while (_pos < text.Length && char.IsDigit(text[_pos]))
                    {
                        _pos++;
                    }
                }
                else
                {
                    _pos = save; // e.g. "2 em" is not an exponent
                }
            }
            if (!double.TryParse(text.AsSpan(start, _pos - start), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                throw Error($"Bad number '{text[start.._pos]}'");
            }

            // Optional unit right after the number: "3mm", "3 mm", "45 deg", "45°".
            var afterNumber = _pos;
            SkipSpace();
            if (_pos < text.Length && text[_pos] == '°')
            {
                _pos++;
                return new Literal(Quantity.Degrees(value));
            }
            if (_pos < text.Length && char.IsLetter(text[_pos]))
            {
                var identStart = _pos;
                var unit = ReadIdentifier();
                if (Units.TryGetValue(unit, out var scale))
                {
                    return new Literal(scale with { Value = scale.Value * value });
                }
                _pos = identStart;
                throw Error($"Unknown unit '{unit}'");
            }
            _pos = afterNumber;
            return new Literal(Quantity.Scalar(value));
        }

        private string ReadIdentifier()
        {
            var start = _pos;
            while (_pos < text.Length && (char.IsLetterOrDigit(text[_pos]) || text[_pos] == '_'))
            {
                _pos++;
            }
            return text[start.._pos];
        }

        private char? TryConsume(params ReadOnlySpan<char> ops)
        {
            SkipSpace();
            if (_pos < text.Length && ops.Contains(text[_pos]))
            {
                return text[_pos++];
            }
            return null;
        }

        private void Expect(char c)
        {
            if (TryConsume(c) is null)
            {
                throw Error($"Expected '{c}'");
            }
        }

        private void SkipSpace()
        {
            while (_pos < text.Length && char.IsWhiteSpace(text[_pos]))
            {
                _pos++;
            }
        }

        private ExpressionException Error(string message) => new($"{message} at position {_pos + 1} in \"{text}\".");
    }
}
