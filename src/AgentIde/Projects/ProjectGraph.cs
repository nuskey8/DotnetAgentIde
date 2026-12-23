using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace AgentIde.Projects;

internal static partial class ProjectGraph
{
    [GeneratedRegex(
        @"^Project\(""[^""]+""\)\s*=\s*""[^""]+"",\s*""([^""]+\.csproj)""",
        RegexOptions.IgnoreCase | RegexOptions.Multiline
    )]
    private static partial Regex SlnProjectPattern();

    public static string[] Paths(string project)
    {
        var path = Path.GetFullPath(project);
        if (!File.Exists(path))
            throw new ArgumentException($"Not found: {project}");
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension == ".csproj")
            return [path];
        if (extension is not (".sln" or ".slnx"))
            throw new ArgumentException("Expected a .csproj, .sln or .slnx");

        var directory = Path.GetDirectoryName(path)!;
        var paths = extension == ".slnx" ? ParseSlnx(path, directory) : ParseSln(path, directory);
        if (paths.Length == 0)
            throw new ArgumentException("No C# projects in solution");
        return paths;
    }

    static string[] ParseSlnx(string path, string directory)
    {
        var document = XDocument.Load(path);
        return document
            .Descendants("Project")
            .Select(element => element.Attribute("Path")?.Value)
            .Where(value =>
                value != null && value.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
            )
            .Select(value => Path.GetFullPath(value!.Replace('\\', '/'), directory))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    static string[] ParseSln(string path, string directory)
    {
        var content = File.ReadAllText(path);
        return SlnProjectPattern()
            .Matches(content)
            .Select(match => match.Groups[1].Value)
            .Select(value => Path.GetFullPath(value.Replace('\\', '/'), directory))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
