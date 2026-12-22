using Microsoft.CodeAnalysis;

namespace AgentIde.Analysis;

internal sealed record Hit(
    string Path,
    int Line,
    int Column,
    string Kind,
    string Detail,
    string Source,
    int? References = null,
    string? Documentation = null,
    string? Replacement = null,
    int? Length = null,
    string? Context = null
)
{
    public string SourceLine { get; init; } = Source;
    public int SpanLength { get; init; }

    public static Hit At(Location location, string kind, string detail)
    {
        var span = location.GetLineSpan();
        var pos = span.StartLinePosition;
        var line = location.SourceTree!.GetText().Lines[pos.Line].ToString();
        return new Hit(
            System.IO.Path.GetRelativePath(Environment.CurrentDirectory, span.Path),
            pos.Line + 1,
            pos.Character + 1,
            kind,
            detail,
            line.Trim()
        )
        {
            SourceLine = line,
            SpanLength = location.SourceSpan.Length,
        };
    }

    public static Hit For(ISymbol symbol, Location location, int context = 0)
    {
        var hit = At(
            location,
            symbol.Kind.ToString(),
            symbol.ToDisplayString(SymbolIndex.Signature)
        );
        if (context == 0)
            return hit;
        var lines = location.SourceTree!.GetText().Lines;
        var first = Math.Max(0, hit.Line - 1 - context);
        var last = hit.Line - 1 + Math.Min(context, lines.Count - hit.Line);
        return hit with
        {
            Context = string.Join(
                "\n",
                Enumerable.Range(first, last - first + 1).Select(i => $"{i + 1} | {lines[i]}")
            ),
        };
    }
}
