using System.Diagnostics;
using System.Windows.Automation;

namespace CamelotView.UiTests;

/// <summary>Attese con scadenza: si controlla una condizione a intervalli brevi invece di aspettare un tempo fisso.</summary>
public static class Wait
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(100);

    /// <summary>Vero appena la condizione vale, falso se non vale entro la scadenza.</summary>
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
    /// Un controllo sparito mentre lo si leggeva (la vista è cambiata, una finestra si è chiusa)
    /// vale come «non ancora»: alla prossima lettura lo si cerca di nuovo.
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

    /// <summary>Come <see cref="Until"/>, ma se la condizione non arriva la prova fallisce con il messaggio dato.</summary>
    public static void For(Func<bool> condition, TimeSpan timeout, Func<string> failure)
    {
        if (!Until(condition, timeout))
            Assert.Fail($"Dopo {timeout.TotalSeconds:0.#} s: {failure()}");
    }

    /// <summary>Il primo valore non nullo restituito dalla funzione entro la scadenza, o null.</summary>
    public static T? ForValue<T>(Func<T?> read, TimeSpan timeout) where T : class
    {
        T? value = null;
        Until(() => (value = read()) != null, timeout);
        return value;
    }
}
