using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>When the daily scheduled exit fires. Only times passed by hand, no clock.</summary>
public class ScheduledExitClockTests
{
    private static readonly ScheduledExitConfig At2300 = new() { Enabled = true, Time = "23:00" };

    private static DateTime Day(int day, int hour, int minute, int second = 0) => new(2025, 1, day, hour, minute, second);

    [Fact]
    public void Far_from_the_time_nothing_happens()
    {
        var clock = new ScheduledExitClock(Day(1, 8, 0));

        Assert.Equal(ScheduledExitAction.None, clock.Check(At2300, Day(1, 8, 0)));
        Assert.Equal(ScheduledExitAction.None, clock.Check(At2300, Day(1, 22, 54, 59)));
    }

    [Fact]
    public void Five_minutes_before_it_warns_only_once()
    {
        var clock = new ScheduledExitClock(Day(1, 8, 0));

        Assert.Equal(ScheduledExitAction.Warn, clock.Check(At2300, Day(1, 22, 55)));
        Assert.Equal(ScheduledExitAction.None, clock.Check(At2300, Day(1, 22, 55, 30)));
        Assert.Equal(ScheduledExitAction.None, clock.Check(At2300, Day(1, 22, 59, 30)));
    }

    [Fact]
    public void At_the_time_it_exits_only_once()
    {
        var clock = new ScheduledExitClock(Day(1, 8, 0));

        Assert.Equal(ScheduledExitAction.Exit, clock.Check(At2300, Day(1, 23, 0)));
        Assert.Equal(ScheduledExitAction.None, clock.Check(At2300, Day(1, 23, 0, 30)));
        Assert.Equal(ScheduledExitAction.None, clock.Check(At2300, Day(1, 23, 30)));
    }

    [Fact]
    public void Started_after_the_time_it_does_not_exit_at_once_but_the_next_day()
    {
        var clock = new ScheduledExitClock(Day(1, 23, 10));

        Assert.Equal(ScheduledExitAction.None, clock.Check(At2300, Day(1, 23, 10, 30)));
        Assert.Equal(ScheduledExitAction.None, clock.Check(At2300, Day(2, 12, 0)));
        Assert.Equal(ScheduledExitAction.Warn, clock.Check(At2300, Day(2, 22, 56)));
        Assert.Equal(ScheduledExitAction.Exit, clock.Check(At2300, Day(2, 23, 0, 10)));
    }

    [Fact]
    public void A_time_just_after_midnight_applies_to_the_day_that_begins()
    {
        var justAfterMidnight = new ScheduledExitConfig { Enabled = true, Time = "0:02" };
        var clock = new ScheduledExitClock(Day(1, 23, 50));

        Assert.Equal(ScheduledExitAction.None, clock.Check(justAfterMidnight, Day(1, 23, 58)));   // today's 0:02 has already passed
        Assert.Equal(ScheduledExitAction.Warn, clock.Check(justAfterMidnight, Day(2, 0, 0, 30)));
        Assert.Equal(ScheduledExitAction.Exit, clock.Check(justAfterMidnight, Day(2, 0, 2)));
    }

    [Fact]
    public void Off_or_with_an_invalid_time_it_never_fires()
    {
        var clock = new ScheduledExitClock(Day(1, 8, 0));

        Assert.Equal(ScheduledExitAction.None, clock.Check(new ScheduledExitConfig { Enabled = false, Time = "23:00" }, Day(1, 23, 0)));
        Assert.Equal(ScheduledExitAction.None, clock.Check(new ScheduledExitConfig { Enabled = true, Time = "25:99" }, Day(1, 23, 0)));
        Assert.Equal(ScheduledExitAction.None, clock.Check(new ScheduledExitConfig { Enabled = true, Time = "" }, Day(1, 23, 0)));
    }

    [Fact]
    public void After_a_settings_change_the_warning_applies_again()
    {
        var clock = new ScheduledExitClock(Day(1, 8, 0));
        Assert.Equal(ScheduledExitAction.Warn, clock.Check(At2300, Day(1, 22, 56)));

        clock.Reset();

        Assert.Equal(ScheduledExitAction.Warn, clock.Check(At2300, Day(1, 22, 57)));
    }

    [Fact]
    public void Changing_the_time_during_the_day_follows_the_new_time()
    {
        var clock = new ScheduledExitClock(Day(1, 8, 0));
        Assert.Equal(ScheduledExitAction.None, clock.Check(At2300, Day(1, 12, 0)));

        var at1300 = new ScheduledExitConfig { Enabled = true, Time = "13:00" };

        Assert.Equal(ScheduledExitAction.Warn, clock.Check(at1300, Day(1, 12, 58)));
        Assert.Equal(ScheduledExitAction.Exit, clock.Check(at1300, Day(1, 13, 0)));
    }
}
