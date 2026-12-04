using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;

namespace PhSpectre.Raw;

internal static class LibRawWorker
{
    private const int StackSize = 16 << 20;

    private static readonly BlockingCollection<Action> Queue = new();
    private static readonly Thread Thread = Start();

    // The OpenMP runtime inside phraw breaks when its first caller is a recycled pool thread, so all native work stays on one thread.
    public static T Run<T>(Func<T> work)
    {
        T result = default!;
        ExceptionDispatchInfo? error = null;
        using var done = new ManualResetEventSlim();
        Queue.Add(() =>
        {
            try { result = work(); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
            finally { done.Set(); }
        });
        done.Wait();
        error?.Throw();
        return result;
    }

    private static Thread Start()
    {
        var thread = new Thread(() =>
        {
            foreach (var job in Queue.GetConsumingEnumerable()) job();
        }, StackSize) { IsBackground = true, Name = "LibRaw" };
        thread.Start();
        return thread;
    }
}
