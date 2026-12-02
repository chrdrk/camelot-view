using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>Quando scatta la chiusura giornaliera programmata. Solo orari passati a mano, nessun orologio.</summary>
public class ScheduledExitClockTests
{
    private static readonly ScheduledExitConfig At2300 = new() { Enabled = true, Time = "23:00" };

    private static DateTime Day(int day, int hour, int minute, int second = 0) => new(2025, 1, day, hour, minute, second);

    [Fact]
    public void Lontano_dall_orario_non_succede_niente()
    {
        var clock = new ScheduledExitClock(Day(1, 8, 0));

        Assert.Equal(ScheduledExitAction.None, clock.Check(At2300, Day(1, 8, 0)));
        Assert.Equal(ScheduledExitAction.None, clock.Check(At2300, Day(1, 22, 54, 59)));
    }

    [Fact]
    public void Cinque_minuti_prima_avvisa_una_volta_sola()
    {
        var clock = new ScheduledExitClock(Day(1, 8, 0));

        Assert.Equal(ScheduledExitAction.Warn, clock.Check(At2300, Day(1, 22, 55)));
        Assert.Equal(ScheduledExitAction.None, clock.Check(At2300, Day(1, 22, 55, 30)));
        Assert.Equal(ScheduledExitAction.None, clock.Check(At2300, Day(1, 22, 59, 30)));
    }

    [Fact]
    public void All_orario_chiude_una_volta_sola()
    {
        var clock = new ScheduledExitClock(Day(1, 8, 0));

        Assert.Equal(ScheduledExitAction.Exit, clock.Check(At2300, Day(1, 23, 0)));
        Assert.Equal(ScheduledExitAction.None, clock.Check(At2300, Day(1, 23, 0, 30)));
        Assert.Equal(ScheduledExitAction.None, clock.Check(At2300, Day(1, 23, 30)));
    }

    [Fact]
    public void Avviato_dopo_l_orario_non_si_chiude_subito_ma_il_giorno_dopo()
    {
        var clock = new ScheduledExitClock(Day(1, 23, 10));

        Assert.Equal(ScheduledExitAction.None, clock.Check(At2300, Day(1, 23, 10, 30)));
        Assert.Equal(ScheduledExitAction.None, clock.Check(At2300, Day(2, 12, 0)));
        Assert.Equal(ScheduledExitAction.Warn, clock.Check(At2300, Day(2, 22, 56)));
        Assert.Equal(ScheduledExitAction.Exit, clock.Check(At2300, Day(2, 23, 0, 10)));
    }

    [Fact]
    public void Un_orario_subito_dopo_mezzanotte_vale_per_il_giorno_che_comincia()
    {
        var justAfterMidnight = new ScheduledExitConfig { Enabled = true, Time = "0:02" };
        var clock = new ScheduledExitClock(Day(1, 23, 50));

        Assert.Equal(ScheduledExitAction.None, clock.Check(justAfterMidnight, Day(1, 23, 58)));   // lo 0:02 di oggi è già passato
        Assert.Equal(ScheduledExitAction.Warn, clock.Check(justAfterMidnight, Day(2, 0, 0, 30)));
        Assert.Equal(ScheduledExitAction.Exit, clock.Check(justAfterMidnight, Day(2, 0, 2)));
    }

    [Fact]
    public void Spenta_o_con_un_orario_non_valido_non_scatta_mai()
    {
        var clock = new ScheduledExitClock(Day(1, 8, 0));

        Assert.Equal(ScheduledExitAction.None, clock.Check(new ScheduledExitConfig { Enabled = false, Time = "23:00" }, Day(1, 23, 0)));
        Assert.Equal(ScheduledExitAction.None, clock.Check(new ScheduledExitConfig { Enabled = true, Time = "25:99" }, Day(1, 23, 0)));
        Assert.Equal(ScheduledExitAction.None, clock.Check(new ScheduledExitConfig { Enabled = true, Time = "" }, Day(1, 23, 0)));
    }

    [Fact]
    public void Dopo_un_cambio_delle_impostazioni_l_avviso_vale_di_nuovo()
    {
        var clock = new ScheduledExitClock(Day(1, 8, 0));
        Assert.Equal(ScheduledExitAction.Warn, clock.Check(At2300, Day(1, 22, 56)));

        clock.Reset();

        Assert.Equal(ScheduledExitAction.Warn, clock.Check(At2300, Day(1, 22, 57)));
    }

    [Fact]
    public void Cambiare_orario_durante_il_giorno_segue_il_nuovo_orario()
    {
        var clock = new ScheduledExitClock(Day(1, 8, 0));
        Assert.Equal(ScheduledExitAction.None, clock.Check(At2300, Day(1, 12, 0)));

        var at1300 = new ScheduledExitConfig { Enabled = true, Time = "13:00" };

        Assert.Equal(ScheduledExitAction.Warn, clock.Check(at1300, Day(1, 12, 58)));
        Assert.Equal(ScheduledExitAction.Exit, clock.Check(at1300, Day(1, 13, 0)));
    }
}
