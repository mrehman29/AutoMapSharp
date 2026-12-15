using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Xunit;
using Xunit.Abstractions;

namespace AutoMapSharp.FuzzTests;

/// <summary>Runs alone: other tests allocating at the same time would distort the heap measurements.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MemoryCollection
{
    public const string Name = "memory";
}

/// <summary>
/// AC7: mapping many graphs must not grow the managed heap. After a warm-up (JIT and plan caches), FUZZ_MEMORY_MAPS
/// node maps (default 200,000) run in two halves. The test fails only for sustained growth: the total growth is over
/// the threshold (FUZZ_MEMORY_MB, default 50 MB, or the warm baseline if larger) and the second half still grew.
/// </summary>
[Collection(MemoryCollection.Name)]
public class MemoryStressTests
{
    private const int WarmUpGraphs = 2_000;

    private readonly ITestOutputHelper _output;

    public MemoryStressTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void RepeatedMapping_DoesNotGrowHeap()
    {
        var description = $"FUZZ_SEED={FuzzConfig.BaseSeed} mode={FuzzConfig.Mode} " +
                          $"framework={System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription} maps={FuzzConfig.MemoryMaps}";
        _output.WriteLine(description);

        long seed = FuzzConfig.BaseSeed;
        for (var i = 0; i < WarmUpGraphs; i++) MapOne(seed++);

        var baseline = Collect();
        var half = FuzzConfig.MemoryMaps / 2;
        long maps = 0;
        while (maps < half) maps += MapOne(seed++);
        var middle = Collect();
        while (maps < FuzzConfig.MemoryMaps) maps += MapOne(seed++);
        var end = Collect();

        var growth = end - baseline;
        var secondHalf = end - middle;
        var threshold = Math.Max(FuzzConfig.MemoryMegabytes * 1024L * 1024L, baseline);
        using var process = Process.GetCurrentProcess();
        var report = string.Format(CultureInfo.InvariantCulture,
            "MEMORY mode={0} framework={1} nodeMaps={2} baselineMB={3:0.0} middleMB={4:0.0} endMB={5:0.0} growthMB={6:0.0} secondHalfMB={7:0.0} thresholdMB={8:0.0} peakWorkingSetMB={9:0.0}",
            FuzzConfig.Mode, System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription, maps,
            Mb(baseline), Mb(middle), Mb(end), Mb(growth), Mb(secondHalf), Mb(threshold), Mb(process.PeakWorkingSet64));
        _output.WriteLine(report);

        // The nightly workflow points this at the job summary, so the trend is visible on green runs too.
        var summary = Environment.GetEnvironmentVariable("FUZZ_SUMMARY_FILE");
        if (!string.IsNullOrWhiteSpace(summary)) File.AppendAllText(summary, "- `" + report + "`" + Environment.NewLine);

        Assert.False(growth > threshold && secondHalf > threshold / 4,
            $"MEMORY GROWTH: the heap grew {Mb(growth):0.0} MB (threshold {Mb(threshold):0.0} MB), {Mb(secondHalf):0.0} MB of it in the second half. {report}. {description}");
    }

    /// <summary>Maps one generated graph with each cycle-safe engine and returns the number of source nodes mapped.</summary>
    private static int MapOne(long seed)
    {
        var graph = GraphGenerator.Generate(seed);
        _ = FuzzEngines.Preserve.Map<FuzzNode, FuzzNodeDto>(graph.Root);
        _ = FuzzEngines.MaxDepth(3).Map<FuzzNode, FuzzNodeDto>(graph.Root);
        return graph.Nodes.Count;
    }

    private static long Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return GC.GetTotalMemory(forceFullCollection: true);
    }

    private static double Mb(long bytes) => bytes / (1024.0 * 1024.0);
}
