using System.Collections.ObjectModel;
using System.Globalization;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CamelotView.ViewModels;

/// <summary>
/// La pagina «Dispositivo»: stato e configurazione del registratore in <b>sola lettura</b>
/// (dispositivo, rete e ora, dischi, canali, piani di registrazione, movimento, utenti, sessioni).
///
/// Ciclo di vita: <see cref="Activate"/> all'entrata nella vista, <see cref="Deactivate"/> all'uscita.
/// Una sola sessione con il registratore — quindi un solo accesso — per visita, riusata da
/// «Aggiorna» e rilasciata all'uscita: il registratore accumula gli accessi e non ha un logout.
///
/// Si crea e si usa dal thread dell'interfaccia: dopo ogni <c>await</c> si torna lì, quindi le
/// raccolte e gli stati si toccano sempre da un thread solo. Niente <c>ConfigureAwait(false)</c> qui.
/// </summary>
public sealed partial class DeviceViewModel : ObservableObject, IDisposable
{
    private readonly Func<AppConfig, NvrApiService> _openSession;
    private readonly TimeProvider _clock;
    private AppConfig? _config;
    private NvrApiService? _api;
    private CancellationTokenSource? _cts;

    /// <param name="openSession">Crea la sessione con il registratore della configurazione, già inizializzata e senza accesso fatto.</param>
    /// <param name="clock">L'orologio per «Aggiornato alle…» e per lo scostamento dell'ora del dispositivo.</param>
    public DeviceViewModel(Func<AppConfig, NvrApiService> openSession, TimeProvider clock)
    {
        _openSession = openSession;
        _clock = clock;
    }

    public ObservableCollection<InfoRow> DeviceRows { get; } = [];
    public ObservableCollection<InfoRow> NetworkRows { get; } = [];
    public ObservableCollection<DiskRow> DiskRows { get; } = [];
    public ObservableCollection<ChannelRow> ChannelRows { get; } = [];
    public ObservableCollection<PlanRow> PlanRows { get; } = [];
    public ObservableCollection<MotionRow> MotionRows { get; } = [];
    public ObservableCollection<UserRow> UserRows { get; } = [];
    public ObservableCollection<SessionRow> SessionRows { get; } = [];

    /// <summary>Il messaggio in alto a destra: lettura in corso, ora dell'ultimo aggiornamento o motivo di un errore.</summary>
    public StatusLine GlobalStatus { get; } = new();

    public StatusLine DeviceStatus { get; } = new();
    public StatusLine NetworkStatus { get; } = new();
    public StatusLine DisksStatus { get; } = new();
    public StatusLine ChannelsStatus { get; } = new();
    public StatusLine PlansStatus { get; } = new();
    public StatusLine MotionStatus { get; } = new();
    public StatusLine UsersStatus { get; } = new();
    public StatusLine SessionsStatus { get; } = new();

    /// <summary>Vero mentre un caricamento è in corso: «Aggiorna» resta disattivato.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    public partial bool IsLoading { get; private set; }

    private StatusLine[] CardStatuses =>
        [DeviceStatus, NetworkStatus, DisksStatus, ChannelsStatus, PlansStatus, MotionStatus, UsersStatus, SessionsStatus];

    private static void Trace(string message) => Log.Info("Device", message);

    /// <summary>Entrata nella vista: legge tutto dal registratore della configurazione data.</summary>
    public void Activate(AppConfig config)
    {
        _config = config;
        RefreshCommand.Execute(null);
    }

    /// <summary>
    /// Uscita dalla vista: annulla il caricamento in corso e rilascia la sessione con il
    /// registratore (la prossima visita farà un nuovo accesso).
    /// </summary>
    public void Deactivate()
    {
        _cts?.Cancel();
        if (_api != null)
        {
            Trace("Vista chiusa: sessione NVR rilasciata");
            _api.Dispose();
            _api = null;
        }
        IsLoading = false;
    }

    public void Dispose()
    {
        Deactivate();
        _cts?.Dispose();
        _cts = null;
    }

    private bool CanRefresh() => !IsLoading;

    /// <summary>
    /// «Aggiorna»: rilegge tutte le schede, nell'ordine della pagina, con la sessione della visita.
    /// Un caricamento superato (vista chiusa, o riaperta nel frattempo) smette di scrivere e non
    /// tocca lo stato di quello nuovo.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRefresh), AllowConcurrentExecutions = true)]
    private async Task RefreshAsync()
    {
        if (_config == null || IsLoading) return;

        if (string.IsNullOrWhiteSpace(_config.Nvr.Ip))
        {
            foreach (var status in CardStatuses) status.Set(DeviceText.StatusNotConfigured, error: true);
            GlobalStatus.Set(DeviceText.GlobalNotConfigured, error: true);
            return;
        }

        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        IsLoading = true;

        foreach (var status in CardStatuses) status.Set(DeviceText.StatusLoading);
        GlobalStatus.Set(TextLookup.Format(DeviceText.GlobalReading, _config.Nvr.Ip));

        // Un solo accesso per visita: l'NVR accumula le sessioni e non ha logout
        var api = _api ??= _openSession(_config);

        try
        {
            await LoadCardsAsync(api, _config, cts.Token);
        }
        catch (Exception ex) when (ExpectedFailures.IsDeviceRequest(ex))
        {
            // Un caricamento superato fallisce perché gli è stata tolta la sessione: non deve
            // scrivere sopra lo stato di quello nuovo
            if (!IsCurrent(cts)) { Log.Debug("Device", $"Caricamento superato, interrotto: {ex.Message}"); return; }
            Log.Error("Device", "Caricamento fallito", ex);
            GlobalStatus.Set(TextLookup.Format(DeviceText.GlobalError, ex.Message), error: true);
        }
        finally
        {
            if (ReferenceEquals(_cts, cts)) IsLoading = false;
        }
    }

