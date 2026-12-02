using System.Collections.ObjectModel;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CamelotView.ViewModels;

/// <summary>Telecamera selezionabile nel pannello di ricerca.</summary>
public sealed partial class ChannelChoice : ObservableObject
{
    public ChannelChoice() => IsSelected = true;

    public int Channel { get; init; }
    public string Name { get; init; } = string.Empty;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>Riga della giornata: una telecamera con i suoi intervalli del giorno cercato.</summary>
public sealed partial class TimelineRow : ObservableObject
{
    public int Channel { get; init; }
    public string Name { get; init; } = string.Empty;
    public DateOnly Date { get; init; }
    public IReadOnlyList<RecordingSegment> Segments { get; init; } = [];

    /// <summary>Spuntata fra le telecamere da riprodurre insieme.</summary>
    [ObservableProperty]
    public partial bool IsMultiSelected { get; set; }
}

/// <summary>Come è finita una ricerca.</summary>
public enum SearchOutcome
{
    /// <summary>Non partita: manca qualcosa (registratore, telecamere, giorno valido). Il motivo è nello stato.</summary>
    Invalid,
    Found,
    /// <summary>Il registratore ha risposto: nessuna registrazione.</summary>
    Empty,
    /// <summary>Il registratore non si lascia interrogare (accesso rifiutato, interfaccia assente): non è «nessuna registrazione».</summary>
    Unavailable,
    Failed,
    /// <summary>Superata da una ricerca nuova o dall'uscita dalla vista.</summary>
    Cancelled,
}

/// <summary>Le telecamere da riprodurre insieme, la prima è quella scelta, e la nota sulle spuntate lasciate fuori.</summary>
public sealed record TogetherPlan(IReadOnlyList<(int Channel, string Name)> Channels, string Note);

/// <summary>
/// La ricerca della vista Registrazioni: telecamere e giorno da cercare, controlli prima di
/// partire, risultati (elenco e righe della giornata), riepilogo e stato, spunte delle telecamere
/// da riprodurre insieme. La sessione con il registratore la dà la vista (una per visita, vedi
/// <c>NvrApiService</c>): qui si usa e basta.
///
/// Si crea e si usa sul thread dell'interfaccia; la vista applica lo stato ai controlli a ogni
/// cambiamento (<see cref="ObservableObject.PropertyChanged"/>, anche di <see cref="Status"/> e <see cref="MultiHint"/>).
/// </summary>
public sealed partial class RecordingSearchViewModel : ObservableObject
{
    public const string InitialSummary = "Scegli giorno e telecamere, poi premi Cerca";

    /// <summary>Quante telecamere si riproducono insieme al massimo.</summary>
    public const int MaxTogether = MultiPlaybackService.MaxChannels;

    private readonly Func<NvrApiService> _session;
    private readonly TimeProvider _clock;

    /// <summary>Telecamere spuntate per la riproduzione insieme: sopravvivono alle ricerche.</summary>
    private readonly HashSet<int> _together = [];
    private CancellationTokenSource? _cts;

    public RecordingSearchViewModel(Func<NvrApiService> session, TimeProvider clock)
    {
        _session = session;
        _clock = clock;
        Summary = InitialSummary;
        ShowTimelineEmpty = true;
        UpdateMultiHint(tooMany: false);
    }

    public ObservableCollection<ChannelChoice> Channels { get; } = [];
    public ObservableCollection<TimelineRow> Timelines { get; } = [];
    public ObservableCollection<RecordingSegment> Segments { get; } = [];

    /// <summary>La riga di stato sotto «Cerca».</summary>
    public StatusLine Status { get; } = new();

    /// <summary>La riga di aiuto sotto le righe della giornata: come si riproducono più telecamere, o l'avviso sul massimo (errore).</summary>
    public StatusLine MultiHint { get; } = new();

    [ObservableProperty]
    public partial string Summary { get; private set; }

    [ObservableProperty]
    public partial bool IsSearching { get; private set; }

    [ObservableProperty]
    public partial bool ShowTimelineEmpty { get; private set; }

    [ObservableProperty]
    public partial bool ShowTimelineHint { get; private set; }

    [ObservableProperty]
    public partial bool ShowMultiHint { get; private set; }

