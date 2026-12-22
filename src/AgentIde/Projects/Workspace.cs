using System.Diagnostics;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AgentIde.Projects;

internal static class Workspace
{
    internal static string Dotnet(params string[] args)
    {
        var info = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException(output.Trim());
        return output;
    }

    static IEnumerable<string> Sources(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*.cs"))
            yield return file;
        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            var name = Path.GetFileName(child);
            if (
                name is "bin" or "obj" or "artifacts" or "node_modules"
                || name.StartsWith('.')
                || File.GetAttributes(child).HasFlag(FileAttributes.ReparsePoint)
            )
                continue;
            foreach (var file in Sources(child))
                yield return file;
        }
    }

    public static CSharpCompilation Load(string? project)
    {
        if (project == null)
            return Compile(null);
        var projects = ProjectGraph.Paths(project);
        if (projects.Length == 1)
            return Compile(projects[0]);

        // A solution-wide source view keeps cross-project symbols comparable.
        var parts = projects.Select(Compile).ToArray();
        var assemblies = parts
            .Select(p => p.AssemblyName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var references = parts
            .SelectMany(p => p.References)
            .Where(r => !assemblies.Contains(Path.GetFileNameWithoutExtension(r.Display)))
            .DistinctBy(r => Path.GetFileName(r.Display), StringComparer.OrdinalIgnoreCase);
        var trees = parts
            .SelectMany(p => p.SyntaxTrees)
            .DistinctBy(t => t.FilePath.Length == 0 ? t.GetText().ToString() : t.FilePath);
        return CSharpCompilation.Create("Solution", trees, references, parts[0].Options);
    }

    static CSharpCompilation Compile(string? project)
    {
        var root = Environment.CurrentDirectory;
        var assembly = "Workspace";
        IEnumerable<string> files,
            references;
        var options = CSharpParseOptions.Default;
        string imports = "";
        var nullable = NullableContextOptions.Disable;
        bool? executable = null;
        if (project is null)
        {
            files = Sources(root);
            var runtime = Dotnet("--list-runtimes")
                .Split('\n')
                .Last(s => s.StartsWith("Microsoft.NETCore.App ", StringComparison.Ordinal))
                .Trim();
            var directory = Path.Combine(
                runtime[(runtime.IndexOf('[') + 1)..^1],
                runtime.Split(' ')[1]
            );
            var version = Version.Parse(runtime.Split(' ')[1].Split('-')[0]);
            var pack = Path.GetFullPath(
                Path.Combine(
                    directory,
                    "../../..",
                    "packs",
                    "Microsoft.NETCore.App.Ref",
                    runtime.Split(' ')[1],
                    "ref",
                    $"net{version.Major}.{version.Minor}"
                )
            );
            references = Directory.EnumerateFiles(
                Directory.Exists(pack) ? pack : directory,
                "*.dll"
            );
        }
        else
        {
            if (
                !File.Exists(project)
                || !project.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
            )
                throw new ArgumentException("Expected an existing .csproj");
            var json = Dotnet(
                "msbuild",
                Path.GetFullPath(project),
                "-nologo",
                "-v:q",
                "-t:ResolveReferences",
                "-p:BuildProjectReferences=false",
                "-getItem:Compile,ReferencePath,Using",
                "-getProperty:DefineConstants,Nullable,OutputType,AssemblyName"
            );
            using var document = JsonDocument.Parse(json);
            var items = document.RootElement.GetProperty("Items");
            string[] Paths(string key) =>
                items
                    .GetProperty(key)
                    .EnumerateArray()
                    .Select(i => i.GetProperty("FullPath").GetString()!)
                    .ToArray();
            files = Paths("Compile");
            references = Paths("ReferencePath");
            var properties = document.RootElement.GetProperty("Properties");
            assembly = properties.GetProperty("AssemblyName").GetString()!;
            executable =
                properties.GetProperty("OutputType").GetString()?.ToLowerInvariant()
                    is "exe"
                        or "winexe";
            Enum.TryParse(properties.GetProperty("Nullable").GetString(), true, out nullable);
            options = options.WithPreprocessorSymbols(
                properties
                    .GetProperty("DefineConstants")
                    .GetString()!
                    .Split(';', StringSplitOptions.RemoveEmptyEntries)
            );
            imports = string.Join(
                "\n",
                items
                    .GetProperty("Using")
                    .EnumerateArray()
                    .Select(i => $"global using {i.GetProperty("Identity").GetString()};")
            );
        }

        var trees = files
            .Select(path => CSharpSyntaxTree.ParseText(File.ReadAllText(path), options, path))
            .ToList();
        if (imports.Length > 0)
            trees.Add(CSharpSyntaxTree.ParseText(imports, options));
        executable ??= trees.Any(t =>
            t.GetCompilationUnitRoot().Members.Any(m => m.IsKind(SyntaxKind.GlobalStatement))
        );
        return CSharpCompilation.Create(
            assembly,
            trees,
            references.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(
                executable.Value
                    ? OutputKind.ConsoleApplication
                    : OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: nullable
            )
        );
    }
}
