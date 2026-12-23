using System.Text.Json;
using AgentIde.Projects;
using Microsoft.CodeAnalysis;

namespace AgentIde.Tests;

public class CacheTests
{
    static string RepoRoot()
    {
        for (var current = AppContext.BaseDirectory; !string.IsNullOrEmpty(current); )
        {
            if (File.Exists(Path.Combine(current, "DotnetAgentIde.slnx")))
                return current;
            var parent = Path.GetDirectoryName(current);
            if (parent == current)
                break;
            current = parent;
        }
        throw new InvalidOperationException("Repository root not found");
    }

    [Test]
    public async Task SolutionUsesArtifactsObjCacheAndStaysAccurate()
    {
        var root = RepoRoot();
        var agentProj = Path.Combine(root, "src", "AgentIde", "AgentIde.csproj");
        var testProj = Path.Combine(root, "tests", "AgentIde.Tests", "AgentIde.Tests.csproj");
        var agentCache = Path.Combine(
            root,
            "artifacts",
            "obj",
            "AgentIde",
            "dotnet-ide.cache.json"
        );
        var testCache = Path.Combine(
            root,
            "artifacts",
            "obj",
            "AgentIde.Tests",
            "dotnet-ide.cache.json"
        );
        if (File.Exists(agentCache))
            File.Delete(agentCache);
        if (File.Exists(testCache))
            File.Delete(testCache);

        using var workspace = new TemporaryWorkspace();
        // Limit to restored projects so running only AgentIde.Tests does not fail on optional projects.
        var slnx = Path.Combine(workspace.Root, "Test.slnx");
        File.WriteAllText(
            slnx,
            $"""
            <Solution>
              <Project Path="{agentProj}" />
              <Project Path="{testProj}" />
            </Solution>
            """
        );
        var first = await workspace.Run(
            "definition",
            "ProjectGraph.Paths",
            "--project",
            slnx,
            "--json"
        );
        await Assert.That(first.Error).IsEmpty();
        await Assert.That(first.Code).IsEqualTo(0);
        await Assert.That(File.Exists(agentCache)).IsTrue();
        await Assert.That(File.Exists(testCache)).IsTrue();

        var cacheTimestamp = File.GetLastWriteTimeUtc(agentCache);

        // Second run should hit the disk cache without rewriting it.
        var second = await workspace.Run(
            "references",
            "ProjectGraph.Paths",
            "--project",
            slnx,
            "--json"
        );
        await Assert.That(second.Error).IsEmpty();
        await Assert.That(second.Code).IsEqualTo(0);
        await Assert.That(File.GetLastWriteTimeUtc(agentCache)).IsEqualTo(cacheTimestamp);

        using var json = JsonDocument.Parse(second.Output);
        await Assert.That(json.RootElement.GetArrayLength()).IsGreaterThan(0);
    }

    [Test]
    public async Task ProjectCacheInvalidatesOnSourceAdditionAndProjectEdit()
    {
        using var workspace = new TemporaryWorkspace();
        var csproj = Path.Combine(workspace.Root, "Demo.csproj");
        var apiFile = Path.Combine(workspace.Root, "Api.cs");
        File.WriteAllText(csproj, "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        var spec = new ProjectSpec(
            csproj,
            "Demo",
            false,
            NullableContextOptions.Enable,
            ["DEBUG"],
            ["System"],
            [apiFile],
            []
        );

        // MSBuild reports BaseIntermediateOutputPath with trailing backslash even on Unix.
        ProjectCache.SaveProject(spec, "obj\\", [csproj]);
        var cachePath = Path.Combine(workspace.Root, "obj", "dotnet-ide.cache.json");
        await Assert.That(File.Exists(cachePath)).IsTrue();

        // Unchanged workspace hits cache.
        var loaded = ProjectCache.TryLoadProject(csproj);
        await Assert.That(loaded).IsNotNull();
        await Assert.That(loaded!.AssemblyName).IsEqualTo("Demo");

        // Adding a new .cs file updates the project directory mtime and invalidates cache.
        await Task.Delay(50);
        File.WriteAllText(Path.Combine(workspace.Root, "Added.cs"), "class Added {}");
        await Assert.That(ProjectCache.TryLoadProject(csproj)).IsNull();

        // Re-save and verify modifying .csproj invalidates cache.
        ProjectCache.SaveProject(spec, "obj\\", [csproj]);
        await Assert.That(ProjectCache.TryLoadProject(csproj)).IsNotNull();

        await Task.Delay(50);
        File.WriteAllText(csproj, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup /></Project>");
        await Assert.That(ProjectCache.TryLoadProject(csproj)).IsNull();
    }

    [Test]
    public async Task ParsesSlnAndSlnxWithoutSpawningDotnet()
    {
        using var workspace = new TemporaryWorkspace();
        var projA = Path.Combine(workspace.Root, "src", "A", "A.csproj");
        var projB = Path.Combine(workspace.Root, "src", "B", "B.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(projA)!);
        Directory.CreateDirectory(Path.GetDirectoryName(projB)!);
        File.WriteAllText(projA, "<Project />");
        File.WriteAllText(projB, "<Project />");

        var sln = Path.Combine(workspace.Root, "Test.sln");
        File.WriteAllText(
            sln,
            """
            Microsoft Visual Studio Solution File, Format Version 12.00
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "A", "src\A\A.csproj", "{11111111-1111-1111-1111-111111111111}"
            EndProject
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "B", "src/B/B.csproj", "{22222222-2222-2222-2222-222222222222}"
            EndProject
            """
        );

        var slnx = Path.Combine(workspace.Root, "Test.slnx");
        File.WriteAllText(
            slnx,
            """
            <Solution>
              <Folder Name="/src/">
                <Project Path="src/A/A.csproj" />
                <Project Path="src\B\B.csproj" />
              </Folder>
            </Solution>
            """
        );

        var fromSln = ProjectGraph.Paths(sln);
        var fromSlnx = ProjectGraph.Paths(slnx);
        await Assert.That(fromSln).IsEquivalentTo([projA, projB]);
        await Assert.That(fromSlnx).IsEquivalentTo([projA, projB]);
    }
}
