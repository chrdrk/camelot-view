using System.Collections.ObjectModel;
using System.Globalization;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CamelotView.ViewModels;

/// <summary>
/// L'elenco delle telecamere nelle Impostazioni (scheda «Telecamere», più il «Numero canali» della
/// scheda NVR): la copia di lavoro, il riallineamento al registratore e gli «IP diretti». Tutto
/// resta qui finché non arriva «Salva» (<see cref="ApplyTo"/>): con «Annulla» non cambia niente.
/// </summary>
public sealed partial class CameraListViewModel : ObservableObject
{
    /// <summary>Nomi dei canali letti dal registratore con l'ultima lettura (canale → nome).</summary>
    private readonly Dictionary<int, string> _detectedNames = [];

    /// <summary>
    /// Indirizzi delle telecamere associate ai canali, letti dal registratore con l'ultima lettura
    /// (canale → IP). Servono a compilare gli «IP diretti».
    /// </summary>
    private readonly Dictionary<int, string> _detectedIps = [];

    public CameraListViewModel()
    {
        ChannelCount = string.Empty;
        Info = string.Empty;
        Error = string.Empty;
    }

    public ObservableCollection<CameraSettingsViewModel> Items { get; } = [];

    /// <summary>Il «Numero canali» scritto a mano: testo, letto con tolleranza al salvataggio.</summary>
    [ObservableProperty]
    public partial string ChannelCount { get; set; }

    /// <summary>Il messaggio sotto i pulsanti della scheda Telecamere.</summary>
    [ObservableProperty]
    public partial string Info { get; private set; }

    /// <summary>L'errore della scheda Telecamere (un IP diretto non valido); vuoto = nessuno.</summary>
    [ObservableProperty]
    public partial string Error { get; private set; }

    /// <summary>Il canale più basso in elenco, 1 se l'elenco è vuoto: è quello su cui si prova il video.</summary>
    public int FirstChannel => Items.Count > 0 ? Items.Min(c => c.Channel) : 1;

    /// <summary>Copia l'elenco della configurazione, nell'ordine della disposizione.</summary>
    public void Load(AppConfig config)
    {
        Items.Clear();
        foreach (var camera in config.Cameras.OrderBy(c => c.Position))
        {
            Items.Add(new CameraSettingsViewModel
            {
                Channel = camera.Channel,
                Name = camera.Name,
                Enabled = camera.Enabled,
                MotionDetectionEnabled = camera.MotionDetectionEnabled,
                Quality = camera.Quality,
                MotionSensitivity = camera.MotionSensitivity,
                DirectIp = camera.DirectIp,
                RecorderName = camera.RecorderName
            });
        }

        ChannelCount = config.Cameras.Count.ToString(CultureInfo.InvariantCulture);
        Info = string.Empty;
        Error = string.Empty;
        // I nomi letti restano (servono ai canali aggiunti dal numero), gli indirizzi no: come prima
        _detectedIps.Clear();
    }

    /// <summary>Mostra un messaggio sotto i pulsanti della scheda.</summary>
    public void ShowInfo(string text) => Info = text;

    public void ClearError() => Error = string.Empty;

    /// <summary>
    /// Vero se tutti gli IP diretti sono vuoti o indirizzi validi. Altrimenti l'errore nomina il
    /// primo canale sbagliato: finirebbe in un URL RTSP che non si apre mai.
    /// </summary>
    public bool ValidateDirectAddresses()
    {
        var bad = Items.FirstOrDefault(c => !SettingsInput.IsValidDirectAddress(c.DirectIp));
        Error = bad == null
            ? string.Empty
            : $"CH{bad.Channel}: «{bad.DirectIp.Trim()}» non è un indirizzo valido. Scrivi l'IP della telecamera (es. 192.168.1.50) o lascia vuoto per usare l'NVR.";
        return bad == null;
    }

    /// <summary>
    /// Vero se l'elenco dei canali è diverso da quello della configurazione: per numero scritto a
    /// mano (se valido) o per canali aggiunti e tolti dal riallineamento.
    /// </summary>
    public bool ChannelsDifferFrom(AppConfig config)
    {
        if (SettingsInput.TryParseChannelCount(ChannelCount, out var desired) && desired != config.Cameras.Count) return true;
        return !Items.Select(vm => vm.Channel).ToHashSet().SetEquals(config.Cameras.Select(c => c.Channel));
    }

