using System.Text.Json;

namespace AgentIde.Tests;

public class EditorTests
{
    [Test]
    [Arguments("hover Api.F --overloads", 3, "Api.F(")]
    [Arguments("hover Use.cs:1:27 --overloads", 3, "Api.F(")]
    [Arguments("hover Use.cs:1:27", 1, "int")]
    [Arguments("symbols Api.F --offset 1 --limit 1", 1, "Api.F(string)")]
    public async Task Query(string command, int count, string detail)
    {
        using var directory = new TemporaryWorkspace();
        var (code, output, error) = await directory.Run([.. command.Split(' '), "--json"]);
        await Assert.That(error).IsEmpty();
        await Assert.That(code).IsEqualTo(0);
        using var json = JsonDocument.Parse(output);
        await Assert.That(json.RootElement.GetArrayLength()).IsEqualTo(count);
        await Assert.That(json.RootElement[0].GetProperty("detail").GetString()).Contains(detail);
    }

    [Test]
    public async Task RenameOnlySelectedOverload()
    {
        using var directory = new TemporaryWorkspace();
        var path = Path.Combine(directory.Root, "Use.cs");
        var original = File.ReadAllText(path);
        var preview = await directory.Run("rename", "Api.F(int)", "ConvertValue", "--json");
        await Assert.That(preview.Code).IsEqualTo(0);
        await Assert.That(File.ReadAllText(path)).IsEqualTo(original);
        using var edits = JsonDocument.Parse(preview.Output);
        await Assert.That(edits.RootElement.GetArrayLength()).IsEqualTo(2);
        var applied = await directory.Run("rename", "Api.F(int)", "ConvertValue", "--apply");
        await Assert.That(applied.Error).IsEmpty();
        await Assert.That(applied.Code).IsEqualTo(0);
        await Assert
            .That(File.ReadAllText(path))
            .IsEqualTo(original.Replace("Api.F(1)", "Api.ConvertValue(1)"));
        await Assert
            .That(File.ReadAllText(Path.Combine(directory.Root, "Api.cs")))
            .Contains("ConvertValue(int x)");
    }

    [Test]
    [Arguments("Worker.Start", "Work")]
    [Arguments("Worker.Work", "NewWork")]
    [Arguments("Worker.Start", "class")]
    public async Task RejectUnsafeRename(string symbol, string name)
    {
        using var directory = new TemporaryWorkspace();
        var path = Path.Combine(directory.Root, "Worker.cs");
        var before = File.ReadAllText(path);
        var result = await directory.Run("rename", symbol, name, "--apply");
        await Assert.That(result.Code).IsEqualTo(1);
        await Assert.That(File.ReadAllText(path)).IsEqualTo(before);
    }

    [Test]
    public async Task DefinitionIncludesClippedContext()
    {
        using var directory = new TemporaryWorkspace();
        var result = await directory.Run("definition", "Api.F(int)", "--context", "1", "--json");
        await Assert.That(result.Code).IsEqualTo(0);
        using var json = JsonDocument.Parse(result.Output);
        var lines = json.RootElement[0].GetProperty("context").GetString()!.Split('\n');
        await Assert.That(lines.Length).IsEqualTo(3);
        await Assert.That(lines[0]).Contains("1 | public class Api");
    }

    [Test]
    public async Task RenameLocalPreservesEncodingAndTrivia()
    {
        using var directory = new TemporaryWorkspace();
        var path = Path.Combine(directory.Root, "Local.cs");
        var source = "class Local { int M() { int item = 1; return item; } } // item\r\n";
        File.WriteAllText(path, source, System.Text.Encoding.UTF8);
        var column = source.IndexOf("item", StringComparison.Ordinal) + 1;
        var result = await directory.Run("rename", $"Local.cs:1:{column}", "count", "--apply");
        await Assert.That(result.Error).IsEmpty();
        await Assert.That(result.Code).IsEqualTo(0);
        await Assert.That(File.ReadAllBytes(path)[0]).IsEqualTo((byte)0xef);
        await Assert
            .That(File.ReadAllText(path))
            .IsEqualTo("class Local { int M() { int count = 1; return count; } } // item\r\n");
    }
}
