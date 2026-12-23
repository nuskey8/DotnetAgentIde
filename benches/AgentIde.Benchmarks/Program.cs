using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Running;

var config = DefaultConfig.Instance.WithArtifactsPath(
    Path.Combine(Environment.CurrentDirectory, "artifacts", "benchmarks")
);
BenchmarkSwitcher
    .FromAssembly(typeof(AgentIde.Benchmarks.LoadBenchmarks).Assembly)
    .Run(args, config);
