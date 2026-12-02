using System.Diagnostics;
using System.Windows.Automation;

namespace CamelotView.UiTests;

/// <summary>Waits with a timeout: a condition is checked at short intervals instead of waiting a fixed time.</summary>
public static class Wait
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(100);

    /// <summary>True as soon as the condition holds, false if it does not hold within the timeout.</summary>
    public static bool Until(Func<bool> condition, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            if (Holds(condition)) return true;
            if (clock.Elapsed > timeout) return false;
            Thread.Sleep(Step);
        }
    }

    /// <summary>
    /// A control that disappeared while being read (the view changed, a window closed)
    /// counts as "not yet": at the next read it is looked up again.
    /// </summary>
    private static bool Holds(Func<bool> condition)
    {
        try
        {
            return condition();
        }
        catch (ElementNotAvailableException)
        {
            return false;
        }
    }

    /// <summary>Like <see cref="Until"/>, but if the condition does not come the test fails with the given message.</summary>
    public static void For(Func<bool> condition, TimeSpan timeout, Func<string> failure)
    {
        if (!Until(condition, timeout))
            Assert.Fail($"After {timeout.TotalSeconds:0.#} s: {failure()}");
    }

    /// <summary>The first non-null value returned by the function within the timeout, or null.</summary>
    public static T? ForValue<T>(Func<T?> read, TimeSpan timeout) where T : class
    {
        T? value = null;
        Until(() => (value = read()) != null, timeout);
        return value;
    }
}
