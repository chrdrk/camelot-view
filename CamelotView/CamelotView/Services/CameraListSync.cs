using System.Globalization;
using CamelotView.Localization;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>Una telecamera dell'elenco del programma, per quel che serve al confronto.</summary>
public readonly record struct LocalCamera(int Channel, string Name, string RecorderName, string DirectIp);

/// <summary>
/// Cosa cambia nell'elenco delle telecamere del programma per riallinearlo al registratore.
/// Chi lo applica decide quando: nelle Impostazioni vale solo da «Salva».
/// </summary>
public sealed class CameraSyncPlan
{
    /// <summary>Canali che sul registratore hanno una telecamera e nel programma mancano.</summary>
    public List<ChannelInfo> ToAdd { get; } = new();

    /// <summary>Canali del programma che sul registratore non hanno più una telecamera.</summary>
    public List<int> ToRemove { get; } = new();

    /// <summary>Canale → nome nuovo, dove il programma seguiva il nome del registratore.</summary>
    public Dictionary<int, string> NewNames { get; } = new();

    /// <summary>Canale → nome sul registratore, da ricordare per il prossimo confronto.</summary>
    public Dictionary<int, string> RecorderNames { get; } = new();

    /// <summary>Canale → (nome nel programma, nome sul registratore): nomi scelti dall'utente, lasciati.</summary>
    public Dictionary<int, (string Local, string Recorder)> KeptNames { get; } = new();

    /// <summary>Canale → (IP diretto nel programma, IP che risulta al registratore), quando sono diversi.</summary>
    public Dictionary<int, (string Local, string Recorder)> DirectIpMismatch { get; } = new();

    /// <summary>
    /// Falso quando il registratore non dice quali canali hanno una telecamera: in quel caso
    /// non si aggiunge né si toglie niente, si guardano solo i nomi.
    /// </summary>
    public bool BindingsKnown { get; init; }

    /// <summary>Vero se applicarlo cambia l'elenco o un nome.</summary>
    public bool HasChanges => ToAdd.Count > 0 || ToRemove.Count > 0 || NewNames.Count > 0;

    /// <summary>La frase per l'utente.</summary>
    public string Describe()
    {
        var sentences = new List<string>();

        if (ToAdd.Count > 0)
            sentences.Add(Format(SettingsText.SyncAdded, List(ToAdd.Select(c => Format(SettingsText.SyncChannelName, c.Channel, c.Name)))));
        if (ToRemove.Count > 0)
            sentences.Add(Format(SettingsText.SyncRemoved, List(ToRemove.Select(c => string.Create(CultureInfo.InvariantCulture, $"CH{c}")))));
        if (NewNames.Count > 0)
            sentences.Add(Format(SettingsText.SyncRenamed, List(NewNames.OrderBy(n => n.Key).Select(n => Format(SettingsText.SyncChannelName, n.Key, n.Value)))));

        if (!HasChanges)
            sentences.Add(SettingsText.SyncUnchanged);

        if (KeptNames.Count > 0)
            sentences.Add(Format(SettingsText.SyncKeptNames, List(KeptNames.OrderBy(n => n.Key).Select(n => Format(SettingsText.SyncKeptName, n.Key, n.Value.Local, n.Value.Recorder)))));
        if (DirectIpMismatch.Count > 0)
            sentences.Add(Format(SettingsText.SyncDirectIpMismatch, List(DirectIpMismatch.OrderBy(n => n.Key).Select(n => Format(SettingsText.SyncDirectIpItem, n.Key, n.Value.Local, n.Value.Recorder)))));
        if (!BindingsKnown)
            sentences.Add(SettingsText.SyncBindingsUnknown);

        return string.Join(" ", sentences);
    }

    // Numeri di canale e nomi: nessun formato che dipenda dalla cultura
    private static string Format(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);

    private static string List(IEnumerable<string> items) => string.Join(", ", items);
}

/// <summary>
/// Riallinea l'elenco delle telecamere del programma a quello del registratore dopo che sul
/// registratore è cambiato qualcosa (telecamera aggiunta, tolta, rinominata), senza rifare la
/// configurazione e senza perdere ciò che l'utente ha scelto nel programma: visibilità,
/// qualità, IP diretto e i nomi che ha cambiato a mano.
///
/// Solo confronto, niente rete: l'elenco del registratore lo legge <see cref="NvrApiService"/>.
/// </summary>
public static class CameraListSync
{
    /// <summary>Vero se il nome è quello generato dal programma («Camera N») o è vuoto.</summary>
    public static bool IsDefaultName(string? name, int channel) =>
        string.IsNullOrWhiteSpace(name) ||
        string.Equals(name.Trim(), $"Camera {channel}", StringComparison.OrdinalIgnoreCase);

