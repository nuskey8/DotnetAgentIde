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

    static bool ShouldDescendForDeclarations(SyntaxNode node) =>
        node
            is CompilationUnitSyntax
                or BaseNamespaceDeclarationSyntax
                or BaseTypeDeclarationSyntax
                or BaseFieldDeclarationSyntax
                or VariableDeclarationSyntax;

    public IEnumerable<(ISymbol Symbol, Location Location)> Declarations(SyntaxTree? file = null)
    {
        foreach (var tree in file == null ? Trees : [file])
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var node in tree.GetRoot().DescendantNodes(ShouldDescendForDeclarations))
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

    public IEnumerable<(ISymbol Symbol, Location Location)> Declarations(
        SyntaxTree? file,
        string? textFilter
    )
    {
        if (string.IsNullOrEmpty(textFilter))
            return Declarations(file);

        var tokens = ExtractRequiredTextTokens(textFilter);
        if (tokens.Length == 0)
            return Declarations(file);

        return FilteredDeclarations(file, tokens);
    }

    IEnumerable<(ISymbol Symbol, Location Location)> FilteredDeclarations(
        SyntaxTree? file,
        string[] requiredTokens
    )
    {
        foreach (var tree in file == null ? Trees : [file])
        {
            var text = tree.GetText().ToString();
            var matched = true;
            foreach (var token in requiredTokens)
            {
                if (!text.Contains(token, StringComparison.OrdinalIgnoreCase))
                {
                    matched = false;
                    break;
                }
            }
            if (!matched)
                continue;

            var model = compilation.GetSemanticModel(tree);
            foreach (var node in tree.GetRoot().DescendantNodes(ShouldDescendForDeclarations))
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

    static string[] ExtractRequiredTextTokens(string pattern)
    {
        var tokens = new List<string>();
        int start = -1;
        for (int i = 0; i <= pattern.Length; i++)
        {
            var isIdentChar =
                i < pattern.Length && (char.IsLetterOrDigit(pattern[i]) || pattern[i] == '_');
            if (isIdentChar)
            {
                if (start < 0)
                    start = i;
            }
            else if (start >= 0)
            {
                var token = pattern[start..i];
                if (!IsTypeAliasKeyword(token))
                    tokens.Add(token);
                start = -1;
            }
        }
        return [.. tokens];
    }

    static bool IsTypeAliasKeyword(string token) =>
        token.ToLowerInvariant()
            is "bool"
                or "byte"
                or "sbyte"
                or "char"
                or "decimal"
                or "double"
                or "float"
                or "int"
                or "uint"
                or "nint"
                or "nuint"
                or "long"
                or "ulong"
                or "short"
                or "ushort"
                or "object"
                or "string"
                or "void"
                or "dynamic";

    public ISymbol[] Matches(string query)
    {
        var key = query.Replace(", ", ",");
        var simpleName = ExtractSimpleName(query);
        var candidates =
            simpleName != null
                ? DeclarationsByName(simpleName)
                : Declarations().Select(d => d.Symbol);
        return candidates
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

    IEnumerable<ISymbol> DeclarationsByName(string simpleName)
    {
        foreach (var tree in Trees)
        {
            if (!tree.GetText().ToString().Contains(simpleName, StringComparison.Ordinal))
                continue;
            SemanticModel? model = null;
            foreach (var node in tree.GetRoot().DescendantNodes(ShouldDescendForDeclarations))
            {
                if (!MatchesDeclarationSyntax(node, simpleName))
                    continue;
                model ??= compilation.GetSemanticModel(tree);
                var symbol = model.GetDeclaredSymbol(node);
                if (symbol != null && symbol.Kind != SymbolKind.Local)
                    yield return symbol;
            }
        }
    }

    static string? ExtractSimpleName(string query)
    {
        if (query.Contains('[') || query.Contains('~') || query.Contains("operator"))
            return null;
        var span = query.AsSpan();
        var paren = span.IndexOf('(');
        if (paren >= 0)
            span = span[..paren];
        var dot = span.LastIndexOf('.');
        if (dot >= 0)
            span = span[(dot + 1)..];
        var generic = span.IndexOf('<');
        if (generic >= 0)
            span = span[..generic];
        var candidate = span.Trim().ToString();
        return
            candidate.Length > 0
            && SyntaxFacts.IsValidIdentifier(candidate)
            && SyntaxFacts.GetKeywordKind(candidate) == SyntaxKind.None
            ? candidate
            : null;
    }

    static bool MatchesDeclarationSyntax(SyntaxNode node, string simpleName) =>
        node switch
        {
            BaseTypeDeclarationSyntax t => t.Identifier.ValueText == simpleName,
            DelegateDeclarationSyntax d => d.Identifier.ValueText == simpleName,
            MethodDeclarationSyntax m => m.Identifier.ValueText == simpleName,
            PropertyDeclarationSyntax p => p.Identifier.ValueText == simpleName,
            EventDeclarationSyntax e => e.Identifier.ValueText == simpleName,
            ConstructorDeclarationSyntax c => c.Identifier.ValueText == simpleName,
            EnumMemberDeclarationSyntax em => em.Identifier.ValueText == simpleName,
            VariableDeclaratorSyntax v => v.Identifier.ValueText == simpleName,
            BaseNamespaceDeclarationSyntax ns => ns.Name.ToString() == simpleName
                || ns.Name.ToString().EndsWith("." + simpleName, StringComparison.Ordinal),
            _ => false,
        };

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
        if (filter == null)
        {
            foreach (var tree in Trees)
            {
                var model = compilation.GetSemanticModel(tree);
                foreach (var name in tree.GetRoot().DescendantNodes().OfType<SimpleNameSyntax>())
                    if (model.GetSymbolInfo(name).Symbol is { } target)
                        yield return (Definition(target), name.Identifier.GetLocation());
            }
            yield break;
        }

        var candidateTrees = new List<(SyntaxTree Tree, string Text)>();
        foreach (var tree in Trees)
        {
            var text = tree.GetText().ToString();
            if (text.Contains(filter, StringComparison.Ordinal))
                candidateTrees.Add((tree, text));
        }

        if (candidateTrees.Count == 0)
            yield break;

        if (candidateTrees.Count <= 3)
        {
            foreach (var (tree, text) in candidateTrees)
            foreach (var hit in FindReferencesInTree(tree, text, filter))
                yield return hit;
            yield break;
        }

        var buckets = new List<(ISymbol Target, Location Location)>?[candidateTrees.Count];
        Parallel.For(
            0,
            candidateTrees.Count,
            i =>
            {
                var (tree, text) = candidateTrees[i];
                List<(ISymbol, Location)>? list = null;
                foreach (var hit in FindReferencesInTree(tree, text, filter))
                    (list ??= []).Add(hit);
                buckets[i] = list;
            }
        );

        foreach (var bucket in buckets)
        {
            if (bucket == null)
                continue;
            foreach (var hit in bucket)
                yield return hit;
        }
    }

    IEnumerable<(ISymbol Target, Location Location)> FindReferencesInTree(
        SyntaxTree tree,
        string text,
        string filter
    )
    {
        SyntaxNode? root = null;
        SemanticModel? model = null;
        int pos = 0;
        int filterLen = filter.Length;
        while ((pos = text.IndexOf(filter, pos, StringComparison.Ordinal)) >= 0)
        {
            var nextPos = pos + filterLen;
            var leftOk = pos == 0 || !IsIdentifierPart(text[pos - 1]);
            var rightOk = nextPos == text.Length || !IsIdentifierPart(text[nextPos]);
            if (leftOk && rightOk)
            {
                root ??= tree.GetRoot();
                var token = root.FindToken(pos);
                if (
                    token.Span.Contains(pos)
                    && token.Parent is SimpleNameSyntax name
                    && name.Identifier == token
                    && token.ValueText == filter
                )
                {
                    model ??= compilation.GetSemanticModel(tree);
                    if (model.GetSymbolInfo(name).Symbol is { } target)
                        yield return (Definition(target), token.GetLocation());
                }
            }
            pos = nextPos;
        }
    }

    static bool IsIdentifierPart(char c) => char.IsLetterOrDigit(c) || c == '_';

    public Dictionary<ISymbol, int> Counts()
    {
        if (Trees.Length <= 4)
        {
            var counts = new Dictionary<ISymbol, int>(SymbolEqualityComparer.Default);
            foreach (var (target, _) in References())
                counts[target] = counts.GetValueOrDefault(target) + 1;
            return counts;
        }

        var locals = new Dictionary<ISymbol, int>[Trees.Length];
        Parallel.For(
            0,
            Trees.Length,
            i =>
            {
                var tree = Trees[i];
                var model = compilation.GetSemanticModel(tree);
                var local = new Dictionary<ISymbol, int>(SymbolEqualityComparer.Default);
                foreach (var name in tree.GetRoot().DescendantNodes().OfType<SimpleNameSyntax>())
                {
                    if (model.GetSymbolInfo(name).Symbol is { } target)
                    {
                        var def = Definition(target);
                        local[def] = local.GetValueOrDefault(def) + 1;
                    }
                }
                locals[i] = local;
            }
        );

        var merged = new Dictionary<ISymbol, int>(SymbolEqualityComparer.Default);
        foreach (var local in locals)
        foreach (var (symbol, count) in local)
            merged[symbol] = merged.GetValueOrDefault(symbol) + count;
        return merged;
    }
}
