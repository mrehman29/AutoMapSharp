using System;
using System.Globalization;

namespace AutoMapSharp.FuzzTests;

/// <summary>
/// Entry point used only when this assembly is started as a child process by <see cref="DeepNestingTests"/>.
/// A stack overflow cannot be caught, so deep cases run here: an overflow ends this process, and the parent test
/// reports it with its exit code instead of crashing the test host.
/// <para>Usage: <c>dotnet AutoMapSharp.FuzzTests.dll deep-chain &lt;depth&gt; &lt;unconfigured|preserve|maxdepth:N&gt;</c></para>
/// Exit codes: 0 mapped (prints <c>OK length=&lt;n&gt;</c>), 3 a managed exception (prints <c>EXCEPTION outer=&lt;type&gt; root=&lt;innermost type&gt;</c>),
/// 4 the mapped chain is wrong, 2 bad arguments. Anything else is a crash.
/// </summary>
public static class Program
{
    public const int Mapped = 0;
    public const int BadArguments = 2;
    public const int ManagedException = 3;
    public const int WrongResult = 4;

    public static int Main(string[] args)
    {
        if (args.Length != 3 || args[0] != "deep-chain" || !int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var depth))
        {
            Console.Error.WriteLine("usage: deep-chain <depth> <unconfigured|preserve|maxdepth:N>");
            return BadArguments;
        }

        MappingModule module;
        var expectedLength = depth;
        if (args[2] == "unconfigured") module = new UnconfiguredModule();
        else if (args[2] == "preserve") module = new PreserveReferencesModule();
        else if (args[2].StartsWith("maxdepth:", StringComparison.Ordinal))
        {
            var limit = int.Parse(args[2].Substring("maxdepth:".Length), NumberStyles.Integer, CultureInfo.InvariantCulture);
            module = new MaxDepthModule(limit);
            expectedLength = Math.Min(depth, limit);
        }
        else
        {
            Console.Error.WriteLine("unknown variant " + args[2]);
            return BadArguments;
        }

        var engine = new MapEngine(module);
        var chain = GraphGenerator.BuildChain(depth);
        var exit = Mapped;
        FuzzRunner.TryRun(() =>
        {
            try
            {
                var result = engine.Map<FuzzNode, FuzzNodeDto>(chain);
                var length = GraphComparer.ChainLength(result, out var error);
                if (error != null || length != expectedLength)
                {
                    Console.WriteLine($"WRONG length={length} expected={expectedLength} {error}");
                    exit = WrongResult;
                    return;
                }

                Console.WriteLine($"OK length={length}");
            }
            catch (Exception ex)
            {
                var root = ex;
                while (root.InnerException != null) root = root.InnerException;
                Console.WriteLine($"EXCEPTION outer={ex.GetType().FullName} root={root.GetType().FullName}: {root.Message.Split('\n')[0]}");
                exit = ManagedException;
            }
        }, System.Threading.Timeout.InfiniteTimeSpan);
        return exit;
    }
}
