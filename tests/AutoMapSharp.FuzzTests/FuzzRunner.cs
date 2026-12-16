using System;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace AutoMapSharp.FuzzTests;

/// <summary>Runs a case on its own thread with a fixed stack size and a time limit, so hangs are reported, not waited out.</summary>
public static class FuzzRunner
{
    /// <summary>A fixed stack size, so the depth a case can reach does not depend on the test host's thread.</summary>
    public const int StackSize = 16 * 1024 * 1024;

    private static int _abandonedThreads;

    /// <summary>The number of hung cases whose threads were abandoned in this process.</summary>
    public static int AbandonedThreads => Volatile.Read(ref _abandonedThreads);

    /// <summary>
    /// Runs <paramref name="action"/>. Rethrows what it throws. Returns false if it did not finish within
    /// <paramref name="timeout"/>. The thread is then abandoned (it cannot be stopped safely) and counted in
    /// <see cref="AbandonedThreads"/>; it is a background thread, so it cannot keep the process alive.
    /// </summary>
    public static bool TryRun(Action action, TimeSpan timeout)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
        }, StackSize)
        {
            IsBackground = true,
            Name = "fuzz-case",
        };

        thread.Start();
        if (!thread.Join(timeout))
        {
            Interlocked.Increment(ref _abandonedThreads);
            return false;
        }

        failure?.Throw();
        return true;
    }
}
