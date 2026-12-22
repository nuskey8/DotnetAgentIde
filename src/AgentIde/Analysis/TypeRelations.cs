using Microsoft.CodeAnalysis;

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

    public IEnumerable<ISymbol> Implementations(ISymbol target)
    {
        foreach (var (symbol, _) in index.Declarations())
        {
            if (symbol is INamedTypeSymbol type)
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
                        if (type.FindImplementationForInterfaceMember(member) is { } implementation)
                            yield return implementation;
                }
            }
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
