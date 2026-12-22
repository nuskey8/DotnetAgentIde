using System.Text.Json.Nodes;
using AgentIde.Analysis;

namespace AgentIde.Cli;

internal static class Output
{
    public static void Write(
        IEnumerable<Hit> results,
        bool json,
        bool jsonl,
        string? output,
        View view
    )
    {
        if (jsonl || output != null)
        {
            using var file =
                output == null
                    ? null
                    : new StreamWriter(File.Open(output, FileMode.CreateNew, FileAccess.Write));
            var writer = file ?? Console.Out;
            foreach (var hit in results)
                writer.WriteLine(ToJson(hit).ToJsonString());
        }
        else if (json)
            Console.WriteLine(new JsonArray(results.Select(ToJson).ToArray()).ToJsonString());
        else
            Terminal.Results(results, view);
    }

    static JsonObject ToJson(Hit hit)
    {
        var item = new JsonObject
        {
            ["path"] = hit.Path,
            ["line"] = hit.Line,
            ["column"] = hit.Column,
            ["kind"] = hit.Kind,
            ["detail"] = hit.Detail,
            ["source"] = hit.Source,
        };
        if (hit.Context != null)
            item["context"] = hit.Context;
        if (hit.References is not null)
            item["references"] = hit.References.Value;
        if (!string.IsNullOrEmpty(hit.Documentation))
            item["documentation"] = hit.Documentation;
        if (hit.Replacement != null)
        {
            item["replacement"] = hit.Replacement;
            item["length"] = hit.Length;
        }
        return item;
    }
}
