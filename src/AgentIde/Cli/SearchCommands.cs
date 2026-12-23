using AgentIde.Analysis;
using ConsoleAppFramework;

namespace AgentIde.Cli;

public sealed class SearchCommands
{
    /// <summary>List declarations in a file or workspace.</summary>
    /// <param name="file">C# file. Omit to inspect the workspace.</param>
    /// <param name="project">Trusted .csproj, .sln or .slnx to evaluate with MSBuild.</param>
    /// <param name="references">Include workspace reference counts.</param>
    /// <param name="offset">Number of results to skip.</param>
    /// <param name="limit">Maximum number of results.</param>
    /// <param name="json">Write a JSON array.</param>
    public int Outline(
        [Argument] string? file = null,
        string? project = null,
        bool references = false,
        int offset = 0,
        int limit = int.MaxValue,
        bool json = false
    ) =>
        CommandRunner.Run(
            project,
            json,
            index => new Search(index).List(file, outline: !json, references: references),
            offset: offset,
            limit: limit,
            view: View.Outline
        );

    /// <summary>Search declarations by name or export a JSONL index.</summary>
    /// <param name="query">Case-insensitive search text.</param>
    /// <param name="jsonl">Stream one JSON object per line.</param>
    /// <param name="output">Create a new JSONL file without overwriting it.</param>
    /// <param name="project">Trusted .csproj, .sln or .slnx to evaluate with MSBuild.</param>
    /// <param name="offset">Number of results to skip.</param>
    /// <param name="limit">Maximum number of results.</param>
    /// <param name="json">Write a JSON array.</param>
    public int Symbols(
        [Argument] string? query = null,
        bool jsonl = false,
        string? output = null,
        string? project = null,
        int offset = 0,
        int limit = int.MaxValue,
        bool json = false
    ) =>
        CommandRunner.Run(
            project,
            json,
            index => new Search(index).List(query: query),
            jsonl: jsonl,
            output: output,
            offset: offset,
            limit: limit
        );

    /// <summary>List compiler errors and warnings.</summary>
    /// <param name="file">C# file. Omit to inspect the workspace.</param>
    /// <param name="project">Trusted .csproj, .sln or .slnx to evaluate with MSBuild.</param>
    /// <param name="json">Write a JSON array.</param>
    public int Diagnostics(
        [Argument] string? file = null,
        string? project = null,
        bool json = false
    ) =>
        CommandRunner.Run(
            project,
            json,
            index => new Search(index).Diagnostics(file),
            view: View.Diagnostics
        );

    /// <summary>Search source declarations and XML documentation.</summary>
    /// <param name="query">Case-insensitive search text.</param>
    /// <param name="external">Search member IDs in referenced assembly XML documentation.</param>
    /// <param name="project">Trusted .csproj, .sln or .slnx to evaluate with MSBuild.</param>
    /// <param name="offset">Number of results to skip.</param>
    /// <param name="limit">Maximum number of results.</param>
    /// <param name="json">Write a JSON array.</param>
    public int Doc(
        [Argument] string? query = null,
        bool external = false,
        string? project = null,
        int offset = 0,
        int limit = int.MaxValue,
        bool json = false
    ) =>
        CommandRunner.Run(
            project,
            json,
            index =>
                (
                    external
                        ? ReferenceDocumentation.Find(index.Compilation, query)
                        : new Search(index).List(query: query, documentation: true)
                ),
            offset: offset,
            limit: limit,
            parseDocumentation: !external
        );

    /// <summary>Count references to public APIs in this compilation.</summary>
    /// <param name="project">Trusted .csproj, .sln or .slnx to evaluate with MSBuild.</param>
    /// <param name="unused">Only include APIs without explicit references.</param>
    /// <param name="json">Write a JSON array.</param>
    public int Analyze(string? project = null, bool unused = false, bool json = false) =>
        CommandRunner.Run(project, json, index => new Search(index).Usage(unused));
}
