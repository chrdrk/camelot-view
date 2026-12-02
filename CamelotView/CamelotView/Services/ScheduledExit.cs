using System.Diagnostics;
using CamelotView.Localization;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>What to do at a check of the scheduled exit.</summary>
public enum ScheduledExitAction
{
    None,

    /// <summary>Five minutes or less to go: warn, only once.</summary>
    Warn,

    /// <summary>It is time: close the program.</summary>
    Exit
}

/// <summary>
/// Decides when the daily scheduled exit triggers. Only the passing of the time counts
/// while the program is running: started after the planned time, it does not close right away but
/// the next day. Only computation on the time it is passed, no clock and no interface.
/// </summary>
public sealed class ScheduledExitClock
{
    private static readonly TimeSpan WarningTime = TimeSpan.FromMinutes(5);

    private readonly DateTime _startedAt;
    private DateTime? _warnedFor;
    private DateTime? _lastExitDate;

    /// <param name="startedAt">When the program started.</param>
    public ScheduledExitClock(DateTime startedAt) => _startedAt = startedAt;

    /// <summary>After a change of the settings: the warning applies again.</summary>
    public void Reset() => _warnedFor = null;

    public ScheduledExitAction Check(ScheduledExitConfig config, DateTime now)
    {
        if (!config.Enabled || !ScheduledExitConfig.TryParseTime(config.Time, out var time))
            return ScheduledExitAction.None;

        var target = now.Date + time;

        // A time already past when the program started applies from the next day
        if (_startedAt >= target) return ScheduledExitAction.None;

        if (now < target)
        {
            if (target - now > WarningTime || _warnedFor == target) return ScheduledExitAction.None;
            _warnedFor = target;
            return ScheduledExitAction.Warn;
        }

        if (_lastExitDate == now.Date) return ScheduledExitAction.None;
        _lastExitDate = now.Date;
        return ScheduledExitAction.Exit;
    }
}

/// <summary>The PC shutdown requested by the scheduled exit.</summary>
public static class PcShutdown
{
    /// <summary>
    /// Starts the shutdown with 20 seconds of notice (can be cancelled with <c>shutdown /a</c>). It must
    /// be called only after closing the sessions with the devices.
    /// </summary>
    public static void Launch()
    {
        var arguments = "/s /t 20 /c \"" + LiveText.ShutdownReason + "\"";
        Log.Info("ScheduledExit", $"PC shutdown requested: shutdown.exe {arguments}");
        try
        {
            Process.Start(new ProcessStartInfo("shutdown.exe", arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            });
            Log.Info("ScheduledExit", "Shutdown command started (can be cancelled with: shutdown /a)");
        }
        catch (Exception ex) when (ExpectedFailures.IsProcessStart(ex))
        {
            Log.Warning("ScheduledExit", $"PC shutdown failed: {ex.Message}");
        }
    }
}
