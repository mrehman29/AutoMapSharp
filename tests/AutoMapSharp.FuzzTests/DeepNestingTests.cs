using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Xunit;
using Xunit.Abstractions;

namespace AutoMapSharp.FuzzTests;

/// <summary>
/// AC6: a deep linear chain (FUZZ_DEEP_DEPTH, default 10,000 levels) must map, or fail with a catchable exception
/// AutoMapSharp documents. It must never crash the process. A stack overflow cannot be caught in .NET, so each case
/// runs in a child process (this assembly's <see cref="Program.Main"/>) on a thread with a fixed 16 MB stack, and this
/// test reports the child's outcome.
/// </summary>
public class DeepNestingTests
{
    private static readonly TimeSpan ChildTimeout = TimeSpan.FromMinutes(5);

    private readonly ITestOutputHelper _output;

    public DeepNestingTests(ITestOutputHelper output) => _output = output;

    public static IEnumerable<object[]> Variants() => new[]
    {
        new object[] { "unconfigured" },
        new object[] { "preserve" },
        // A limit larger than the chain: the depth counter must not change the result.
        new object[] { "maxdepth:" + int.MaxValue.ToString(CultureInfo.InvariantCulture) },
        // A limit that cuts the chain: recursion stops at the limit, so this one never goes deep.
        new object[] { "maxdepth:100" },
    };

    [Theory]
    [MemberData(nameof(Variants))]
    public void DeepChain_MapsOrThrowsCatchable_NeverCrashes(string variant)
    {
        var depth = FuzzConfig.DeepDepth;
        var description = $"deep chain depth={depth} variant={variant} mode={FuzzConfig.Mode} stack={FuzzRunner.StackSize / (1024 * 1024)}MB " +
                          $"framework={System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}. " +
                          $"Replay: {FuzzConfig.ReplayCommand($"FUZZ_DEEP_DEPTH={depth} ", nameof(DeepNestingTests))}";
        _output.WriteLine(description);

        var (exitCode, stdout, stderr, timedOut) = RunChild(depth, variant);
        _output.WriteLine($"exit={exitCode}{Environment.NewLine}{stdout}{stderr}");

        if (timedOut)
        {
            Assert.Fail($"HANG: the child process did not finish within {ChildTimeout.TotalMinutes} minutes. {description}");
        }

        switch (exitCode)
        {
            case Program.Mapped:
                return;
            case Program.ManagedException when IsDocumented(stdout):
                // A catchable, documented failure is acceptable for a pathological depth.
                return;
            case Program.ManagedException:
                Assert.Fail($"Undocumented exception for a deep chain: {stdout.Trim()} {description}");
                break;
            case Program.WrongResult:
                Assert.Fail($"Deep chain mapped incorrectly: {stdout.Trim()} {description}");
                break;
            default:
                // 134 (SIGABRT) on Unix or 0xC00000FD on Windows: a stack overflow. This is a real engine finding:
                // report it as an issue rather than lowering FUZZ_DEEP_DEPTH to hide it.
                Assert.Fail($"CRASH: the child process exited with code {exitCode} (a stack overflow ends the process). " +
                            $"{description}{Environment.NewLine}{Tail(stderr)}");
                break;
        }
    }

    /// <summary>
    /// Root causes a deep chain may legitimately fail with. AutoMapSharp defines no depth or cycle exception of its own
    /// (src/AutoMapSharp/Exceptions has only the base, mapping and configuration exceptions), so the only accepted root
    /// cause is the runtime's catchable stack guard. The engine wraps it in AutoMapSharpMappingException; the wrapper
    /// alone proves nothing, so a wrapped NullReferenceException or InvalidCastException fails as undocumented.
    /// </summary>
    private static readonly string[] DocumentedRootCauses =
    {
        typeof(InsufficientExecutionStackException).FullName!,
    };

    private static bool IsDocumented(string stdout)
    {
        foreach (var line in stdout.Split('\n'))
        {
            var marker = line.IndexOf(" root=", StringComparison.Ordinal);
            if (!line.StartsWith("EXCEPTION ", StringComparison.Ordinal) || marker < 0) continue;
            var rest = line.Substring(marker + " root=".Length);
            var colon = rest.IndexOf(':');
            var root = (colon < 0 ? rest : rest.Substring(0, colon)).Trim();
            return Array.IndexOf(DocumentedRootCauses, root) >= 0;
        }

        return false;
    }

    private static (int ExitCode, string Stdout, string Stderr, bool TimedOut) RunChild(int depth, string variant)
    {
        var assembly = typeof(Program).Assembly.Location;
        // DOTNET_HOST_PATH is set by the dotnet CLI for the processes it starts, such as the test host.
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if (string.IsNullOrEmpty(host) || !File.Exists(host)) host = "dotnet";

        var start = new ProcessStartInfo(host)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("exec");
        start.ArgumentList.Add(assembly);
        start.ArgumentList.Add("deep-chain");
        start.ArgumentList.Add(depth.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add(variant);
        // The child inherits the engine mode variables (AUTOMAPSHARP_PREFER_INTERPRETATION, AUTOMAPSHARP_DISABLE_GENERATED).
        // Keep crash dumps off: a stack overflow is expected to be reported, not dumped.
        start.Environment["DOTNET_DbgEnableMiniDump"] = "0";

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start the child process.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit((int)ChildTimeout.TotalMilliseconds))
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            return (-1, "", "", true);
        }

        process.WaitForExit();
        return (process.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult(), false);
    }

    private static string Tail(string text, int lines = 30)
    {
        var all = text.Split('\n');
        return string.Join("\n", all, Math.Max(0, all.Length - lines), Math.Min(lines, all.Length));
    }
}
