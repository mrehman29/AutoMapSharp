using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace AutoMapSharp.FuzzTests;

/// <summary>
/// Settings read from the environment.
/// <list type="bullet">
/// <item><c>FUZZ_SEED</c>: the base seed. Case <c>i</c> of a theory uses seed <c>FUZZ_SEED + i</c>. Random if unset.</item>
/// <item><c>FUZZ_CASE</c>: run only case <c>i</c> (to replay one failure).</item>
/// <item><c>FUZZ_ITERATIONS</c>: cases per theory (default 200; the nightly run uses 5000).</item>
/// <item><c>FUZZ_MEMORY_MB</c>: allowed managed heap growth in the memory stress test (default 50).</item>
/// <item><c>FUZZ_MEMORY_MAPS</c>: node maps in the memory stress test (default 200000).</item>
/// <item><c>FUZZ_DURATION_SECONDS</c>: optional time budget for the test run (one process per TFM); cases started after it are skipped and pass.</item>
/// <item><c>FUZZ_CASE_TIMEOUT_SECONDS</c>: a case running longer than this is a hang (default 30).</item>
/// <item><c>FUZZ_DEEP_DEPTH</c>: depth of the deep linear chain (default 10000).</item>
/// <item><c>FUZZ_SEEDS_FILE</c>: if set, the base seed is appended to this file.</item>
/// </list>
/// </summary>
public static class FuzzConfig
{
    public static readonly long BaseSeed;
    public static readonly bool SeedFromEnvironment;
    public static readonly int? OnlyCase;
    public static readonly int Iterations = ReadInt("FUZZ_ITERATIONS") ?? 200;
    public static readonly int MemoryMegabytes = ReadInt("FUZZ_MEMORY_MB") ?? 50;
    public static readonly int MemoryMaps = ReadInt("FUZZ_MEMORY_MAPS") ?? 200_000;
    public static readonly int? DurationSeconds = ReadInt("FUZZ_DURATION_SECONDS");
    public static readonly TimeSpan CaseTimeout = TimeSpan.FromSeconds(ReadInt("FUZZ_CASE_TIMEOUT_SECONDS") ?? 30);
    public static readonly int DeepDepth = ReadInt("FUZZ_DEEP_DEPTH") ?? 10_000;
    private static readonly DateTime Started = DateTime.UtcNow;

    static FuzzConfig()
    {
        var seed = Environment.GetEnvironmentVariable("FUZZ_SEED");
        if (!string.IsNullOrWhiteSpace(seed))
        {
            BaseSeed = long.Parse(seed, NumberStyles.Integer, CultureInfo.InvariantCulture);
            SeedFromEnvironment = true;
        }
        else
        {
            // Only the base seed is random; every case is derived from it and logged, so it can be replayed.
            BaseSeed = Random.Shared.Next(1, int.MaxValue);
        }

        OnlyCase = ReadInt("FUZZ_CASE");

        var seedsFile = Environment.GetEnvironmentVariable("FUZZ_SEEDS_FILE");
        if (!string.IsNullOrWhiteSpace(seedsFile))
        {
            // Best effort: a logging side channel must never fail the type initializer (and with it every test).
            try
            {
                var directory = Path.GetDirectoryName(Path.GetFullPath(seedsFile));
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.AppendAllText(seedsFile, $"FUZZ_SEED={BaseSeed} mode={Mode}{Environment.NewLine}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Console.Error.WriteLine($"fuzz: could not write FUZZ_SEEDS_FILE '{seedsFile}': {ex.Message}");
            }
        }
    }

    /// <summary>The engine mode, from the same environment variables CI uses.</summary>
    public static string Mode
    {
        get
        {
            var modes = new List<string>();
            if (Environment.GetEnvironmentVariable("AUTOMAPSHARP_PREFER_INTERPRETATION") == "1") modes.Add("interpreter");
            if (Environment.GetEnvironmentVariable("AUTOMAPSHARP_DISABLE_GENERATED") == "1") modes.Add("no-generated");
            return modes.Count == 0 ? "default" : string.Join("+", modes);
        }
    }

    /// <summary>The case indices of a theory: all of them, or only <c>FUZZ_CASE</c>.</summary>
    public static IEnumerable<object[]> Cases()
        => OnlyCase is int only ? new[] { new object[] { only } } : Enumerable.Range(0, Iterations).Select(i => new object[] { i });

    public static long SeedFor(int caseIndex) => unchecked(BaseSeed + caseIndex);

    public static bool OutOfTime => DurationSeconds is int s && DateTime.UtcNow - Started > TimeSpan.FromSeconds(s);

    /// <summary>The mode environment variables to put in front of a replay command, e.g. <c>AUTOMAPSHARP_PREFER_INTERPRETATION=1 </c>.</summary>
    public static string ModeEnvironment
    {
        get
        {
            var text = "";
            if (Environment.GetEnvironmentVariable("AUTOMAPSHARP_PREFER_INTERPRETATION") == "1") text += "AUTOMAPSHARP_PREFER_INTERPRETATION=1 ";
            if (Environment.GetEnvironmentVariable("AUTOMAPSHARP_DISABLE_GENERATED") == "1") text += "AUTOMAPSHARP_DISABLE_GENERATED=1 ";
            return text;
        }
    }

    /// <summary>The target framework this test process runs, e.g. <c>net8.0</c>.</summary>
    public static string TargetFramework => "net" + Environment.Version.Major.ToString(CultureInfo.InvariantCulture) + ".0";

    /// <summary>A complete replay command: variables (seed, case, mode), configuration, framework and a filter for one test.</summary>
    public static string ReplayCommand(string variables, string testFilter)
        => $"{variables}{ModeEnvironment}dotnet test tests/AutoMapSharp.FuzzTests -c Release -f {TargetFramework} --filter \"FullyQualifiedName~{testFilter}\"";

    /// <summary>The text every failure message carries, so the case can be replayed.</summary>
    public static string Describe(int caseIndex, string details, string testFilter)
        => $"FUZZ_SEED={BaseSeed} FUZZ_CASE={caseIndex} (case seed {SeedFor(caseIndex)}), mode={Mode}, " +
           $"framework={System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}, {details}. " +
           $"Replay: {ReplayCommand($"FUZZ_SEED={BaseSeed} FUZZ_CASE={caseIndex} ", testFilter)}";

    private static int? ReadInt(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? null : int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);
    }
}
