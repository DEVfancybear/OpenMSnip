using System.Buffers;
using System.Text;

namespace OpenMSnip.Core;

/// <summary>Writes recognized characters as LaTeX: raised and lowered digits, roots and symbols. Enough for formulas in one line.</summary>
public static class PlainFormula
{
    const string Raised = "⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻⁼⁽⁾ⁿⁱ", RaisedAs = "0123456789+-=()ni", Lowered = "₀₁₂₃₄₅₆₇₈₉₊₋₌₍₎ₙᵢ", LoweredAs = "0123456789+-=()ni";
    static readonly SearchValues<char> s_reserved = SearchValues.Create("%&#$_{}");

    public static string ToLatex(string text)
    {
        List<string> lines = [.. text.ReplaceLineEndings("\n").Split('\n').Select(Line).Where(l => l.Length > 0)];
        return lines.Count > 1 ? "\\begin{gathered}\n" + string.Join(" \\\\\n", lines) + "\n\\end{gathered}" : string.Concat(lines);
    }

    static string Line(string line)
    {
        var latex = new StringBuilder(line.Length * 2);
        for (int i = 0; i < line.Length;)
        {
            char c = line[i];
            if (Run(line, i, Raised) is > 0 and var up) { Script('^', line.AsSpan(i, up), Raised, RaisedAs); i += up; continue; }
            if (Run(line, i, Lowered) is > 0 and var down) { Script('_', line.AsSpan(i, down), Lowered, LoweredAs); i += down; continue; }
            i++;
            switch (c)
            {
                case ' ' or '\u00a0' or '\t': if (latex.Length > 0 && latex[^1] != ' ') latex.Append(' '); break;
                case '°': latex.Append(@"^\circ"); break;
                case '−' or '–': latex.Append('-'); break;
                case '′': latex.Append('\''); break;
                case '√': i = Root(line, i, latex); break;
                case '\\': latex.Append(@"\backslash"); break;
                default:
                    if (s_reserved.Contains(c)) latex.Append('\\').Append(c);
                    else if (c > 127 && MathSymbols.CommandFor(c) is { } command) latex.Append('\\').Append(command); else { Separate(latex, c); latex.Append(c); }
                    break;
            }
        }
        return latex.ToString().Trim();

        void Script(char sign, ReadOnlySpan<char> run, string from, string to)
        {
            latex.Append(sign);
            if (run.Length > 1) latex.Append('{');
            foreach (char c in run) latex.Append(to[from.IndexOf(c)]);
            if (run.Length > 1) latex.Append('}');
        }
    }

    static int Run(string line, int at, string signs) => line.AsSpan(at).IndexOfAnyExcept(signs) is var end and >= 0 ? end : line.Length - at;

    /// <summary>A letter must not become a part of the command in front of it.</summary>
    static void Separate(StringBuilder latex, char next)
    {
        if (!char.IsAsciiLetter(next)) return;
        int i = latex.Length;
        while (i > 0 && char.IsAsciiLetter(latex[i - 1])) i--;
        if (i < latex.Length && i > 0 && latex[i - 1] == '\\') latex.Append(' ');
    }

    /// <summary>The root reaches over the bracket or the number that follows.</summary>
    static int Root(string line, int at, StringBuilder latex)
    {
        latex.Append(@"\sqrt");
        while (at < line.Length && line[at] == ' ') at++;
        int end = at;
        if (at < line.Length && line[at] == '(')
        {
            int depth = 0;
            for (; end < line.Length; end++) if (line[end] == '(') depth++; else if (line[end] == ')' && --depth == 0) break;
            if (end < line.Length) { latex.Append('{').Append(Line(line[(at + 1)..end])).Append('}'); return end + 1; }
        }
        while (end < line.Length && char.IsAsciiDigit(line[end])) end++;
        if (end > at) { latex.Append('{').Append(line, at, end - at).Append('}'); return end; }
        return at;
    }
}