    /// <param name="local">L'elenco del programma.</param>
    /// <param name="recorder">I canali letti dal registratore, con o senza telecamera.</param>
    /// <param name="bindingsKnown">
    /// Falso se il registratore non ha saputo dire quali canali hanno una telecamera
    /// (<see cref="NvrApiService.ChannelBindingsKnown"/>).
    /// </param>
    public static CameraSyncPlan Plan(IEnumerable<LocalCamera> local, IReadOnlyList<ChannelInfo> recorder, bool bindingsKnown)
    {
        var cameras = local.ToList();
        var bound = recorder.Where(c => c.HasIpc).ToDictionary(c => c.Channel);

        // Nessun canale con una telecamera di rete: è un registratore che non la dichiara (per
        // esempio con ingressi analogici), non un registratore vuoto. Togliere tutto sarebbe un danno.
        var plan = new CameraSyncPlan { BindingsKnown = bindingsKnown && bound.Count > 0 };

        if (plan.BindingsKnown)
            PlanChannels(plan, cameras, bound);

        var byChannel = recorder.ToDictionary(c => c.Channel);
        foreach (var camera in cameras)
        {
            if (plan.ToRemove.Contains(camera.Channel) || !byChannel.TryGetValue(camera.Channel, out var channel))
                continue;

            PlanName(plan, camera, channel);

            var direct = (camera.DirectIp ?? string.Empty).Trim();
            var recorderIp = (channel.IpcIp ?? string.Empty).Trim();
            if (direct.Length > 0 && recorderIp.Length > 0 && !string.Equals(direct, recorderIp, StringComparison.OrdinalIgnoreCase))
                plan.DirectIpMismatch[camera.Channel] = (direct, recorderIp);
        }

        return plan;
    }

    /// <summary>Telecamere da aggiungere e canali da togliere, quando il registratore dice quali canali usa.</summary>
    private static void PlanChannels(CameraSyncPlan plan, List<LocalCamera> cameras, Dictionary<int, ChannelInfo> bound)
    {
        var known = cameras.Select(c => c.Channel).ToHashSet();
        foreach (var channel in bound.Values.Where(c => !known.Contains(c.Channel)).OrderBy(c => c.Channel))
        {
            bool named = !IsDefaultName(channel.Name, channel.Channel);
            plan.ToAdd.Add(new ChannelInfo
            {
                Channel = channel.Channel,
                Name = named ? channel.Name.Trim() : $"Camera {channel.Channel}",
                IpcIp = channel.IpcIp
            });
            if (named) plan.RecorderNames[channel.Channel] = channel.Name.Trim();
        }

        // Una telecamera con l'IP diretto ha la sua sorgente: resta anche se il canale è libero
        foreach (var camera in cameras.Where(c => !bound.ContainsKey(c.Channel) && string.IsNullOrWhiteSpace(c.DirectIp)))
            plan.ToRemove.Add(camera.Channel);
        plan.ToRemove.Sort();
    }

    /// <summary>
    /// Il nome di una telecamera già in elenco: segue il registratore finché l'utente non ne sceglie
    /// uno suo, cioè se non l'ha mai toccato («Camera N») o è ancora uguale all'ultimo letto di là.
    /// </summary>
    private static void PlanName(CameraSyncPlan plan, LocalCamera camera, ChannelInfo channel)
    {
        var recorderName = (channel.Name ?? string.Empty).Trim();
        if (IsDefaultName(recorderName, camera.Channel)) return;

        plan.RecorderNames[camera.Channel] = recorderName;

        var localName = (camera.Name ?? string.Empty).Trim();
        if (string.Equals(localName, recorderName, StringComparison.Ordinal)) return;

        bool follows = IsDefaultName(localName, camera.Channel) ||
                       (!string.IsNullOrWhiteSpace(camera.RecorderName) &&
                        string.Equals(localName, camera.RecorderName.Trim(), StringComparison.Ordinal));
        if (follows) plan.NewNames[camera.Channel] = recorderName;
        else plan.KeptNames[camera.Channel] = (localName, recorderName);
    }
}
