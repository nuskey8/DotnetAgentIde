using System.Text.Json;

namespace AgentIde.Tests;

public class IdeTests
{
    [Test]
    [Arguments("definition", "Use.cs:1:25", "Api.cs", "Api.F(int)")]
    [Arguments("hover", "Use.cs:1:25", "Use.cs", "int Api.F(int)")]
    [Arguments("references", "Api.cs:2:21", "Use.cs", "Api.F(int)")]
    [Arguments("definition", "Api.F(int)", "Api.cs", "Api.F(int)")]
    [Arguments("references", "Api.F(string)", "Use.cs", "Api.F(string)")]
    [Arguments("hover", "Api.F(int)", "Api.cs", "int Api.F(int)")]
    [Arguments("implementations", "IWorker", "Worker.cs", "Worker")]
    [Arguments("implementations", "IWorker.Work", "Worker.cs", "Worker.Work()")]
    [Arguments("outline", "Use.cs", "Use.cs", "Use")]
    [Arguments("symbols", "api.f(int)", "Api.cs", "Api.F(int)")]
    [Arguments("diagnostics", "Error.cs", "Error.cs", "CS0246")]
    public async Task Query(string command, string arguments, string path, string detail)
    {
        using var directory = new TemporaryWorkspace();
        var (code, output, error) = await directory.Run([
            command,
            .. arguments.Split(' '),
            "--json",
        ]);
        await Assert.That(error).IsEmpty();
        await Assert.That(code).IsEqualTo(0);
        using var json = JsonDocument.Parse(output);
        var hits = json.RootElement;
        if (command != "outline")
            await Assert.That(hits.GetArrayLength()).IsEqualTo(1);
        await Assert.That(hits[0].GetProperty("path").GetString()).IsEqualTo(path);
        await Assert.That(hits[0].GetProperty("detail").GetString()).Contains(detail);
    }

    [Test]
    [Arguments("Demo.Parser.Parse(int,string)")]
    [Arguments("Parser.Parse(int, string)")]
    public async Task ResolveQualifiedSignature(string target)
    {
        using var directory = new TemporaryWorkspace();
        File.WriteAllText(
            Path.Combine(directory.Root, "Parser.cs"),
            "namespace Demo; class Parser { void Parse(int n, string s) {} void Parse(int n) {} }"
        );
        var result = await directory.Run("definition", target, "--json");
        await Assert.That(result.Code).IsEqualTo(0);
        using var json = JsonDocument.Parse(result.Output);
        await Assert
            .That(json.RootElement.EnumerateArray().Single().GetProperty("detail").GetString())
            .Contains("Demo.Parser.Parse(int, string)");
    }

    [Test]
    public async Task RejectInvalidPosition()
    {
        using var directory = new TemporaryWorkspace();
        var (code, _, error) = await directory.Run("hover", "Api.cs:0:1");
        await Assert.That(code).IsEqualTo(1);
        await Assert.That(error).Contains("out of range");
    }

    [Test]
    [Arguments("hover --json")]
    [Arguments("hover")]
    [Arguments("unknown")]
    [Arguments("symbols --json --jsonl")]
    [Arguments("hover --overloads")]
    [Arguments("definition Api.F")]
    [Arguments("hover Api Api.cs:1:7")]
    public async Task InvalidArgumentsKeepStdoutEmpty(string arguments)
    {
        using var directory = new TemporaryWorkspace();
        var (code, output, error) = await directory.Run(arguments.Split(' '));
        await Assert.That(code).IsEqualTo(1);
        await Assert.That(output).IsEmpty();
        await Assert.That(error).IsNotEmpty();
    }

    [Test]
    [Arguments("analyze")]
    [Arguments("outline Api.cs --references")]
    public async Task CountOverloadsSeparately(string command)
    {
        using var directory = new TemporaryWorkspace();
        var (code, output, _) = await directory.Run([.. command.Split(' '), "--json"]);
        await Assert.That(code).IsEqualTo(0);
        using var json = JsonDocument.Parse(output);
        var counts = json
            .RootElement.EnumerateArray()
            .ToDictionary(
                hit => hit.GetProperty("detail").GetString()!,
                hit => hit.GetProperty("references").GetInt32()
            );
        await Assert.That(counts["Api.F(int)"]).IsEqualTo(1);
        await Assert.That(counts["Api.F(string)"]).IsEqualTo(1);
        await Assert.That(counts["Api.F(double)"]).IsEqualTo(0);
        await Assert.That(counts.ContainsKey("Use")).IsFalse();
    }

    [Test]
    public async Task SearchDocumentation()
    {
        using var directory = new TemporaryWorkspace();
        var (code, output, _) = await directory.Run("doc", "*schedule*", "--json");
        await Assert.That(code).IsEqualTo(0);
        using var json = JsonDocument.Parse(output);
        var hit = json.RootElement.EnumerateArray().Single();
        await Assert.That(hit.GetProperty("documentation").GetString()).Contains("Schedule work");
    }

    [Test]
    public async Task StreamFilteredSymbols()
    {
        using var directory = new TemporaryWorkspace();
        var (code, output, _) = await directory.Run("symbols", "Api.F", "--jsonl");
        await Assert.That(code).IsEqualTo(0);
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        await Assert.That(lines.Length).IsEqualTo(3);
        foreach (var line in lines)
        {
            using var item = JsonDocument.Parse(line);
            await Assert
                .That(item.RootElement.GetProperty("detail").GetString())
                .Contains("Api.F(");
        }
        await Assert.That(File.Exists(Path.Combine(directory.Root, "symbols.jsonl"))).IsFalse();
    }

    [Test]
    public async Task ExportPreservesExistingFile()
    {
        using var directory = new TemporaryWorkspace();
        var path = Path.Combine(directory.Root, "symbols.jsonl");
        var first = await directory.Run("symbols", "--output", "symbols.jsonl");
        await Assert.That(first.Code).IsEqualTo(0);
        var lines = File.ReadAllLines(path);
        await Assert.That(lines.Length).IsGreaterThan(1);
        foreach (var line in lines)
        {
            using var hit = JsonDocument.Parse(line);
            await Assert.That(hit.RootElement.GetProperty("line").GetInt32()).IsGreaterThan(0);
        }
        File.WriteAllText(path, "keep");
        var second = await directory.Run("symbols", "--output", "symbols.jsonl");
        await Assert.That(second.Code).IsEqualTo(1);
        await Assert.That(File.ReadAllText(path)).IsEqualTo("keep");
    }
}
