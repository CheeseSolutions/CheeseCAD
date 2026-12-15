namespace CheeseCAD.Model.Expressions;

/// <summary>
/// Parameter names that could complete the name being typed in an expression. <see cref="Start"/> and
/// <see cref="Length"/> are the text a chosen name replaces.
/// </summary>
/// <param name="Complete">The name is already one that means something (a parameter, unit or function): don't replace it unasked.</param>
public sealed record ReferenceCompletion(int Start, int Length, IReadOnlyList<string> Names, bool Complete)
{
    /// <summary>
    /// Completions at <paramref name="caret"/>, or null if there are none or a name can't go there (after a number or
    /// another value). Names starting with the typed text come first, then those containing it. With
    /// <paramref name="all"/>, every name if nothing is typed yet or the name there is already a parameter (to swap it).
    /// </summary>
    public static ReferenceCompletion? At(string text, int caret, IEnumerable<string> names, bool all = false)
    {
        static bool InName(char c) => char.IsLetterOrDigit(c) || c == '_';

        caret = Math.Clamp(caret, 0, text.Length);
        var start = caret;
        while (start > 0 && InName(text[start - 1]))
        {
            start--;
        }
        // "5mm": a number with its unit, not a name.
        if (start < caret && char.IsDigit(text[start]))
        {
            return null;
        }
        // "5 m", ") w", "1. m": only a unit or an operator can follow a value.
        var before = text.AsSpan(0, start).TrimEnd();
        if (before.Length > 0 && (InName(before[^1]) || before[^1] is ')' or '.'))
        {
            return null;
        }
        var typed = text[start..caret];
        if (typed.Length == 0 && !all)
        {
            return null;
        }
        var end = caret;
        while (end < text.Length && InName(text[end]))
        {
            end++;
        }
        var word = text[start..end];
        var known = names.ToList();
        if (all && known.Contains(word))
        {
            typed = "";
        }
        var matches = known
            .Where(n => n != word && n.Contains(typed, StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n.StartsWith(typed, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ToList();
        return matches.Count == 0 ? null : new(start, end - start, matches, known.Contains(word) || Expression.IsReserved(word));
    }

    /// <summary>The text with <paramref name="name"/> filled in, and where the caret goes.</summary>
    public (string Text, int Caret) Apply(string text, string name) =>
        (text.Remove(Start, Length).Insert(Start, name), Start + name.Length);
}
