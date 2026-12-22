using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AgentIde.Analysis;

internal sealed class Navigation(SymbolIndex index)
{
    public IEnumerable<Hit> Hover(string target)
    {
        var (symbol, location) = index.Resolve(target);
        yield return Hit.For(symbol, location) with
        {
            Documentation = symbol.GetDocumentationCommentXml()?.Trim(),
        };
    }

    public IEnumerable<Hit> Overloads(string target)
    {
        var format = SymbolIndex.Signature.AddParameterOptions(
            SymbolDisplayParameterOptions.IncludeName
                | SymbolDisplayParameterOptions.IncludeDefaultValue
        );
        if (!SymbolIndex.IsLocation(target))
        {
            var methods = index.Matches(target).OfType<IMethodSymbol>().ToArray();
            if (methods.Length == 0)
                throw new ArgumentException($"Unknown method: {target}");
            foreach (var method in methods)
                yield return Hit.At(
                    method.Locations.First(l => l.IsInSource),
                    "Method",
                    method.ToDisplayString(format)
                );
            yield break;
        }

        var (tree, offset) = index.Position(target, allowEnd: true);
        var model = index.Compilation.GetSemanticModel(tree);
        var root = tree.GetRoot();
        var call =
            root.FindToken(offset).Parent?.FirstAncestorOrSelf<InvocationExpressionSyntax>()
            ?? root.FindToken(Math.Max(0, offset - 1))
                .Parent?.FirstAncestorOrSelf<InvocationExpressionSyntax>()
            ?? throw new ArgumentException("Expected a method invocation");
        foreach (var method in model.GetMemberGroup(call.Expression).OfType<IMethodSymbol>())
            yield return Hit.At(
                call.Expression.GetLocation(),
                "Method",
                method.ToDisplayString(format)
            );
    }

    public IEnumerable<Hit> Definitions(string target, int context)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(context);
        var (symbol, _) = index.Resolve(target);
        return SymbolIndex
            .Definition(symbol)
            .Locations.Where(l => l.IsInSource)
            .Select(l => Hit.For(symbol, l, context));
    }

    public IEnumerable<Hit> References(string target, int context)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(context);
        var (symbol, _) = index.Resolve(target);
        foreach (var (candidate, location) in index.References(symbol.Name))
            if (SymbolIndex.Same(candidate, symbol))
                yield return Hit.For(symbol, location, context);
    }

    public IEnumerable<Hit> Implementations(string target)
    {
        var (symbol, _) = index.Resolve(target);
        var implementations = new TypeRelations(index).Implementations(symbol);
        foreach (var member in implementations.Distinct(SymbolEqualityComparer.Default))
        foreach (var location in member.Locations.Where(l => l.IsInSource))
            yield return Hit.For(member, location);
    }
}
