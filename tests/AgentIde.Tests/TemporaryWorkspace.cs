using System.Diagnostics;

namespace AgentIde.Tests;

sealed class TemporaryWorkspace : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory().FullName;

    public TemporaryWorkspace()
    {
        File.WriteAllText(
            Path.Combine(Root, "Api.cs"),
            """
            public class Api {
              public static int F(int x) => x;
              public static int F(string x) => 0;
              public static int F(double x) => 0;
            }
            """
        );
        File.WriteAllText(
            Path.Combine(Root, "Worker.cs"),
            """
            public interface IWorker { void Work(); }
            public class Worker : IWorker {
                public void Work() {}
                /// <summary>Schedule work</summary>
                public void Start() => Work();
            }
            """
        );
        File.WriteAllText(
            Path.Combine(Root, "Use.cs"),
            "class Use { int x = Api.F(1) + Api.F(\"a\"); }"
        );
        File.WriteAllText(Path.Combine(Root, "Error.cs"), "class Error : Missing {}");
    }

    public async Task<(int Code, string Output, string Error)> Run(params string[] args)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "dotnet-ide.dll"));
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await output, await error);
    }

    public void Dispose() => Directory.Delete(Root, true);
}
