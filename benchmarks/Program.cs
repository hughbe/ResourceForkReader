using BenchmarkDotNet.Running;
using ResourceForkReader.Benchmarks;

BenchmarkSwitcher.FromAssembly(typeof(ResourceForkBenchmarks).Assembly).Run(args);
