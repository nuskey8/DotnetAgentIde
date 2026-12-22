using System.Xml.Linq;
using AgentIde.Analysis;
using Spectre.Console;

namespace AgentIde.Cli;

internal static class Terminal
{
    internal static bool ColorEnabled =>
        Environment.GetEnvironmentVariable("NO_COLOR") == null
        && Environment.GetEnvironmentVariable("TERM") != "dumb";

    static string Safe(string value) =>
        value.Any(char.IsControl)
            ? new string(
                value.Select(c => char.IsControl(c) && c is not ('\n' or '\t') ? ' ' : c).ToArray()
            )
            : value;

    internal static void Write(string text, Color? color = null, bool bold = false)
    {
        var value = Safe(text);
        if (Console.IsOutputRedirected || !ColorEnabled)
            Console.Write(value);
        else
            AnsiConsole.Write(
                new Text(
                    value,
                    new Style(color, decoration: bold ? Decoration.Bold : Decoration.None)
                )
            );
    }

    public static void Error(string message)
    {
        var value = Safe(message);
        if (Console.IsErrorRedirected || !ColorEnabled)
            Console.Error.WriteLine($"error: {value}");
        else
        {
            var error = AnsiConsole.Create(
                new AnsiConsoleSettings { Out = new AnsiConsoleOutput(Console.Error) }
            );
            error.Write(new Text("error: ", new Style(Color.Red, decoration: Decoration.Bold)));
            Console.Error.WriteLine(value);
        }
    }

    public static void Help(string message)
    {
        var start = message.IndexOf("Commands:", StringComparison.Ordinal);
        if (start >= 0 && message.StartsWith("Usage: [command]", StringComparison.Ordinal))
            message =
                "Usage: <command> [arguments] [options]\n\n"
                + message[start..].TrimEnd()
                + """


                    Targets:
                      symbol    Name, Type.Member or 'Namespace.Type.Method(int, string)'
                      location  FILE:LINE:COLUMN (1-based UTF-16)

                    Examples:
                      dotnet ide outline Api.cs --references
                      dotnet ide definition Api.Run --context 2 --json
                      dotnet ide hover Api.cs:12:9 --overloads
                      dotnet ide rename Api.Run Execute

                    Use --project with a trusted .csproj, .sln or .slnx. Use --help on any command.
                    """;
        foreach (var line in message.TrimEnd().Split('\n'))
        {
            var first = line.TrimStart().Split(' ')[0];
            if (line.StartsWith("Usage:"))
            {
                Write("Usage: ", Color.Aqua, true);
                Write("dotnet ide " + line[6..].TrimStart());
            }
            else if (line.EndsWith(':'))
                Write(line, Color.Aqua, true);
            else if (line.StartsWith("  ") && first.Length > 0)
            {
                var end = line.IndexOf(first, StringComparison.Ordinal) + first.Length;
                Write(line[..end], Color.Green);
                Write(line[end..]);
            }
            else
                Write(line);
            Console.WriteLine();
        }
    }

    internal static string ReferenceCount(int? count) =>
        count is null ? "" : $"  // {count} reference{(count == 1 ? "" : "s")}";

    public static void Results(IEnumerable<Hit> results, View view)
    {
        string? path = null;
        var count = 0;
        foreach (var hit in results)
        {
            if (hit.Path != path)
            {
                if (path != null)
                    Console.WriteLine();
                path = hit.Path;
                Write(path + "\n", Color.Aqua, true);
            }
            count++;
            if (view == View.Outline)
            {
                SourceSnippet.Outline(hit);
                continue;
            }

            var color = hit.Kind switch
            {
                "Error" => Color.Red,
                "Warning" => Color.Yellow,
                "NamedType" or "Interface" or "Base" or "Derived" => Color.Aqua,
                "Method" or "Rename" => Color.Green,
                _ => Color.Fuchsia,
            };
            if (view != View.References)
            {
                if (view == View.List)
                    Write($"{hit.Line, 4}:{hit.Column, -3} ", Color.Grey);
                else
                    Write("  ");
                var label = hit.Kind switch
                {
                    "NamedType" => "Type",
                    _ => hit.Kind,
                };
                Write((view == View.List ? label.PadRight(10) : label) + "  ", color, true);
                Write(hit.Detail);
                if (hit.References is not null)
                    Write(
                        ReferenceCount(hit.References),
                        hit.References == 0 ? Color.Yellow : Color.Grey
                    );
                Console.WriteLine();
            }
            if (view is View.Source or View.Diagnostics or View.References)
                SourceSnippet.Show(hit, color);
            if (!string.IsNullOrWhiteSpace(hit.Documentation))
                Documentation(hit.Documentation);
        }
        if (count == 0)
            Write(view == View.Diagnostics ? "No diagnostics.\n" : "No matches.\n", Color.Grey);
        else if (view == View.References)
            Write($"\n{count} reference{(count == 1 ? "" : "s")}.\n", Color.Aqua);
    }

    static void Documentation(string xml)
    {
        try
        {
            var root = XElement.Parse("<doc>" + xml + "</doc>");
            var sections = root.Descendants()
                .Where(e => e.Name.LocalName is "summary" or "param" or "returns" or "remarks")
                .ToArray();
            if (sections.Length == 0 && !string.IsNullOrWhiteSpace(root.Value))
                Write("  " + root.Value.Trim() + "\n");
            foreach (var item in sections)
            {
                foreach (
                    var link in item.Descendants()
                        .Where(x => x.Name.LocalName is "see" or "paramref")
                        .ToList()
                )
                    link.ReplaceWith(
                        link.Attribute("cref")?.Value ?? link.Attribute("name")?.Value ?? link.Value
                    );
                var title = item.Attribute("name")?.Value ?? item.Name.LocalName;
                Write("  " + title + "  ", Color.Grey);
                Write(
                    string.Join(
                        " ",
                        item.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                    ) + "\n"
                );
            }
        }
        catch (System.Xml.XmlException)
        {
            Write(xml + "\n");
        }
    }
}
