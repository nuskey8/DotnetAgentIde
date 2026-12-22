using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AgentIde.Analysis;

internal sealed class SymbolIndex(CSharpCompilation compilation)
{
    public CSharpCompilation Compilation => compilation;
    public SyntaxTree[] Trees { get; } =
        compilation
            .SyntaxTrees.Where(t => t.FilePath.Length > 0)
            .OrderBy(t => t.FilePath, StringComparer.Ordinal)
            .ToArray();
    public static readonly SymbolDisplayFormat Signature = SymbolDisplayFormat
        .CSharpErrorMessageFormat.AddMemberOptions(SymbolDisplayMemberOptions.IncludeType)
        .WithLocalOptions(SymbolDisplayLocalOptions.IncludeType);

    public SyntaxTree FileTree(string path) =>
        Trees.FirstOrDefault(t => t.FilePath == Path.GetFullPath(path))
        ?? throw new ArgumentException($"File outside compilation: {path}");

    public IEnumerable<(ISymbol Symbol, Location Location)> Declarations(SyntaxTree? file = null)
    {
        foreach (var tree in file == null ? Trees : [file])
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var node in tree.GetRoot().DescendantNodes())
            {
                if (node is not MemberDeclarationSyntax and not VariableDeclaratorSyntax)
                    continue;
                var symbol = model.GetDeclaredSymbol(node);
                if (symbol == null || symbol.Kind == SymbolKind.Local)
                    continue;
                foreach (var location in symbol.Locations)
                    if (location.SourceTree == tree && node.Span.Contains(location.SourceSpan))
                        yield return (symbol, location);
            }
        }
    }

    public ISymbol[] Matches(string query)
    {
        var key = query.Replace(", ", ",");
        return Declarations()
            .Select(d => d.Symbol)
            .Where(s =>
            {
                var display = s.ToDisplayString().Replace(", ", ",");
                var name = s.ToDisplayString(
                    SymbolDisplayFormat.CSharpErrorMessageFormat.RemoveMemberOptions(
                        SymbolDisplayMemberOptions.IncludeParameters
                    )
                );
                return s.Name == query
                    || display == key
                    || name == query
                    || display.EndsWith("." + key, StringComparison.Ordinal)
                    || name.EndsWith("." + query, StringComparison.Ordinal);
            })
            .Distinct(SymbolEqualityComparer.Default)
            .ToArray();
    }

    public static bool IsLocation(string target) => target.Contains(':');

    public (ISymbol Symbol, Location Position) Resolve(string target)
    {
        if (!IsLocation(target))
        {
            var matches = Matches(target);
            if (matches.Length == 0)
                throw new ArgumentException($"Unknown symbol: {target}");
            if (matches.Length > 1)
                throw new ArgumentException(
                    $"Ambiguous symbol, specify a location or signature: {string.Join(", ", matches.Select(s => s.ToDisplayString()))}"
                );
            return (matches[0], matches[0].Locations.First(l => l.IsInSource));
        }
        var (tree, position) = Position(target);
        var token = tree.GetRoot().FindToken(position);
        var model = compilation.GetSemanticModel(tree);
        var node = token.Parent!;
        var symbol = token.Span.Contains(position)
            ? model.GetSymbolInfo(node).Symbol
                ?? model.GetDeclaredSymbol(node)
                ?? model.GetTypeInfo(node).Type
            : null;
        if (symbol == null)
            throw new ArgumentException("No symbol at position");
        return (symbol, token.GetLocation());
    }

    public (SyntaxTree Tree, int Offset) Position(string loc, bool allowEnd = false)
    {
        var parts = loc.Split(':');
        if (
            parts.Length < 3
            || !int.TryParse(parts[^2], out int line)
            || !int.TryParse(parts[^1], out int column)
        )
            throw new ArgumentException("Expected FILE:LINE:COLUMN");
        var tree = FileTree(string.Join(':', parts[..^2]));
        var lines = tree.GetText().Lines;
        if (
            line < 1
            || line > lines.Count
            || column < 1
            || column > lines[line - 1].Span.Length + (allowEnd ? 1 : 0)
        )
            throw new ArgumentException("Position out of range");
        var position = lines[line - 1].Start + column - 1;
        return (tree, position);
    }

    public static ISymbol Definition(ISymbol symbol) =>
        (
            symbol is IMethodSymbol { ReducedFrom: { } original } ? original : symbol
        ).OriginalDefinition;

    public static bool Same(ISymbol? left, ISymbol right) =>
        left != null && SymbolEqualityComparer.Default.Equals(Definition(left), Definition(right));

    public IEnumerable<(ISymbol Target, Location Location)> References(string? filter = null)
    {
        foreach (var tree in Trees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var name in tree.GetRoot().DescendantNodes().OfType<SimpleNameSyntax>())
            {
                if (filter != null && name.Identifier.ValueText != filter)
                    continue;
                if (model.GetSymbolInfo(name).Symbol is { } target)
                    yield return (Definition(target), name.Identifier.GetLocation());
            }
        }
    }

    public Dictionary<ISymbol, int> Counts()
    {
        var counts = new Dictionary<ISymbol, int>(SymbolEqualityComparer.Default);
        foreach (var (target, _) in References())
            counts[target] = counts.GetValueOrDefault(target) + 1;
        return counts;
    }
}