    /// <summary>«Salva»: elenco, opzioni e numero di canali nella configurazione.</summary>
    public void ApplyTo(AppConfig config)
    {
        var edits = Items.Select(vm => new CameraEdit(vm.Channel, vm.Name, vm.RecorderName, vm.Enabled,
            vm.MotionDetectionEnabled, vm.Quality, vm.MotionSensitivity, vm.DirectIp)).ToList();
        CameraListEditor.Apply(config, edits, SettingsInput.TryParseChannelCount(ChannelCount, out var count) ? count : null, _detectedNames);
    }

    /// <summary>
    /// Riallinea l'elenco a quello letto dal registratore: aggiunge le telecamere nuove, toglie i
    /// canali rimasti senza telecamera, aggiorna i nomi che l'utente non ha cambiato. Ricorda
    /// nomi e indirizzi letti. Vale da «Salva», con «Annulla» non cambia niente.
    /// </summary>
    public CameraSyncPlan ApplyRecorderChannels(IReadOnlyList<ChannelInfo> channels, bool bindingsKnown)
    {
        _detectedNames.Clear();
        _detectedIps.Clear();
        foreach (var c in channels)
        {
            _detectedNames[c.Channel] = c.Name;
            if (!string.IsNullOrWhiteSpace(c.IpcIp))
                _detectedIps[c.Channel] = c.IpcIp.Trim();
        }

        var plan = CameraListSync.Plan(
            Items.Select(vm => new LocalCamera(vm.Channel, vm.Name, vm.RecorderName, vm.DirectIp)), channels, bindingsKnown);

        foreach (var vm in Items.Where(vm => plan.ToRemove.Contains(vm.Channel)).ToList())
            Items.Remove(vm);
        foreach (var added in plan.ToAdd)
            Items.Add(new CameraSettingsViewModel { Channel = added.Channel, Name = added.Name });
        foreach (var vm in Items)
        {
            if (plan.NewNames.TryGetValue(vm.Channel, out var name)) vm.Name = name;
            if (plan.RecorderNames.TryGetValue(vm.Channel, out var recorderName)) vm.RecorderName = recorderName;
        }

        // In ordine di canale: una telecamera aggiunta in mezzo alla numerazione non finisce in fondo
        var sorted = Items.OrderBy(vm => vm.Channel).ToList();
        for (int i = 0; i < sorted.Count; i++)
        {
            int from = Items.IndexOf(sorted[i]);
            if (from != i) Items.Move(from, i);
        }

        ChannelCount = Items.Count.ToString(CultureInfo.InvariantCulture);
        Log.Info("Settings", $"Elenco del registratore: +{plan.ToAdd.Count} -{plan.ToRemove.Count} " +
                          $"nomi {plan.NewNames.Count}, nomi lasciati {plan.KeptNames.Count}, canali noti {plan.BindingsKnown}");
        return plan;
    }

    /// <summary>
    /// «Compila IP diretti dall'NVR»: gli indirizzi che il registratore ha associato ai canali,
    /// letti dall'ultima lettura (qui non si apre un'altra sessione).
    /// </summary>
    [RelayCommand]
    private void FillDirectIps()
    {
        Error = string.Empty;
        if (_detectedIps.Count == 0)
        {
            Info = "Indirizzi non ancora letti: esegui «Test connessione» nella scheda NVR, poi torna qui.";
            return;
        }

        var filled = 0;
        foreach (var vm in Items)
        {
            if (_detectedIps.TryGetValue(vm.Channel, out var ip))
            {
                vm.DirectIp = ip;
                filled++;
            }
        }
        Info = $"{filled} telecamere compilate con gli indirizzi dell'NVR. Vale da «Salva».";
    }

    /// <summary>«Tutti via NVR»: tutti i canali tornano allo stream dall'NVR.</summary>
    [RelayCommand]
    private void ClearDirectIps()
    {
        Error = string.Empty;
        foreach (var vm in Items)
            vm.DirectIp = string.Empty;
        Info = "Tutti i canali tornano all'NVR. Vale da «Salva».";
    }
}
