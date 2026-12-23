using AgentIde.Analysis;
using AgentIde.Projects;
using BenchmarkDotNet.Attributes;

namespace AgentIde.Benchmarks;

[MemoryDiagnoser]
[SimpleJob(warmupCount: 1, iterationCount: 5, invocationCount: 1)]
public class LoadBenchmarks
{
    private SyntheticSolution _solution = null!;

    [Params(125)]
    public int FilesPerModule { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _solution = new SyntheticSolution(moduleCount: 4, filesPerModule: FilesPerModule);
        // Prime cache once so Cached benchmark starts warm.
        _ = Workspace.Load(_solution.SolutionPath);
    }

    [GlobalCleanup]
    public void Cleanup() => _solution.Dispose();

    [IterationSetup(Target = nameof(LoadSolution_Cold))]
    public void ClearCachesBeforeColdRun() => _solution.ClearCaches();

    [Benchmark(Baseline = true)]
    public int LoadSolution_Cold() => Workspace.Load(_solution.SolutionPath).SyntaxTrees.Length;

    [Benchmark]
    public int LoadSolution_Cached() => Workspace.Load(_solution.SolutionPath).SyntaxTrees.Length;

    [Benchmark]
    public int EndToEnd_Cached_References()
    {
        var index = new SymbolIndex(Workspace.Load(_solution.SolutionPath));
        return new Navigation(index).References("TargetService.HotMethod(int)", 0).Count();
    }

    [Benchmark]
    public int EndToEnd_Cached_Diagnostics_SingleFile()
    {
        var index = new SymbolIndex(Workspace.Load(_solution.SolutionPath));
        return new Search(index).Diagnostics(_solution.TargetFilePath).Count();
    }
}

[MemoryDiagnoser]
[SimpleJob(warmupCount: 2, iterationCount: 8, invocationCount: 1)]
public class QueryBenchmarks
{
    private SyntheticSolution _solution = null!;
    private SymbolIndex _index = null!;

    [Params(125)]
    public int FilesPerModule { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _solution = new SyntheticSolution(moduleCount: 4, filesPerModule: FilesPerModule);
        _index = new SymbolIndex(Workspace.Load(_solution.SolutionPath));
    }

    [GlobalCleanup]
    public void Cleanup() => _solution.Dispose();

    [Benchmark]
    public int Definition_ByName() =>
        new Navigation(_index).Definitions("TargetService.HotMethod(int)", 0).Count();

    [Benchmark]
    public int References_Filtered() =>
        new Navigation(_index).References("TargetService.HotMethod(int)", 0).Count();

    [Benchmark]
    public int Implementations_Interface() =>
        new Navigation(_index).Implementations("IServiceBase.Run").Count();

    [Benchmark]
    public int Implementations_Override() =>
        new Navigation(_index).Implementations("HandlerBase.Handle").Count();

    [Benchmark]
    public int Diagnostics_SingleFile() =>
        new Search(_index).Diagnostics(_solution.TargetFilePath).Count();

    [Benchmark]
    public int Symbols_Filtered() => new Search(_index).List(query: "HotMethod").Count();
}
