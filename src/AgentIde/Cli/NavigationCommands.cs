using AgentIde.Analysis;
using ConsoleAppFramework;

namespace AgentIde.Cli;

public sealed class NavigationCommands
{
    /// <summary>Show definitions with source context.</summary>
    /// <param name="target">Type.Member, 'Type.Method(int)' or FILE:LINE:COLUMN.</param>
    /// <param name="project">Trusted .csproj, .sln or .slnx to evaluate with MSBuild.</param>
    /// <param name="context">Lines to include before and after each match.</param>
    /// <param name="json">Write a JSON array.</param>
    public int Definition(
        [Argument] string target,
        string? project = null,
        int context = 0,
        bool json = false
    ) =>
        CommandRunner.Run(
            project,
            json,
            index => new Navigation(index).Definitions(target, context),
            view: View.Source
        );

    /// <summary>Show types, documentation or overloads.</summary>
    /// <param name="target">Type.Member, 'Type.Method(int)' or FILE:LINE:COLUMN.</param>
    /// <param name="project">Trusted .csproj, .sln or .slnx to evaluate with MSBuild.</param>
    /// <param name="overloads">List signatures by method name or invocation position.</param>
    /// <param name="json">Write a JSON array.</param>
    public int Hover(
        [Argument] string target,
        string? project = null,
        bool overloads = false,
        bool json = false
    ) =>
        CommandRunner.Run(
            project,
            json,
            index =>
                overloads
                    ? new Navigation(index).Overloads(target)
                    : new Navigation(index).Hover(target),
            view: overloads ? View.List : View.Source,
            parseDocumentation: !overloads
        );

    /// <summary>Find symbol usages.</summary>
    /// <param name="target">Type.Member, 'Type.Method(int)' or FILE:LINE:COLUMN.</param>
    /// <param name="project">Trusted .csproj, .sln or .slnx to evaluate with MSBuild.</param>
    /// <param name="offset">Number of results to skip.</param>
    /// <param name="limit">Maximum number of results.</param>
    /// <param name="context">Lines to include before and after each match.</param>
    /// <param name="json">Write a JSON array.</param>
    public int References(
        [Argument] string target,
        string? project = null,
        int offset = 0,
        int limit = int.MaxValue,
        int context = 0,
        bool json = false
    ) =>
        CommandRunner.Run(
            project,
            json,
            index => new Navigation(index).References(target, context),
            offset: offset,
            limit: limit,
            view: View.References
        );

    /// <summary>Find derived types, interface implementations or overrides.</summary>
    /// <param name="target">Type.Member, 'Type.Method(int)' or FILE:LINE:COLUMN.</param>
    /// <param name="project">Trusted .csproj, .sln or .slnx to evaluate with MSBuild.</param>
    /// <param name="json">Write a JSON array.</param>
    public int Implementations(
        [Argument] string target,
        string? project = null,
        bool json = false
    ) => CommandRunner.Run(project, json, index => new Navigation(index).Implementations(target));
}
