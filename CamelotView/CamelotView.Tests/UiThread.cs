using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;

namespace CamelotView.Tests;

/// <summary>
/// The view model tests run as on the UI thread: a single thread, which runs in order
/// everything that resumes after an <c>await</c>. Without it, the continuations would end up on
/// pool threads and the tests on superseded loads would depend on chance.
/// </summary>
internal static class UiThread
{
    /// <summary>Runs the test on this thread with a single-thread context, until it ends (at most 10 s).</summary>
    public static void Run(Func<Task> test)
    {
        var previous = SynchronizationContext.Current;
        using var context = new SingleThreadContext();
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            var task = test();
            context.RunUntilCompleted(task, TimeSpan.FromSeconds(10));
            task.GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    /// <summary>Runs the test on a new STA thread, as WPF requires to create controls.</summary>
    public static void RunSta(Action test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(60))) throw new TimeoutException("The test on the STA thread did not finish in 60 s");
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private sealed class SingleThreadContext : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();

        public override void Post(SendOrPostCallback d, object? state)
        {
            try
            {
                _queue.Add((d, state));
            }
            catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
            {
                // The test is over: what arrives afterwards (a superseded load) is discarded
            }
        }

        public override SynchronizationContext CreateCopy() => this;

        public void RunUntilCompleted(Task task, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            task.ContinueWith(_ => _queue.CompleteAdding(), TaskScheduler.Default);
            while (true)
            {
                var remaining = deadline - DateTime.UtcNow;
                if (remaining > TimeSpan.Zero && _queue.TryTake(out var item, remaining))
                {
                    item.Callback(item.State);
                    continue;
                }
                if (_queue.IsCompleted) return;
                throw new TimeoutException($"The test did not finish in {timeout.TotalSeconds:0} s");
            }
        }

        public void Dispose() => _queue.Dispose();
    }
}
