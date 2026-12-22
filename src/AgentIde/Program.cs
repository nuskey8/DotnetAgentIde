using AgentIde.Cli;
using ConsoleAppFramework;

ConsoleApp.LogError = Terminal.Error;
ConsoleApp.Log = Terminal.Help;

// ConsoleAppFramework also prints help when a required argument is missing.
if (args is [var verb] && !verb.StartsWith('-'))
{
    ConsoleApp.Log = _ =>
    {
        Terminal.Error($"Missing arguments. Run 'dotnet ide {verb} --help'.");
        Environment.ExitCode = 1;
    };
}

var app = ConsoleApp.Create();
app.Add<SearchCommands>();
app.Add<NavigationCommands>();
app.Add<EditorCommands>();
app.Add(
    "",
    ([Argument] string command) =>
    {
        Terminal.Error($"Unknown command: {command}");
        Environment.ExitCode = 1;
    }
);
app.Run(args);
