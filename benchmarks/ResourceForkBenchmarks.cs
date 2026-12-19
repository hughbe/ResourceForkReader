using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Order;
using ResourceForkReader;

namespace ResourceForkReader.Benchmarks;

[MemoryDiagnoser]
[Orderer(SummaryOrderPolicy.FastestToSlowest)]
public class ResourceForkBenchmarks
{
    private byte[] _smallFile = null!;   // Desktop.res (~1.8KB)
    private byte[] _mediumFile = null!;  // Microsoft Excel.res (~384KB)
    private byte[] _largeFile = null!;   // ResEdit.res (~655KB)

    [GlobalSetup]
    public void Setup()
    {
        _smallFile = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Samples", "Desktop.res"));
        _mediumFile = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Samples", "Microsoft Excel.res"));
        _largeFile = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Samples", "ResEdit.res"));
    }

    [Benchmark]
    public ResourceFork ReadSmallFork()
    {
        using var stream = new MemoryStream(_smallFile, writable: false);
        return new ResourceFork(stream);
    }

    [Benchmark]
    public ResourceFork ReadMediumFork()
    {
        using var stream = new MemoryStream(_mediumFile, writable: false);
        return new ResourceFork(stream);
    }

    [Benchmark]
    public ResourceFork ReadLargeFork()
    {
        using var stream = new MemoryStream(_largeFile, writable: false);
        return new ResourceFork(stream);
    }

    [Benchmark]
    public byte[] GetResourceData_Small()
    {
        using var stream = new MemoryStream(_smallFile, writable: false);
        var fork = new ResourceFork(stream);
        var firstEntry = fork.Map.Types.First().Value[0];
        return fork.GetResourceData(firstEntry);
    }

    [Benchmark]
    public int GetAllResourceData_Medium()
    {
        using var stream = new MemoryStream(_mediumFile, writable: false);
        var fork = new ResourceFork(stream);
        int total = 0;
        foreach (var (type, entries) in fork.Map.Types)
        {
            foreach (var entry in entries)
            {
                total += fork.GetResourceData(entry).Length;
            }
        }
        return total;
    }

    [Benchmark]
    public int GetAllNames_Large()
    {
        using var stream = new MemoryStream(_largeFile, writable: false);
        var fork = new ResourceFork(stream);
        int total = 0;
        foreach (var (type, entries) in fork.Map.Types)
        {
            foreach (var entry in entries)
            {
                total += entry.GetName(fork).Length;
            }
        }
        return total;
    }

    [Benchmark]
    public byte[] RewriteFork_Large()
    {
        using var stream = new MemoryStream(_largeFile, writable: false);
        return new ResourceForkBuilder(new ResourceFork(stream)).ToArray();
    }

    [Benchmark]
    public byte[] ReplaceResource_Large()
    {
        using var stream = new MemoryStream(_largeFile, writable: false);
        var builder = new ResourceForkBuilder(new ResourceFork(stream));
        builder.TryGetResource("vers", 1, out var resource);
        resource!.Data = new byte[] { 1, 2, 3 };
        return builder.ToArray();
    }
}
