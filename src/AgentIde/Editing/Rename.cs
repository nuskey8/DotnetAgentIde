using AgentIde.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace AgentIde.Editing;

internal sealed class Rename(SymbolIndex index)
{
    public IEnumerable<Hit> Execute(string target, string newName, bool apply)
    {
        if (
            !SyntaxFacts.IsValidIdentifier(newName)
            || SyntaxFacts.GetKeywordKind(newName) != SyntaxKind.None
        )
            throw new ArgumentException($"Invalid C# identifier: {newName}");
        var (resolved, position) = index.Resolve(target);
        var symbol = SymbolIndex.Definition(resolved);
        if (
            SymbolIndex.IsLocation(target)
            && position.SourceTree!.GetRoot().FindToken(position.SourceSpan.Start).ValueText
                != symbol.Name
        )
            throw new ArgumentException("Choose the identifier to rename");
        if (symbol.Name == newName)
            throw new ArgumentException("The names are identical");
        if (
            symbol.IsImplicitlyDeclared
            || symbol.Locations.All(l => !l.IsInSource)
            || symbol
                is not (
                    ILocalSymbol
                    or IParameterSymbol
                    or IFieldSymbol
                    or IPropertySymbol
                    or INamedTypeSymbol
                    or IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.LocalFunction }
                )
        )
            throw new ArgumentException(
                "Expected a source declaration with a renameable identifier"
            );
        if (
            symbol.IsOverride
            || symbol.IsVirtual
            || symbol.IsAbstract && symbol is not INamedTypeSymbol
            || symbol
                is IMethodSymbol { PartialDefinitionPart: not null }
                    or IMethodSymbol { PartialImplementationPart: not null }
            || symbol.ContainingType is { } owner
                && owner
                    .AllInterfaces.SelectMany(i => i.GetMembers())
                    .Any(m =>
                        SymbolIndex.Same(owner.FindImplementationForInterfaceMember(m), symbol)
                    )
        )
            throw new ArgumentException("Renaming linked declarations is not supported");
        if (
            symbol.ContainingSymbol is INamespaceOrTypeSymbol container
            && container.GetMembers(newName).Length > 0
        )
            throw new ArgumentException($"Name already exists: {newName}");

        var declarations = symbol.Locations.Where(l => l.IsInSource);
        if (symbol is INamedTypeSymbol type)
            declarations = declarations.Concat(
                type.GetMembers()
                    .OfType<IMethodSymbol>()
                    .Where(m =>
                        !m.IsImplicitlyDeclared
                        && m.MethodKind
                            is MethodKind.Constructor
                                or MethodKind.StaticConstructor
                                or MethodKind.Destructor
                    )
                    .SelectMany(m => m.Locations)
            );
        var references = index
            .References(symbol.Name)
            .Where(r => SymbolIndex.Same(r.Target, symbol))
            .Select(r => r.Location);
        var locations = declarations
            .Concat(references)
            .Distinct()
            .OrderBy(l => l.SourceTree!.FilePath, StringComparer.Ordinal)
            .ThenBy(l => l.SourceSpan.Start)
            .ToArray();
        foreach (var location in locations)
        {
            var model = index.Compilation.GetSemanticModel(location.SourceTree!);
            if (model.LookupSymbols(location.SourceSpan.Start, name: newName).Any())
                throw new ArgumentException($"Name already in scope: {newName}");
            var token = location.SourceTree!.GetRoot().FindToken(location.SourceSpan.Start);
            if (token.ValueText != symbol.Name || token.Span != location.SourceSpan)
                throw new ArgumentException("Unsupported declaration or reference syntax");
        }

        if (apply)
            Apply(locations, newName);
        return locations.Select(l =>
            Hit.At(l, "Rename", $"{symbol.Name} -> {newName}") with
            {
                Replacement = newName,
                Length = l.SourceSpan.Length,
            }
        );
    }

    void Apply(Location[] locations, string newName)
    {
        var updated = index.Compilation;
        var files = new List<SourceChange>();
        foreach (var group in locations.GroupBy(l => l.SourceTree!))
        {
            var tree = group.Key;
            var original = tree.GetText();
            var changed = original.WithChanges(
                group.Select(l => new TextChange(l.SourceSpan, newName))
            );
            updated = updated.ReplaceSyntaxTree(tree, tree.WithChangedText(changed));
            files.Add(new SourceChange(tree.FilePath, original.ToString(), changed.ToString()));
        }

        var existing = Errors(index.Compilation).ToList();
        foreach (var error in Errors(updated))
            if (!existing.Remove(error))
                throw new ArgumentException($"Rename introduces an error: {error}");
        SourceChange.Commit(files);
    }

    static IEnumerable<string> Errors(Compilation compilation) =>
        compilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => $"{d.Location.SourceTree?.FilePath} {d.Id} {d.GetMessage()}");
}
