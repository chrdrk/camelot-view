using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;

namespace CamelotView.Tests;

/// <summary>
/// Le prove dei modelli delle viste girano come sul thread dell'interfaccia: un thread solo, che
/// esegue in ordine tutto ciò che riprende dopo un <c>await</c>. Senza, le riprese finirebbero sui
/// thread del pool e le prove sui caricamenti superati dipenderebbero dal caso.
/// </summary>
internal static class UiThread
{
    /// <summary>Esegue la prova su questo thread con un contesto a thread singolo, fino alla sua fine (al massimo 10 s).</summary>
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

    /// <summary>Esegue la prova su un thread STA nuovo, come vuole WPF per creare controlli.</summary>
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
        if (!thread.Join(TimeSpan.FromSeconds(60))) throw new TimeoutException("La prova sul thread STA non è finita in 60 s");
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
                // La prova è finita: ciò che arriva dopo (un caricamento superato) si scarta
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
                throw new TimeoutException($"La prova non è finita in {timeout.TotalSeconds:0} s");
            }
        }

        public void Dispose() => _queue.Dispose();
    }
}