    private bool IsCurrent(CancellationTokenSource cts) => ReferenceEquals(_cts, cts) && !cts.IsCancellationRequested;

    private async Task LoadCardsAsync(NvrApiService api, AppConfig config, CancellationToken ct)
    {
        var started = _clock.GetTimestamp();
        if (!await LoadDeviceCardAsync(api, config, ct)) return;

        // Una scheda alla volta, nello stesso ordine della pagina; a ogni passo si smette se la
        // vista è stata chiusa o ricaricata
        var channels = new List<ChannelInfo>();
        Func<Task>[] cards =
        [
            () => LoadNetworkCardAsync(api, ct),
            () => LoadUsersCardAsync(api, ct),
            () => LoadDisksCardAsync(api, ct),
            async () => channels = await LoadChannelsCardAsync(api, ct),
            () => LoadSessionsCardAsync(api, ct),
            () => LoadPlansCardAsync(api, channels, ct),
            () => LoadMotionCardAsync(api, channels, ct),
        ];
        foreach (var card in cards)
        {
            if (ct.IsCancellationRequested) return;
            await card();
        }
        if (ct.IsCancellationRequested) return;

        var seconds = _clock.GetElapsedTime(started).TotalSeconds;
        GlobalStatus.Set(TextLookup.Format(DeviceText.GlobalUpdated, _clock.GetLocalNow(), seconds));
        Trace($"Caricamento completato in {seconds:F1} s");
    }

    /// <summary>Scheda «Dispositivo». Ritorna false se l'accesso al registratore non riesce.</summary>
    private async Task<bool> LoadDeviceCardAsync(NvrApiService api, AppConfig config, CancellationToken ct)
    {
        var info = await api.GetDeviceInfoAsync();
        if (ct.IsCancellationRequested) return false;

        if (info == null)
        {
            foreach (var status in CardStatuses) status.Set(DeviceText.StatusNotAvailable, error: true);
            GlobalStatus.Set(api.DescribeLoginFailure(), error: true);
            Trace("Login fallito: nessun dato disponibile");
            return false;
        }

        var sys = await new NvrDeviceReader(api).GetSystemInfoAsync();
        if (ct.IsCancellationRequested) return false;

        Replace(DeviceRows, DeviceSummary.DeviceRows($"{config.Nvr.Ip}:{config.Nvr.HttpPort}", info, sys)
            .Select(r => new InfoRow(r.Label, r.Value)));
        Trace($"Firmware dichiarato «{sys?.SoftwareVersion}» «{sys?.VersionDescription}» → {FirmwareCompatibility.ForRecorder(sys?.SoftwareVersion).Level}");

        DeviceStatus.Set("");
        return true;
    }

    private async Task LoadNetworkCardAsync(NvrApiService api, CancellationToken ct)
    {
        var reader = new NvrDeviceReader(api);
        var net = await reader.GetNetworkInfoAsync();
        if (ct.IsCancellationRequested) return;
        var time = await reader.GetTimeInfoAsync();
        if (ct.IsCancellationRequested) return;

        Replace(NetworkRows, DeviceSummary.NetworkRows(net, time, _clock.GetLocalNow().DateTime)
            .Select(r => new InfoRow(r.Label, r.Value)));

        var missing = DeviceSummary.NetworkStatus(net, time);
        NetworkStatus.Set(missing, error: missing.Length > 0);
    }

    private async Task LoadUsersCardAsync(NvrApiService api, CancellationToken ct)
    {
        var users = await new NvrDeviceReader(api).GetUserAccountsAsync();
        if (ct.IsCancellationRequested) return;

        UserRows.Clear();
        if (users == null)
        {
            UsersStatus.Set(DeviceText.UsersNotAvailable, error: true);
            return;
        }

        foreach (var u in users)
            UserRows.Add(new UserRow { UserName = u.UserName, Role = u.RoleName });
        UsersStatus.Set(TextLookup.Format(DeviceText.UsersCount, users.Count));
    }

