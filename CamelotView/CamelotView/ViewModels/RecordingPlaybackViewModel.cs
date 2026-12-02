using CamelotView.Localization;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CamelotView.ViewModels;

/// <summary>Che cosa c'è nel pannello di riproduzione delle Registrazioni.</summary>
public enum PlaybackMode
{
    None,
    /// <summary>Una telecamera, nel riquadro grande.</summary>
    Single,
    /// <summary>Più telecamere insieme, nella griglia (vedi <c>MultiPlaybackService</c>).</summary>
    Together,
}

/// <summary>Che cosa fare a un giro del temporizzatore della posizione durante la scansione a salti.</summary>
public enum ScanStep
{
    /// <summary>Niente: non c'è scansione, o non è ancora ora di saltare.</summary>
    Wait,
    /// <summary>Saltare avanti al punto dato.</summary>
    Jump,
    /// <summary>Il salto uscirebbe dall'intervallo: si torna alla velocità normale.</summary>
    End,
}

/// <summary>
/// Lo stato della riproduzione nella vista Registrazioni: una telecamera o più insieme, titolo,
/// pausa, velocità (fluida o a salti), comando verso il registratore in corso e riga di stato.
/// Decide i testi e i passi; i comandi ai servizi di riproduzione (che creano LibVLC) li dà la
/// vista, nell'ordine che serve ai riquadri video, e li fa eseguire qui da
/// <see cref="RunCommandAsync"/> quando aprono o chiudono sessioni.
///
/// Si crea e si usa sul thread dell'interfaccia; la vista applica lo stato ai controlli a ogni
/// cambiamento (<see cref="ObservableObject.PropertyChanged"/>, anche di <see cref="Status"/>).
/// </summary>
public sealed partial class RecordingPlaybackViewModel : ObservableObject
{
    /// <summary>
    /// Scansione a salti, per i registratori senza il formato veloce (mandano sempre a tempo
    /// reale): si riproducono questi secondi e si salta avanti di (velocità − 1) volte tanto.
    /// </summary>
    public const double ScanStepSeconds = 2.0;

    private string _togetherNote = string.Empty;

    public RecordingPlaybackViewModel() => Title = string.Empty;

    /// <summary>La riga di stato accanto ai controlli della riproduzione.</summary>
    public StatusLine Status { get; } = new();

    [ObservableProperty]
    public partial PlaybackMode Mode { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; }

    /// <summary>In pausa o arrivata in fondo: il pulsante dice «riproduci».</summary>
    [ObservableProperty]
    public partial bool IsPaused { get; private set; }

    /// <summary>
    /// Un comando che apre o chiude sessioni sul registratore è in corso: i controlli che
    /// interrogherebbero i servizi (e aspetterebbero il comando) restano disattivati.
    /// </summary>
    [ObservableProperty]
    public partial bool IsCommandBusy { get; private set; }

    /// <summary>Velocità della scansione a salti; 1 se non c'è (velocità normale o veloce fluida).</summary>
    public int ScanRate { get; private set; } = 1;

    /// <summary>Inizio dell'intervallo riprodotto: la posizione 0.</summary>
    public DateTime Start { get; private set; }

    /// <summary>La telecamera riprodotta (con più telecamere, quella scelta).</summary>
    public string ChannelName { get; private set; } = string.Empty;

    public string PlayPauseGlyph => IsPaused ? "▶" : "❚❚";

    partial void OnIsPausedChanged(bool value) => OnPropertyChanged(nameof(PlayPauseGlyph));

    // ------------------------------------------------------------------ avvio e fine

    public void BeginSingle(string channelName, DateTime start, DateTime stop)
    {
        Begin(channelName, start, $"{channelName} · {Interval(start, stop)}", string.Empty);
        Mode = PlaybackMode.Single;
        Status.Set(RecordingsText.StatusConnecting);
    }

    /// <summary>Più telecamere insieme: la nota del piano (le spuntate senza registrazione) finisce nello stato.</summary>
    public void BeginTogether(TogetherPlan plan, DateTime start, DateTime stop)
    {
        Begin(plan.Channels[0].Name, start, TextLookup.Format(RecordingsText.TogetherTitle, plan.Channels.Count, Interval(start, stop)), plan.Note);
        Mode = PlaybackMode.Together;
    }

    private void Begin(string channelName, DateTime start, string title, string note)
    {
        ChannelName = channelName;
        Start = start;
        Title = title;
        _togetherNote = note;
        ScanRate = 1;
        IsPaused = false;
    }

    private static string Interval(DateTime start, DateTime stop) => $"{start:dd/MM HH:mm:ss} → {stop:HH:mm:ss}";

    /// <summary>Pannello chiuso: niente più in riproduzione.</summary>
    public void Close()
    {
        Mode = PlaybackMode.None;
        ScanRate = 1;
    }

    // ------------------------------------------------------------------ comandi lunghi

    /// <summary>
    /// Esegue fuori dal thread dell'interfaccia un comando che apre o chiude sessioni sul
    /// registratore (avvio, salto, cambio di velocità o di qualità): può durare qualche secondo.
    /// Uno alla volta: con un comando in corso non parte e risponde false. Se fallisce lo stato
    /// dice l'errore e risponde false: chi chiama non prosegue, così il seguito non lo copre.
    /// </summary>
    public async Task<bool> RunCommandAsync(string status, Action command)
    {
        if (IsCommandBusy) return false;
        IsCommandBusy = true;
        Status.Set(status);
        try
        {
            await Task.Run(command);
            return true;
        }
        catch (Exception ex)
        {
            // Confine: il comando arriva da LibVLC e dalle sessioni RTSP, che possono fallire in
            // molti modi; l'utente deve vedere l'errore e poter riprovare, non perdere il programma
            Log.Error("Playback", $"Comando «{status}» non riuscito", ex);
            Status.Set(TextLookup.Format(RecordingsText.ErrorWithMessage, ex.Message), error: true);
            return false;
        }
        finally
        {
            IsCommandBusy = false;
        }
    }

