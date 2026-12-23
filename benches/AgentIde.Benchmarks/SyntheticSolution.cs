using System.Diagnostics;
using System.Text;

namespace AgentIde.Benchmarks;

/// <summary>
/// Generates a large multi-project C# solution on disk for benchmarking
/// Workspace loading, disk caching, and semantic queries.
/// </summary>
internal sealed class SyntheticSolution : IDisposable
{
    public string Root { get; }
    public string SolutionPath { get; }
    public string TargetFilePath { get; }
    public string[] CachePaths { get; }

    public SyntheticSolution(int moduleCount = 4, int filesPerModule = 120)
    {
        Root = Path.Combine(
            Path.GetTempPath(),
            "dotnet-ide-bench",
            $"{moduleCount}x{filesPerModule}-{Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(Root);

        // Keep restore completely offline and deterministic.
        File.WriteAllText(
            Path.Combine(Root, "nuget.config"),
            """
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <clear />
              </packageSources>
            </configuration>
            """
        );

        var projectRelPaths = new List<string>();
        var cachePaths = new List<string>();

        // 1. Core project with shared interfaces, base classes, and a hot target symbol.
        var coreDir = Path.Combine(Root, "src", "Core");
        Directory.CreateDirectory(coreDir);
        var coreProj = Path.Combine(coreDir, "Core.csproj");
        File.WriteAllText(
            coreProj,
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
                <Nullable>enable</Nullable>
              </PropertyGroup>
            </Project>
            """
        );
        projectRelPaths.Add("src/Core/Core.csproj");
        cachePaths.Add(Path.Combine(coreDir, "obj", "dotnet-ide.cache.json"));

        File.WriteAllText(
            Path.Combine(coreDir, "Contracts.cs"),
            """
            namespace Synthetic.Core;

            /// <summary>Common contract implemented by selected services across modules.</summary>
            public interface IServiceBase
            {
                /// <summary>Execute service work for the given request ID.</summary>
                int Run(int requestId);
            }

            /// <summary>Base handler with overridable processing logic.</summary>
            public abstract class HandlerBase
            {
                public virtual string Handle(string payload) => payload;
                public int Compute(int value) => value * 2;
            }

            /// <summary>Shared utility with overloaded methods referenced selectively.</summary>
            public sealed class TargetService
            {
                /// <summary>Hot overload referenced in a small subset of files.</summary>
                public static int HotMethod(int id) => id + 42;

                /// <summary>Alternative string overload.</summary>
                public static string HotMethod(string key) => $"key:{key}";

                /// <summary>Unused overload for overload resolution tests.</summary>
                public static double HotMethod(double ratio) => ratio * 1.5;
            }
            """
        );

        // Add extra utility files to Core.
        for (int i = 0; i < 20; i++)
        {
            File.WriteAllText(
                Path.Combine(coreDir, $"CoreModel{i:D3}.cs"),
                GenerateModelFile("Synthetic.Core", $"CoreModel{i:D3}", i)
            );
        }

        TargetFilePath = Path.Combine(coreDir, "Contracts.cs");

        // 2. Domain module projects referencing Core.
        for (int m = 0; m < moduleCount; m++)
        {
            var moduleName = $"Module{m:D2}";
            var moduleDir = Path.Combine(Root, "src", moduleName);
            Directory.CreateDirectory(moduleDir);
            var moduleProj = Path.Combine(moduleDir, $"{moduleName}.csproj");
            File.WriteAllText(
                moduleProj,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <Nullable>enable</Nullable>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="../Core/Core.csproj" />
                  </ItemGroup>
                </Project>
                """
            );
            projectRelPaths.Add($"src/{moduleName}/{moduleName}.csproj");
            cachePaths.Add(Path.Combine(moduleDir, "obj", "dotnet-ide.cache.json"));

            for (int f = 0; f < filesPerModule; f++)
            {
                var subDir = Path.Combine(moduleDir, $"Area{f / 20:D2}");
                Directory.CreateDirectory(subDir);
                var filePath = Path.Combine(subDir, $"Component{m:D2}_{f:D3}.cs");
                var implementsInterface = f % 25 == 0;
                var overridesHandler = f % 30 == 0;
                var referencesHotTarget = f % 40 == 0;
                File.WriteAllText(
                    filePath,
                    GenerateModuleFile(
                        $"Synthetic.{moduleName}.Area{f / 20:D2}",
                        $"Component{m:D2}_{f:D3}",
                        m,
                        f,
                        implementsInterface,
                        overridesHandler,
                        referencesHotTarget
                    )
                );
            }
        }

        // 3. Solution file (.slnx)
        SolutionPath = Path.Combine(Root, "Synthetic.slnx");
        var slnx = new StringBuilder();
        slnx.AppendLine("<Solution>");
        foreach (var rel in projectRelPaths)
            slnx.AppendLine($"  <Project Path=\"{rel}\" />");
        slnx.AppendLine("</Solution>");
        File.WriteAllText(SolutionPath, slnx.ToString());
        CachePaths = [.. cachePaths];

        Restore(SolutionPath);
    }

