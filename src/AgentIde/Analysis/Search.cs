using Microsoft.CodeAnalysis;

namespace AgentIde.Analysis;

internal sealed class Search(SymbolIndex index)
{
    static readonly SymbolDisplayFormat OutlineFormat = SymbolDisplayFormat
        .MinimallyQualifiedFormat.AddMemberOptions(
            SymbolDisplayMemberOptions.IncludeAccessibility
                | SymbolDisplayMemberOptions.IncludeModifiers
        )
        .RemoveMemberOptions(SymbolDisplayMemberOptions.IncludeContainingType);

    public IEnumerable<Hit> Diagnostics(string? path)
    {
        var file = path == null ? null : index.FileTree(path);
        foreach (var diagnostic in index.Compilation.GetDiagnostics())
            if (
                diagnostic.Severity >= DiagnosticSeverity.Warning
                && diagnostic.Location.SourceTree is { FilePath.Length: > 0 } source
                && (file == null || source == file)
            )
                yield return Hit.At(
                    diagnostic.Location,
                    diagnostic.Severity.ToString(),
                    $"{diagnostic.Id} {diagnostic.GetMessage()}"
                );
    }

    public IEnumerable<Hit> List(
        string? path = null,
        string? query = null,
        bool documentation = false,
        bool outline = false,
        bool references = false
    )
    {
        var counts = references ? index.Counts() : null;
        var pattern = query ?? "";
        if (documentation)
            pattern = pattern.Trim('*');
        foreach (
            var (symbol, location) in index.Declarations(path == null ? null : index.FileTree(path))
        )
        {
            var detail = symbol.ToDisplayString();
            var doc = documentation ? symbol.GetDocumentationCommentXml()?.Trim() : null;
            if (
                !detail.Contains(pattern, StringComparison.OrdinalIgnoreCase)
                && doc?.Contains(pattern, StringComparison.OrdinalIgnoreCase) != true
            )
                continue;
            var hit = Hit.At(location, symbol.Kind.ToString(), detail) with
            {
                Documentation = doc,
                References = counts?.GetValueOrDefault(symbol.OriginalDefinition),
            };
            if (outline && symbol is IMethodSymbol)
            {
                var indent = hit.SourceLine[
                    ..(hit.SourceLine.Length - hit.SourceLine.TrimStart().Length)
                ];
                hit = hit with { SourceLine = indent + symbol.ToDisplayString(OutlineFormat) };
            }
            yield return hit;
        }
    }

    public IEnumerable<Hit> Usage(bool unused)
    {
        var counts = index.Counts();
        foreach (var (symbol, location) in index.Declarations())
        {
            if (!PublicApi(symbol))
                continue;
            var count = counts.GetValueOrDefault(symbol.OriginalDefinition);
            if (!unused || count == 0)
                yield return Hit.At(location, symbol.Kind.ToString(), symbol.ToDisplayString()) with
                {
                    References = count,
                };
        }
    }

    static bool PublicApi(ISymbol symbol)
    {
        if (symbol is INamespaceSymbol)
            return false;
        for (ISymbol? current = symbol; current != null; current = current.ContainingType)
            if (current.DeclaredAccessibility != Accessibility.Public)
                return false;
        return true;
    }
}
