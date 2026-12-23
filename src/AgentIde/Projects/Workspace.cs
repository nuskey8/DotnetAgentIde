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
        info.Environment["DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER"] = "1";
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

    public static CSharpCompilation Load(string? project, bool parseDocumentation = false)
    {
        var docMode = parseDocumentation ? DocumentationMode.Parse : DocumentationMode.None;
        if (project == null)
            return LoadLooseFiles(docMode);

        var projects = ProjectGraph.Paths(project);
        var specs = new ProjectSpec[projects.Length];
        if (projects.Length == 1)
        {
            specs[0] = LoadProjectSpec(projects[0]);
        }
        else
        {
            Parallel.For(0, projects.Length, i => specs[i] = LoadProjectSpec(projects[i]));
        }

        return BuildCompilation(specs, docMode);
    }

    static CSharpCompilation LoadLooseFiles(DocumentationMode docMode)
    {
        var files = Sources(Environment.CurrentDirectory).ToArray();
        var references = LoadRuntimeReferences();
        var options = CSharpParseOptions.Default.WithDocumentationMode(docMode);
        var trees = ParseFiles(files.Select(path => (path, options)).ToArray());
        var executable = trees.Any(t =>
            t.GetCompilationUnitRoot().Members.Any(m => m.IsKind(SyntaxKind.GlobalStatement))
        );
        return CSharpCompilation.Create(
            "Workspace",
            trees,
            CreateMetadataReferences(references),
            new CSharpCompilationOptions(
                executable ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Disable
            )
        );
    }

    static string[] LoadRuntimeReferences()
    {
        if (ProjectCache.TryLoadRuntimeReferences() is { } cached)
            return cached;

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
        var refDir = Directory.Exists(pack) ? pack : directory;
        var references = Directory.EnumerateFiles(refDir, "*.dll").ToArray();
        ProjectCache.SaveRuntimeReferences(refDir, references);
        return references;
    }

    static ProjectSpec LoadProjectSpec(string project)
    {
        if (
            !File.Exists(project)
            || !project.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
        )
            throw new ArgumentException("Expected an existing .csproj");

        var fullPath = Path.GetFullPath(project);
        if (ProjectCache.TryLoadProject(fullPath) is { } cached)
            return cached;

        var json = Dotnet(
            "msbuild",
            fullPath,
            "-nologo",
            "-v:q",
            "-t:ResolveReferences",
            "-p:BuildProjectReferences=false",
            "-getItem:Compile,ReferencePath,Using",
            "-getProperty:DefineConstants,Nullable,OutputType,AssemblyName,BaseIntermediateOutputPath,ProjectAssetsFile,MSBuildAllProjects"
        );
        using var document = JsonDocument.Parse(json);
        var items = document.RootElement.GetProperty("Items");
        string[] Paths(string key) =>
            items
                .GetProperty(key)
                .EnumerateArray()
                .Select(i => i.GetProperty("FullPath").GetString()!)
                .ToArray();

        var compileFiles = Paths("Compile");
        var referencePaths = Paths("ReferencePath");
        var properties = document.RootElement.GetProperty("Properties");
        var assembly = properties.GetProperty("AssemblyName").GetString()!;
        var executable =
            properties.GetProperty("OutputType").GetString()?.ToLowerInvariant()
            is "exe"
                or "winexe";
        Enum.TryParse(
            properties.GetProperty("Nullable").GetString(),
            true,
            out NullableContextOptions nullable
        );
        var symbols = properties
            .GetProperty("DefineConstants")
            .GetString()!
            .Split(';', StringSplitOptions.RemoveEmptyEntries);
        var usings = items
            .GetProperty("Using")
            .EnumerateArray()
            .Select(i => i.GetProperty("Identity").GetString()!)
            .ToArray();

        var spec = new ProjectSpec(
            fullPath,
            assembly,
            executable,
            nullable,
            symbols,
            usings,
            compileFiles,
            referencePaths
        );

        var baseIntermediate = properties.GetProperty("BaseIntermediateOutputPath").GetString();
        var assetsFile = properties.GetProperty("ProjectAssetsFile").GetString();
        var allProjects =
            properties
                .GetProperty("MSBuildAllProjects")
                .GetString()
                ?.Split(';', StringSplitOptions.RemoveEmptyEntries)
            ?? [];
        var inputs = string.IsNullOrWhiteSpace(assetsFile)
            ? allProjects
            : [.. allProjects, assetsFile];
        ProjectCache.SaveProject(spec, baseIntermediate, inputs);

        return spec;
    }

    static CSharpCompilation BuildCompilation(ProjectSpec[] specs, DocumentationMode docMode)
    {
        if (specs.Length == 1)
        {
            var spec = specs[0];
            var options = CSharpParseOptions
                .Default.WithDocumentationMode(docMode)
                .WithPreprocessorSymbols(spec.PreprocessorSymbols);
            var trees = ParseFiles(spec.CompileFiles.Select(f => (f, options)).ToArray());
            if (spec.Usings.Length > 0)
            {
                var imports = string.Join("\n", spec.Usings.Select(u => $"global using {u};"));
                trees.Add(CSharpSyntaxTree.ParseText(imports, options));
            }
            return CSharpCompilation.Create(
                spec.AssemblyName,
                trees,
                CreateMetadataReferences(spec.ReferencePaths),
                new CSharpCompilationOptions(
                    spec.Executable
                        ? OutputKind.ConsoleApplication
                        : OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: spec.Nullable
                )
            );
        }

        // A solution-wide source view keeps cross-project symbols comparable.
        var assemblies = specs
            .Select(p => p.AssemblyName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var referencePaths = specs
            .SelectMany(p => p.ReferencePaths)
            .Where(r => !assemblies.Contains(Path.GetFileNameWithoutExtension(r)))
            .DistinctBy(r => Path.GetFileName(r), StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var fileEntries = specs
            .SelectMany(spec =>
            {
                var options = CSharpParseOptions
                    .Default.WithDocumentationMode(docMode)
                    .WithPreprocessorSymbols(spec.PreprocessorSymbols);
                return spec.CompileFiles.Select(path => (path, options));
            })
            .DistinctBy(entry => entry.path, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var solutionTrees = ParseFiles(fileEntries);
        var seenImports = new HashSet<string>(StringComparer.Ordinal);
        foreach (var spec in specs)
        {
            if (spec.Usings.Length == 0)
                continue;
            var imports = string.Join("\n", spec.Usings.Select(u => $"global using {u};"));
            if (seenImports.Add(imports))
            {
                var options = CSharpParseOptions
                    .Default.WithDocumentationMode(docMode)
                    .WithPreprocessorSymbols(spec.PreprocessorSymbols);
                solutionTrees.Add(CSharpSyntaxTree.ParseText(imports, options));
            }
        }

        return CSharpCompilation.Create(
            "Solution",
            solutionTrees,
            CreateMetadataReferences(referencePaths),
            new CSharpCompilationOptions(
                specs[0].Executable
                    ? OutputKind.ConsoleApplication
                    : OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: specs[0].Nullable
            )
        );
    }

    static List<SyntaxTree> ParseFiles((string Path, CSharpParseOptions Options)[] files)
    {
        if (files.Length <= 4)
        {
            var list = new List<SyntaxTree>(files.Length + 1);
            foreach (var (path, options) in files)
                list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(path), options, path));
            return list;
        }

        var parsed = new SyntaxTree[files.Length];
        Parallel.For(
            0,
            files.Length,
            i =>
            {
                var (path, options) = files[i];
                parsed[i] = CSharpSyntaxTree.ParseText(File.ReadAllText(path), options, path);
            }
        );
        return [.. parsed];
    }

    static MetadataReference[] CreateMetadataReferences(string[] paths)
    {
        var existing = paths.Where(File.Exists).ToArray();
        if (existing.Length <= 8)
            return existing.Select(path => MetadataReference.CreateFromFile(path)).ToArray();

        var result = new MetadataReference[existing.Length];
        Parallel.For(
            0,
            existing.Length,
            i => result[i] = MetadataReference.CreateFromFile(existing[i])
        );
        return result;
    }
}
