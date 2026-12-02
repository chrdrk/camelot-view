namespace CamelotView.UiTests;

/// <summary>
/// One start of the program at a time on this PC, also across different processes (several
/// agents or terminals running the tests together): the program is single-instance and a second
/// instance would close with a warning. The named mutex is system-wide and, if the process that
/// holds it dies, Windows releases it by itself (abandoned).
///
/// A mutex belongs to the thread that takes it: the tests are synchronous and take it and
/// release it on the same thread.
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

    /// <summary>Waits for its turn, up to the timeout.</summary>
    public static LaunchLock Acquire(TimeSpan timeout)
    {
        var mutex = new Mutex(false, Name);
        try
        {
            if (!mutex.WaitOne(timeout))
            {
                mutex.Dispose();
                throw new TimeoutException($"Another UI test has held the program for more than {timeout.TotalMinutes:0} minutes ({Name})");
            }
        }
        catch (AbandonedMutexException)
        {
            // Whoever held it died without releasing it: now it is ours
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