    public void ClearCaches()
    {
        foreach (var path in CachePaths)
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    static void Restore(string solutionPath)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Path.GetDirectoryName(solutionPath)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.Environment["DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER"] = "1";
        info.ArgumentList.Add("restore");
        info.ArgumentList.Add(solutionPath);
        info.ArgumentList.Add("-m:1");
        info.ArgumentList.Add("-p:RestoreDisableParallel=true");
        info.ArgumentList.Add("--nologo");
        info.ArgumentList.Add("-v:q");

        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Failed to restore synthetic solution (exit {process.ExitCode}): {stdout}\n{stderr}"
            );
        }
    }

    static string GenerateModelFile(string ns, string typeName, int index) =>
        $$"""
            namespace {{ns}};

            /// <summary>Generated core model {{index}}.</summary>
            public sealed record {{typeName}}(int Id, string Name, DateTimeOffset CreatedAt)
            {
                public string Summary() => $"{Id}:{Name}";
                public bool IsValid() => Id >= 0 && !string.IsNullOrWhiteSpace(Name);
                public {{typeName}} Rename(string next) => this with { Name = next };
            }
            """;

    static string GenerateModuleFile(
        string ns,
        string typeName,
        int moduleIndex,
        int fileIndex,
        bool implementsInterface,
        bool overridesHandler,
        bool referencesHotTarget
    )
    {
        var sb = new StringBuilder();
        sb.AppendLine("using Synthetic.Core;");
        sb.AppendLine();
        sb.AppendLine($"namespace {ns};");
        sb.AppendLine();
        sb.AppendLine($"/// <summary>Generated component {moduleIndex}-{fileIndex}.</summary>");
        sb.AppendLine($"public sealed class {typeName}");
        sb.AppendLine("{");
        sb.AppendLine($"    private readonly int _seed = {moduleIndex * 1000 + fileIndex};");
        sb.AppendLine($"    public string Tag => \"{typeName}\";");
        sb.AppendLine();
        sb.AppendLine($"    public int Process(int input)");
        sb.AppendLine("    {");
        sb.AppendLine("        var total = _seed + input;");
        if (referencesHotTarget)
        {
            sb.AppendLine("        total += TargetService.HotMethod(input);");
            sb.AppendLine("        var label = TargetService.HotMethod(Tag);");
            sb.AppendLine("        total += label.Length;");
        }
        sb.AppendLine("        return total;");
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("    public int Process(string text) => text.Length + _seed;");
        sb.AppendLine(
            "    public CoreModel000 CreateModel(string name) => new(_seed, name, DateTimeOffset.UtcNow);"
        );
        sb.AppendLine("}");

        if (implementsInterface)
        {
            sb.AppendLine();
            sb.AppendLine($"public sealed class {typeName}Service : IServiceBase");
            sb.AppendLine("{");
            sb.AppendLine($"    public int Run(int requestId) => requestId + {fileIndex};");
            sb.AppendLine("}");
        }

        if (overridesHandler)
        {
            sb.AppendLine();
            sb.AppendLine($"public sealed class {typeName}Handler : HandlerBase");
            sb.AppendLine("{");
            sb.AppendLine(
                $"    public override string Handle(string payload) => $\"{typeName}:{{payload}}\";"
            );
            sb.AppendLine("}");
        }

        return sb.ToString();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }
}
