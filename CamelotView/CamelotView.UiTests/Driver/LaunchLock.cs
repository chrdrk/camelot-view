namespace CamelotView.UiTests;

/// <summary>
/// Un avvio del programma alla volta su questo PC, anche fra processi diversi (più agenti o più
/// terminali che lanciano le prove insieme): il programma è a istanza singola e una seconda
/// istanza si chiuderebbe con un avviso. Il mutex con nome è di sistema e, se il processo che lo
/// tiene muore, Windows lo libera da solo (abbandonato).
///
/// Un mutex appartiene al thread che lo prende: le prove sono sincrone e lo prendono e lo
/// rilasciano sullo stesso thread.
/// </summary>
public sealed class LaunchLock : IDisposable
{
    private const string Name = @"Global\CamelotView.UiTests.Launch";
    private readonly Mutex _mutex;
    private bool _held;

    private LaunchLock(Mutex mutex)
    {
        _mutex = mutex;
        _held = true;
    }

    /// <summary>Aspetta il proprio turno, fino alla scadenza.</summary>
    public static LaunchLock Acquire(TimeSpan timeout)
    {
        var mutex = new Mutex(false, Name);
        try
        {
            if (!mutex.WaitOne(timeout))
            {
                mutex.Dispose();
                throw new TimeoutException($"Un'altra prova dell'interfaccia tiene il programma da più di {timeout.TotalMinutes:0} minuti ({Name})");
            }
        }
        catch (AbandonedMutexException)
        {
            // Chi lo teneva è morto senza rilasciarlo: ora è nostro
        }
        return new LaunchLock(mutex);
    }

    public void Dispose()
    {
        if (_held)
        {
            _held = false;
            _mutex.ReleaseMutex();
        }
        _mutex.Dispose();
    }
}
