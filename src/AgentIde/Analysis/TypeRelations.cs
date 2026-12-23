using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AgentIde.Analysis;

internal sealed class TypeRelations(SymbolIndex index)
{
    static bool DerivesFrom(INamedTypeSymbol type, INamedTypeSymbol target)
    {
        if (type.AllInterfaces.Any(i => SymbolIndex.Same(i, target)))
            return true;
        for (var parent = type.BaseType; parent != null; parent = parent.BaseType)
            if (SymbolIndex.Same(parent, target))
                return true;
        return false;
    }

    static bool ShouldDescendForImplementations(SyntaxNode node) =>
        node
            is CompilationUnitSyntax
                or BaseNamespaceDeclarationSyntax
                or BaseTypeDeclarationSyntax;

    public IEnumerable<ISymbol> Implementations(ISymbol target)
    {
        var checkTypes =
            target is INamedTypeSymbol || target.ContainingType?.TypeKind == TypeKind.Interface;
        var checkOverrides = target is IMethodSymbol or IPropertySymbol or IEventSymbol;
        var isIndexer = target is IPropertySymbol { IsIndexer: true };

        foreach (var tree in index.Trees)
        {
            var text = tree.GetText().ToString();
            var treeMayHaveTypes = checkTypes && text.Contains(':', StringComparison.Ordinal);
            var treeMayHaveOverrides =
                checkOverrides
                && text.Contains("override", StringComparison.Ordinal)
                && (isIndexer || text.Contains(target.Name, StringComparison.Ordinal));
            if (!treeMayHaveTypes && !treeMayHaveOverrides)
                continue;

            SemanticModel? model = null;
            foreach (var node in tree.GetRoot().DescendantNodes(ShouldDescendForImplementations))
            {
                if (
                    treeMayHaveTypes
                    && node is BaseTypeDeclarationSyntax { BaseList: not null } typeDecl
                )
                {
                    model ??= index.Compilation.GetSemanticModel(tree);
                    if (model.GetDeclaredSymbol(typeDecl) is INamedTypeSymbol type)
                    {
                        if (target is INamedTypeSymbol baseType && DerivesFrom(type, baseType))
                            yield return type;
                        else if (target.ContainingType?.TypeKind == TypeKind.Interface)
                        {
                            foreach (
                                var contract in type.AllInterfaces.Where(i =>
                                    SymbolIndex.Same(i, target.ContainingType)
                                )
                            )
                            foreach (
                                var member in contract
                                    .GetMembers(target.Name)
                                    .Where(m => SymbolIndex.Same(m, target))
                            )
                                if (
                                    type.FindImplementationForInterfaceMember(member) is
                                    { } implementation
                                )
                                    yield return implementation;
                        }
                    }
                }
                else if (
                    treeMayHaveOverrides
                    && node is MemberDeclarationSyntax memberDecl
                    && memberDecl.Modifiers.Any(SyntaxKind.OverrideKeyword)
                    && MatchesOverrideName(memberDecl, target.Name)
                )
                {
                    model ??= index.Compilation.GetSemanticModel(tree);
                    var declaredNodes = memberDecl is EventFieldDeclarationSyntax ef
                        ? ef.Declaration.Variables.Cast<SyntaxNode>()
                        : [memberDecl];
                    foreach (var declNode in declaredNodes)
                    {
                        if (model.GetDeclaredSymbol(declNode) is not { } symbol)
                            continue;
                        for (var current = symbol; current.IsOverride; )
                        {
                            var parent = current switch
                            {
                                IMethodSymbol method => (ISymbol?)method.OverriddenMethod,
                                IPropertySymbol property => property.OverriddenProperty,
                                IEventSymbol ev => ev.OverriddenEvent,
                                _ => null,
                            };
                            if (parent == null)
                                break;
                            if (SymbolIndex.Same(parent, target))
                                yield return symbol;
                            current = parent;
                        }
                    }
                }
            }
        }
    }

    static bool MatchesOverrideName(MemberDeclarationSyntax member, string targetName) =>
        member switch
        {
            MethodDeclarationSyntax m => m.Identifier.ValueText == targetName,
            PropertyDeclarationSyntax p => p.Identifier.ValueText == targetName,
            EventDeclarationSyntax e => e.Identifier.ValueText == targetName,
            EventFieldDeclarationSyntax ef => ef.Declaration.Variables.Any(v =>
                v.Identifier.ValueText == targetName
            ),
            IndexerDeclarationSyntax => true,
            _ => true,
        };
}