    private async Task LoadDisksCardAsync(NvrApiService api, CancellationToken ct)
    {
        var disks = await api.GetDisksAsync();
        if (ct.IsCancellationRequested) return;

        DiskRows.Clear();
        if (disks.Count == 0)
        {
            DisksStatus.Set(DeviceText.DisksNotReported, error: true);
            return;
        }

        var slot = 0;
        foreach (var d in disks)
        {
            DiskRows.Add(new DiskRow
            {
                // HDNo non è affidabile come numero di slot (vale 0 anche sul secondo
                // alloggiamento): si numera per posizione nell'elenco
                Title = TextLookup.Format(DeviceText.DiskTitle, ++slot),
                Detail = DeviceSummary.DiskDetail(d),
                StateText = DeviceSummary.DiskState(d),
                UsedMb = DeviceSummary.UsedMb(d),
                FreeMb = Math.Max(0, d.FreeMb)
            });
        }
        DisksStatus.Set(DeviceSummary.DisksStatus(disks));
    }

    private async Task<List<ChannelInfo>> LoadChannelsCardAsync(NvrApiService api, CancellationToken ct)
    {
        var channels = await api.GetChannelsAsync();
        if (ct.IsCancellationRequested) return channels;

        var bound = channels.Where(c => c.HasIpc).ToList();
        Replace(ChannelRows, bound.Select(c => new ChannelRow
        {
            Channel = c.Channel,
            Name = c.Name,
            Ip = c.IpcIp ?? "—",
            Port = c.IpcPort > 0 ? c.IpcPort.ToString(CultureInfo.InvariantCulture) : "—",
            Protocol = DeviceSummary.Protocol(c.IpcProtocol),
            Mac = string.IsNullOrWhiteSpace(c.IpcMac) ? "—" : c.IpcMac
        }));

        if (channels.Count == 0)
            ChannelsStatus.Set(DeviceText.ChannelsNotAvailable, error: true);
        else
            ChannelsStatus.Set(TextLookup.Format(DeviceText.CamerasOnChannels, bound.Count, channels.Count));
        return channels;
    }

    private async Task LoadPlansCardAsync(NvrApiService api, List<ChannelInfo> channels, CancellationToken ct)
    {
        PlanRows.Clear();
        var bound = channels.Where(c => c.HasIpc).ToList();
        if (bound.Count == 0)
        {
            PlansStatus.Set(DeviceText.NoChannelWithCamera);
            return;
        }

        var failed = 0;
        foreach (var c in bound)
        {
            if (ct.IsCancellationRequested) return;
            PlansStatus.Set(TextLookup.Format(DeviceText.ChannelProgress, c.Channel, bound.Count));

            var plan = await new NvrDeviceReader(api).GetRecordPlanAsync(c.Channel);
            if (ct.IsCancellationRequested) return;

            if (plan == null) failed++;
            PlanRows.Add(new PlanRow
            {
                Channel = c.Channel,
                Name = c.Name,
                Mode = plan?.ModeName ?? DeviceText.NotRead,
                Schedule = plan == null ? "—" : DeviceSummary.Schedule(plan),
                PrePost = plan == null ? "—" : $"{plan.PreRecordTime} s / {plan.PostRecordTime} s"
            });
        }
        PlansStatus.Set(DeviceSummary.ChannelsRead(bound.Count, failed));
    }

    private async Task LoadMotionCardAsync(NvrApiService api, List<ChannelInfo> channels, CancellationToken ct)
    {
        MotionRows.Clear();
        var bound = channels.Where(c => c.HasIpc).ToList();
        if (bound.Count == 0)
        {
            MotionStatus.Set(DeviceText.NoChannelWithCamera);
            return;
        }

        var failed = 0;
        foreach (var c in bound)
        {
            if (ct.IsCancellationRequested) return;
            MotionStatus.Set(TextLookup.Format(DeviceText.ChannelProgress, c.Channel, bound.Count));

            var motion = await api.GetMotionParamsAsync(c.Channel);
            if (ct.IsCancellationRequested) return;

            if (motion == null) failed++;
            MotionRows.Add(new MotionRow
            {
                Channel = c.Channel,
                Name = c.Name,
                Enabled = motion == null ? DeviceText.NotRead : motion.Enabled ? DeviceText.Enabled : DeviceText.Disabled,
                Sensitivity = motion?.Sensitivity.ToString(CultureInfo.InvariantCulture) ?? "—",
                Area = motion == null ? "—" : DeviceSummary.MotionArea(motion)
            });
        }
        MotionStatus.Set(DeviceSummary.ChannelsRead(bound.Count, failed));
    }

    private async Task LoadSessionsCardAsync(NvrApiService api, CancellationToken ct)
    {
        var users = await api.GetOnlineUsersAsync();
        if (ct.IsCancellationRequested) return;

        SessionRows.Clear();
        if (users.Count == 0)
        {
            SessionsStatus.Set(DeviceText.NoSessionsReported);
            return;
        }

        foreach (var (origin, count, names, lastLogin) in DeviceSummary.SessionGroups(users))
            SessionRows.Add(new SessionRow { Origin = origin, Count = count, Users = names, LastLogin = lastLogin });
        SessionsStatus.Set(TextLookup.Format(DeviceText.SessionsFromOrigins, users.Count, SessionRows.Count));
    }

    private static void Replace<T>(ObservableCollection<T> rows, IEnumerable<T> items)
    {
        rows.Clear();
        foreach (var item in items) rows.Add(item);
    }
}