    /// <summary>Il giorno dei risultati a video.</summary>
    public DateOnly ResultDay { get; private set; }

    public bool CanExport => Segments.Count > 0 && !IsSearching;

    public DateTime Today => _clock.GetLocalNow().Date;

    /// <summary>Le telecamere configurate, a ogni apertura della vista: le scelte di prima restano.</summary>
    public void LoadChannels(AppConfig config)
    {
        var previous = Channels.ToDictionary(c => c.Channel, c => c.IsSelected);
        Channels.Clear();
        foreach (var cam in config.Cameras.Where(c => c.Enabled).OrderBy(c => c.Position))
            Channels.Add(new ChannelChoice { Channel = cam.Channel, Name = cam.Name, IsSelected = previous.GetValueOrDefault(cam.Channel, true) });
        Status.Set(string.Empty);
    }

    public void SelectAll(bool selected)
    {
        foreach (var c in Channels) c.IsSelected = selected;
    }

    /// <summary>Il giorno spostato di <paramref name="days"/>, o null se finirebbe nel futuro.</summary>
    public DateTime? Shift(DateTime? day, int days)
    {
        var d = (day ?? Today).AddDays(days);
        return d.Date > Today ? null : d;
    }

    /// <summary>Annulla la ricerca in corso (uscita dalla vista).</summary>
    public void Cancel() => _cts?.Cancel();

    /// <summary>
    /// Cerca le registrazioni del giorno sulle telecamere scelte. Prima controlla che si possa:
    /// registratore configurato, almeno una telecamera, giorno non nel futuro.
    /// </summary>
    public async Task<SearchOutcome> SearchAsync(string? recorderAddress, DateTime? chosenDay, RecordingType types)
    {
        var day = (chosenDay ?? Today).Date;
        var selected = Channels.Where(c => c.IsSelected).Select(c => c.Channel).ToList();
        var problem = string.IsNullOrWhiteSpace(recorderAddress) ? "Registratore non configurato: le registrazioni si leggono da lì (Impostazioni)"
            : selected.Count == 0 ? "Seleziona almeno una telecamera"
            : day > Today ? "Il giorno scelto è nel futuro"
            : null;
        if (problem != null)
        {
            Status.Set(problem, error: true);
            return SearchOutcome.Invalid;
        }

        _cts?.Cancel();
        var cts = new CancellationTokenSource();
        _cts = cts;
        Segments.Clear();
        Timelines.Clear();
        IsSearching = true;
        Status.Set($"Ricerca in corso su {selected.Count} telecamere…");
        try
        {
            var names = Channels.ToDictionary(c => c.Channel, c => c.Name);
            var date = DateOnly.FromDateTime(day);
            var result = await _session().SearchRecordingsAsync(date, selected, types, names, cts.Token);
            if (cts.IsCancellationRequested) return SearchOutcome.Cancelled;
            Show(date, selected, names, result);
            return result.Count == 0 ? SearchOutcome.Empty : SearchOutcome.Found;
        }
        catch (OperationCanceledException)
        {
            Status.Set("Ricerca annullata");
            return SearchOutcome.Cancelled;
        }
        catch (NvrUnavailableException ex)
        {
            Log.Warning("Recordings", $"Ricerca non possibile: {ex.Reason}");
            ShowTimelineEmpty = false;
            Summary = ex.Message;
            Status.Set("Registrazioni non disponibili", error: true);
            return SearchOutcome.Unavailable;
        }
        catch (Exception ex) when (ExpectedFailures.IsDeviceRequest(ex))
        {
            Log.Error("Recordings", "Ricerca fallita", ex);
            Status.Set($"Errore: {ex.Message}", error: true);
            return SearchOutcome.Failed;
        }
        finally
        {
            if (ReferenceEquals(_cts, cts)) IsSearching = false;
        }
    }

