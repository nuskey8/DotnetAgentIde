using AgentIde.Editing;
using ConsoleAppFramework;

namespace AgentIde.Cli;

public sealed class EditorCommands
{
    /// <summary>Preview identifier edits. Use --apply to write UTF-8 source files.</summary>
    /// <param name="target">Type.Member, 'Type.Method(int)' or FILE:LINE:COLUMN.</param>
    /// <param name="newName">New C# identifier.</param>
    /// <param name="project">Trusted .csproj, .sln or .slnx to evaluate with MSBuild.</param>
    /// <param name="apply">Write edits to disk.</param>
    /// <param name="json">Write a JSON array.</param>
    public int Rename(
        [Argument] string target,
        [Argument] string newName,
        string? project = null,
        bool apply = false,
        bool json = false
    ) =>
        CommandRunner.Run(
            project,
            json,
            index => new Rename(index).Execute(target, newName, apply),
            view: View.Source
        );
}
