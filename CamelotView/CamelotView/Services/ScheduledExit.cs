using System.Diagnostics;
using CamelotView.Localization;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>Cosa fare a un controllo della chiusura programmata.</summary>
public enum ScheduledExitAction
{
    None,

    /// <summary>Mancano cinque minuti o meno: avvisare, una volta sola.</summary>
    Warn,

    /// <summary>È l'ora: chiudere il programma.</summary>
    Exit
}

/// <summary>
/// Decide quando scatta la chiusura giornaliera programmata. Conta solo il passaggio dell'orario
/// mentre il programma è in esecuzione: avviato dopo l'orario previsto, non si chiude subito ma
/// il giorno dopo. Solo calcolo sull'ora che gli viene passata, niente orologio né interfaccia.
/// </summary>
public sealed class ScheduledExitClock
{
    private static readonly TimeSpan WarningTime = TimeSpan.FromMinutes(5);

    private readonly DateTime _startedAt;
    private DateTime? _warnedFor;
    private DateTime? _lastExitDate;

    /// <param name="startedAt">Quando è partito il programma.</param>
    public ScheduledExitClock(DateTime startedAt) => _startedAt = startedAt;

    /// <summary>Dopo un cambio delle impostazioni: l'avviso vale di nuovo.</summary>
    public void Reset() => _warnedFor = null;

    public ScheduledExitAction Check(ScheduledExitConfig config, DateTime now)
    {
        if (!config.Enabled || !ScheduledExitConfig.TryParseTime(config.Time, out var time))
            return ScheduledExitAction.None;

        var target = now.Date + time;

        // Un orario già passato quando il programma è partito vale dal giorno dopo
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

/// <summary>Lo spegnimento del PC chiesto dalla chiusura programmata.</summary>
public static class PcShutdown
{
    /// <summary>
    /// Avvia lo spegnimento con 20 secondi di preavviso (annullabile con <c>shutdown /a</c>). Va
    /// chiamato solo dopo aver chiuso le sessioni con i dispositivi.
    /// </summary>
    public static void Launch()
    {
        var arguments = "/s /t 20 /c \"" + LiveText.ShutdownReason + "\"";
        Log.Info("Chiusura", $"Spegnimento PC richiesto: shutdown.exe {arguments}");
        try
        {
            Process.Start(new ProcessStartInfo("shutdown.exe", arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            });
            Log.Info("Chiusura", "Comando di spegnimento avviato (annullabile con: shutdown /a)");
        }
        catch (Exception ex) when (ExpectedFailures.IsProcessStart(ex))
        {
            Log.Warning("Chiusura", $"Spegnimento PC fallito: {ex.Message}");
        }
    }
}
