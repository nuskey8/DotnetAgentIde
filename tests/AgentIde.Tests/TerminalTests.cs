namespace AgentIde.Tests;

public class TerminalTests
{
    [Test]
    [Arguments("outline Api.cs --references", "// 1 reference")]
    [Arguments("outline Api.cs", "public static int F(int x)")]
    [Arguments("definition Api.F(int) --context 1", ">   2 |")]
    [Arguments("references Api.F(int)", "1 reference.")]
    [Arguments("diagnostics Error.cs", "CS0246")]
    [Arguments("hover Worker.Start", "summary  Schedule work")]
    [Arguments("symbols NothingMatches", "No matches.")]
    [Arguments("--help", "Usage: dotnet ide")]
    public async Task RedirectedTextIsPlain(string command, string expected)
    {
        using var directory = new TemporaryWorkspace();
        var result = await directory.Run(command.Split(' '));
        await Assert.That(result.Code).IsEqualTo(0);
        await Assert.That(result.Output).Contains(expected);
        await Assert.That(result.Output).DoesNotContain("\u001b");
    }

    [Test]
    public async Task WideCharactersAndTabsUseDisplayColumns()
    {
        using var directory = new TemporaryWorkspace();
        File.WriteAllText(Path.Combine(directory.Root, "Wide.cs"), "class 猫 {\tint 数値; }");
        var result = await directory.Run("hover", "猫.数値");
        await Assert.That(result.Code).IsEqualTo(0);
        await Assert.That(result.Output).Contains("| " + new string(' ', 18) + "^^^^");
    }
}