    // ------------------------------------------------------------------ stato

    public static string PlayingText(int rate, bool paused) =>
        paused ? RecordingsText.Paused : rate > 1 ? TextLookup.Format(RecordingsText.PlayingAtRate, rate) : RecordingsText.Playing;

    /// <summary>In riproduzione (o in pausa) alla velocità data; durante la scansione a salti lo dice.</summary>
    public void ShowPlaying(int rate, bool paused)
    {
        IsPaused = paused;
        Status.Set(!paused && ScanRate > 1 ? TextLookup.Format(RecordingsText.ScanningAtRate, ScanRate) : PlayingText(rate, paused));
    }

    /// <summary>Il player di una telecamera sola è partito: lo stato lo dice, salvo durante la scansione a salti, che ha il suo.</summary>
    public void PlayerStarted(int rate)
    {
        if (ScanRate <= 1) Status.Set(PlayingText(rate, paused: false));
    }

    /// <summary>Arrivata in fondo all'intervallo.</summary>
    public void PlayerEnded()
    {
        IsPaused = true;
        Status.Set(RecordingsText.EndOfRange);
    }

    /// <summary>Un errore da mostrare (riproduzione fallita, niente da riprodurre).</summary>
    public void ShowError(string message) => Status.Set(message, error: true);

    /// <summary>
    /// Velocità cambiata su una telecamera sola. <paramref name="smooth"/> falso: il registratore
    /// non ha il formato veloce, si va a salti.
    /// </summary>
    public void RateApplied(int rate, bool smooth, bool paused)
    {
        ScanRate = smooth ? 1 : rate;
        IsPaused = paused;
        Status.Set(paused ? RecordingsText.Paused : rate == 1 ? RecordingsText.Playing
            : TextLookup.Format(smooth ? RecordingsText.PlayingAtRate : RecordingsText.ScanningAtRate, rate));
    }

    /// <summary>Nessuna scansione a salti (più telecamere, o niente in riproduzione).</summary>
    public void ResetScan() => ScanRate = 1;

    /// <summary>Lo stato della riproduzione di più telecamere: quante sono partite davvero.</summary>
    public void ShowTogether(int started, int total, bool paused, int rate)
    {
        IsPaused = paused;
        if (started == 0)
        {
            Status.Set(RecordingsText.RecorderStartedNoCamera, error: true);
            return;
        }
        var text = PlayingText(rate, paused);
        if (started < total) text += TextLookup.Format(RecordingsText.StartedCamerasOfTotal, started, total);
        Status.Set(text + _togetherNote, error: started < total);
    }

    /// <summary>Il titolo di un riquadro della griglia.</summary>
    public static string TileTitle(string name, bool started, string? error, bool mainStream) =>
        TextLookup.Format(!started && error != null ? RecordingsText.TileNotStarted
            : mainStream ? RecordingsText.TileHighQuality : RecordingsText.TileLight, name);

    /// <summary>La posizione accanto alla barra: tempo dall'inizio, durata e ora della registrazione.</summary>
    public string PositionText(double position, double duration) =>
        $"{TimeSpan.FromSeconds(position):hh\\:mm\\:ss} / {TimeSpan.FromSeconds(duration):hh\\:mm\\:ss}  ·  {Start.AddSeconds(position):HH:mm:ss}";

    /// <summary>
    /// Scansione a salti: a ogni giro del temporizzatore, se si sta riproducendo da almeno
    /// <see cref="ScanStepSeconds"/>, si salta avanti di (velocità − 1) volte tanto.
    /// </summary>
    public ScanStep NextScan(bool playing, double position, double duration, TimeSpan sinceLastJump, out double target)
    {
        target = position + (ScanRate - 1) * ScanStepSeconds;
        if (ScanRate <= 1 || !playing || sinceLastJump.TotalSeconds < ScanStepSeconds) return ScanStep.Wait;
        return target >= duration ? ScanStep.End : ScanStep.Jump;
    }

    // ------------------------------------------------------------------ istantanea

    /// <summary>Di quale telecamera della griglia fare l'istantanea: quella in alta qualità, altrimenti la prima partita.</summary>
    public static int? SnapshotChannel(IEnumerable<(int Channel, bool Started)> tiles, int? promoted)
    {
        var list = tiles.ToList();
        if (promoted is int p && list.Any(t => t.Channel == p)) return p;
        return list.Where(t => t.Started).Select(t => (int?)t.Channel).FirstOrDefault();
    }

    public void SnapshotSaved(string fileName, bool copied) =>
        Status.Set(TextLookup.Format(copied ? RecordingsText.SnapshotSavedAndCopied : RecordingsText.SnapshotSaved, fileName));

    public void SnapshotNotTaken() => Status.Set(RecordingsText.SnapshotNotTaken);

    public void SnapshotFailed(string message) => Status.Set(TextLookup.Format(RecordingsText.SnapshotFailed, message), error: true);
}