    private void Show(DateOnly day, List<int> channels, Dictionary<int, string> names, List<RecordingSegment> result)
    {
        ResultDay = day;
        foreach (var s in result) Segments.Add(s);
        foreach (var ch in channels)
        {
            // Le spunte della ricerca precedente restano, sempre entro il massimo
            bool ticked = _together.Contains(ch) && Timelines.Count(r => r.IsMultiSelected) < MaxTogether;
            Timelines.Add(new TimelineRow { Channel = ch, Name = names[ch], Date = day, Segments = result.Where(s => s.Channel == ch).ToList(), IsMultiSelected = ticked });
        }
        ShowTimelineEmpty = Timelines.Count == 0;
        ShowTimelineHint = result.Count > 0;
        ShowMultiHint = result.Count > 0 && Timelines.Count > 1;
        UpdateMultiHint(tooMany: false);

        var total = TimeSpan.FromSeconds(result.Sum(s => s.Duration.TotalSeconds));
        var motion = result.Count(s => s.Type.HasFlag(RecordingType.Motion));
        var date = day.ToDateTime(TimeOnly.MinValue);
        Summary = result.Count == 0
            ? $"Nessuna registrazione il {date:dddd d MMMM yyyy}"
            : $"{date:dddd d MMMM yyyy}: {result.Count} intervalli, {FormatDuration(total)} registrati, {motion} con movimento";
        Status.Set(result.Count == 0 ? "Nessun risultato" : "Ricerca completata");
    }

    public static string FormatDuration(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes:D2} min" : $"{t.Minutes} min {t.Seconds:D2} s";

    // ------------------------------------------------------------------ più telecamere insieme

    /// <summary>
    /// La spunta di una riga è appena cambiata: la telecamera entra o esce da quelle riprodotte
    /// insieme. Oltre <see cref="MaxTogether"/> la spunta viene tolta e l'aiuto diventa un avviso.
    /// </summary>
    public void TogetherChanged(TimelineRow row)
    {
        bool tooMany = row.IsMultiSelected && Timelines.Count(r => r.IsMultiSelected) > MaxTogether;
        if (tooMany) row.IsMultiSelected = false;
        foreach (var r in Timelines)
        {
            if (r.IsMultiSelected) _together.Add(r.Channel);
            else _together.Remove(r.Channel);
        }
        UpdateMultiHint(tooMany);
    }

    private void UpdateMultiHint(bool tooMany)
    {
        int ticked = Timelines.Count(r => r.IsMultiSelected);
        var text = tooMany ? $"Si possono riprodurre insieme al massimo {MaxTogether} telecamere: togli la spunta a una per aggiungerne un'altra"
            : ticked > 1 ? $"{ticked} telecamere spuntate: clicca sulla barra di una di loro per riprodurle insieme"
            : $"Per riprodurre più telecamere insieme spuntane da 2 a {MaxTogether}, poi clicca sulla barra di una di loro";
        MultiHint.Set(text, tooMany);
    }

    /// <summary>
    /// Se la telecamera scelta va riprodotta insieme ad altre: solo se è fra le spuntate e ce n'è
    /// almeno un'altra. Insieme a lei le altre spuntate che hanno una registrazione
    /// nell'intervallo, fino al massimo. Null = riproduzione di lei sola; quando c'è un motivo da
    /// dire (dispositivo che non lo permette, nessun'altra con registrazioni) lo scrive nello stato.
    /// </summary>
    /// <param name="deviceSupportsTogether">Il dispositivo offre la riproduzione veloce del flusso secondario, che serve a riprodurne più insieme.</param>
    public TogetherPlan? PlanTogether(int channel, string name, DateTime start, DateTime stop, bool deviceSupportsTogether)
    {
        var ticked = Timelines.Where(r => r.IsMultiSelected).ToList();
        if (ticked.Count < 2 || ticked.All(r => r.Channel != channel)) return null;
        if (!deviceSupportsTogether)
        {
            Status.Set("La riproduzione di più telecamere insieme non è disponibile con questo dispositivo", error: true);
            return null;
        }

        var others = ticked.Where(r => r.Channel != channel).ToList();
        var recorded = others
            .Where(r => r.Segments.Any(s => s.EndDateTime > start && s.StartDateTime < stop))
            .Select(r => (r.Channel, r.Name))
            .Take(MaxTogether - 1)
            .ToList();
        if (recorded.Count == 0)
        {
            Status.Set("Le altre telecamere spuntate non hanno registrazioni in questo intervallo: riproduco solo questa");
            return null;
        }

        int left = others.Count - recorded.Count;
        return new TogetherPlan([(channel, name), .. recorded], left > 0 ? $" · {left} spuntate senza registrazione in questo intervallo" : string.Empty);
    }
}
