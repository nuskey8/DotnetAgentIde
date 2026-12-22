using AgentIde.Analysis;
using Microsoft.CodeAnalysis.CSharp;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace AgentIde.Cli;

internal static class SourceSnippet
{
    public static void Outline(Hit hit)
    {
        Gutter(hit.Line, false);
        var count = Terminal.ReferenceCount(hit.References);
        Code(hit.SourceLine + count);
    }

    static int Width(string text) => Segment.CellCount([new Segment(text.Replace("\t", "    "))]);

    static void Gutter(int line, bool active)
    {
        Terminal.Write($"{(active ? '>' : ' ')}{line, 4} | ", active ? Color.Aqua : Color.Grey);
    }

    public static void Show(Hit hit, Color color)
    {
        if (hit.Context == null)
            Row(hit.Line, hit.SourceLine);
        else
            foreach (var line in hit.Context.Split('\n'))
            {
                var separator = line.IndexOf(" | ", StringComparison.Ordinal);
                Row(int.Parse(line[..separator]), line[(separator + 3)..]);
            }

        void Row(int number, string source)
        {
            Gutter(number, number == hit.Line);
            Code(source);
            if (number != hit.Line)
                return;
            var start = Math.Min(hit.Column - 1, source.Length);
            var end = start + Math.Min(hit.SpanLength, source.Length - start);
            var length = Math.Max(1, Width(source[start..end]));
            Terminal.Write("      | ", Color.Grey);
            Terminal.Write(
                new string(' ', Width(source[..start])) + new string('^', length) + "\n",
                color,
                true
            );
        }
    }

    static void Code(string line)
    {
        line = line.Replace("\t", "    ");
        if (Console.IsOutputRedirected || !Terminal.ColorEnabled)
        {
            Terminal.Write(line + "\n");
            return;
        }
        var offset = 0;
        foreach (var token in SyntaxFactory.ParseTokens(line))
        {
            if (token.SpanStart > offset)
            {
                var gap = line[offset..token.SpanStart];
                Terminal.Write(gap, string.IsNullOrWhiteSpace(gap) ? null : Color.Grey);
            }
            Color? color = token.Kind() switch
            {
                SyntaxKind.StringLiteralToken or SyntaxKind.CharacterLiteralToken => Color.Green,
                SyntaxKind.NumericLiteralToken => Color.Yellow,
                var kind when SyntaxFacts.IsKeywordKind(kind) => Color.Fuchsia,
                _ => null,
            };
            Terminal.Write(token.Text, color);
            offset = token.Span.End;
        }
        Console.WriteLine();
    }
}
