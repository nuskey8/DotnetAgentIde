using System.Text.Json;
using AgentIde.Analysis;
using AgentIde.Projects;

namespace AgentIde.Cli;

internal static class CommandRunner
{
    public static int Run(
        string? project,
        bool json,
        Func<SymbolIndex, IEnumerable<Hit>> query,
        bool jsonl = false,
        string? output = null,
        int offset = 0,
        int limit = int.MaxValue,
        View view = View.List,
        bool parseDocumentation = false
    )
    {
        try
        {
            if (offset < 0 || limit < 1)
                throw new ArgumentException("Expected --offset >= 0 and --limit >= 1");
            if (json && (jsonl || output != null))
                throw new ArgumentException("Choose --json or JSONL output");
            var results = query(new SymbolIndex(Workspace.Load(project, parseDocumentation)));
            Output.Write(results.Skip(offset).Take(limit), json, jsonl, output, view);
            return 0;
        }
        catch (Exception ex)
            when (ex
                    is ArgumentException
                        or IOException
                        or UnauthorizedAccessException
                        or InvalidOperationException
                        or System.Xml.XmlException
                        or JsonException
                        or BadImageFormatException
                        or System.ComponentModel.Win32Exception
            )
        {
            Terminal.Error(ex.Message);
            return 1;
        }
    }
}
