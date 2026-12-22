namespace AgentIde.Projects;

internal static class ProjectGraph
{
    public static string[] Paths(string project)
    {
        var path = Path.GetFullPath(project);
        if (!File.Exists(path))
            throw new ArgumentException($"Not found: {project}");
        if (Path.GetExtension(path).Equals(".csproj", StringComparison.OrdinalIgnoreCase))
            return [path];
        if (Path.GetExtension(path).ToLowerInvariant() is not (".sln" or ".slnx"))
            throw new ArgumentException("Expected a .csproj, .sln or .slnx");
        var paths = Workspace
            .Dotnet("sln", path, "list")
            .Split('\n', StringSplitOptions.TrimEntries)
            .Where(line => line.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .Select(line => Path.GetFullPath(line.Replace('\\', '/'), Path.GetDirectoryName(path)!))
            .ToArray();
        if (paths.Length == 0)
            throw new ArgumentException("No C# projects in solution");
        return paths;
    }
}
