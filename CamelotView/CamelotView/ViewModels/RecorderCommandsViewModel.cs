using System.IO;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CamelotView.ViewModels;

/// <summary>
/// I tre comandi delle Impostazioni che parlano con il registratore: «Test connessione»,
/// «Diagnostica NVR» e «Aggiorna dal registratore». Tutti in <b>sola lettura</b>, con i valori
/// scritti nei campi in quel momento (anche non salvati).
///
/// Uno alla volta (<see cref="IsBusy"/> li disattiva tutti): ognuno fa un accesso, e il
/// registratore accumula gli accessi senza un logout. La sessione si chiude sempre alla fine del
/// comando. Un comando che finisce dopo che le Impostazioni sono state ricaricate
/// (<see cref="Reset"/>: «Annulla» e riapertura) non scrive più niente: l'elenco appena caricato
/// non viene toccato da un test rimasto a metà.
///
/// Si usa dal thread dell'interfaccia, come <see cref="DeviceViewModel"/>.
/// </summary>
public sealed partial class RecorderCommandsViewModel : ObservableObject
{
    private readonly SettingsEffects _effects;
    private readonly CameraListViewModel _cameras;
    private readonly Func<AppConfig> _target;
    private int _visit;

    /// <param name="effects">Sessione con il registratore, verifica del video, rapporto e apertura di file.</param>
    /// <param name="cameras">L'elenco da riallineare al registratore.</param>
    /// <param name="target">
    /// Il registratore come risulta dai campi in quel momento: indirizzo, porte (80 e 554 se non
    /// valide), credenziali e modelli di URL del video.
    /// </param>
    public RecorderCommandsViewModel(SettingsEffects effects, CameraListViewModel cameras, Func<AppConfig> target)
    {
        _effects = effects;
        _cameras = cameras;
        _target = target;
    }

    /// <summary>L'esito di «Test connessione» e «Diagnostica NVR», nella scheda NVR.</summary>
    public OutcomeLine TestResult { get; } = new();

    /// <summary>Vero mentre uno dei tre comandi è in corso: tutti e tre restano disattivati.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestConnectionCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunDiagnosticsCommand))]
    [NotifyCanExecuteChangedFor(nameof(SyncFromRecorderCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>Le Impostazioni sono state ricaricate: esito vuoto, e un comando ancora in corso non scrive più.</summary>
    public void Reset()
    {
        _visit++;
        TestResult.Clear();
    }

    private bool CanRun() => !IsBusy;

    private bool IsCurrent(int visit) => visit == _visit;

    /// <summary>
    /// «Test connessione»: accesso, firmware, elenco dei canali (riallinea l'elenco del programma,
    /// vale da «Salva»), poi la verifica del video sul primo canale, che risponde anche quando
    /// l'interfaccia web non c'è.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task TestConnectionAsync()
    {
        var target = _target();
        if (string.IsNullOrEmpty(target.Nvr.Ip))
        {
            TestResult.Failed(SettingsText.EnterIpAddress);
            return;
        }

        var visit = _visit;
        IsBusy = true;
        TestResult.Progress(SettingsText.TestInProgress);
        try
        {
            using var api = _effects.OpenRecorder(target);
            var (success, message) = await api.TestConnectionAsync();
            if (success && IsCurrent(visit))
                message += await DescribeChannelsAsync(api, visit);
            if (!IsCurrent(visit)) return;

            if (success) TestResult.Succeeded(message);
            else TestResult.Failed(message);

            var video = await _effects.CheckVideo(target, _cameras.FirstChannel, CancellationToken.None);
            if (IsCurrent(visit)) TestResult.Append(Environment.NewLine + video);
        }
        catch (Exception ex) when (ExpectedFailures.IsDeviceRequest(ex))
        {
            Log.Warning("Settings", "Prova di connessione non riuscita", ex);
            if (IsCurrent(visit)) TestResult.Failed(TextLookup.Format(SettingsText.ErrorWithMessage, ex.Message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Canali letti (nomi reali e telecamere associate) e riallineamento dell'elenco, in coda all'esito del test.</summary>
    private async Task<string> DescribeChannelsAsync(NvrApiService api, int visit)
    {
        var channels = await api.GetChannelsAsync();
        if (channels.Count == 0 || !IsCurrent(visit)) return string.Empty;

        var bound = channels.Count(c => c.HasIpc);
        var text = bound > 0 && bound < channels.Count
            ? " — " + TextLookup.Format(SettingsText.ChannelsWithCamera, channels.Count, bound)
            : " — " + TextLookup.Format(SettingsText.ChannelsDetected, channels.Count);

        var plan = _cameras.ApplyRecorderChannels(channels, api.ChannelBindingsKnown);
        return text + " " + plan.Describe() + (plan.HasChanges ? " " + SettingsText.TakesEffectOnSave : string.Empty);
    }

    /// <summary>
    /// «Diagnostica NVR»: le letture del rapporto (nessuna modifica), il rapporto salvato nella
    /// cartella dei log e aperto con il programma associato.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunDiagnosticsAsync()
    {
        var target = _target();
        if (string.IsNullOrEmpty(target.Nvr.Ip))
        {
            TestResult.Failed(SettingsText.EnterIpAddress);
            return;
        }

        var visit = _visit;
        IsBusy = true;
        TestResult.Progress(SettingsText.DiagnosticsInProgress);
        try
        {
            string report;
            using (var api = _effects.OpenRecorder(target))
                report = await NvrDiagnostics.RunAsync(api);

            var path = await _effects.SaveDiagnosticsReport(report);
            Log.Info("Settings", $"Report diagnostica salvato: {path}");
            if (IsCurrent(visit)) TestResult.Succeeded(TextLookup.Format(SettingsText.ReportSaved, Path.GetFileName(path)));

            try
            {
                _effects.OpenWithShell(path);
            }
            catch (Exception ex) when (ExpectedFailures.IsProcessStart(ex))
            {
                Log.Warning("Settings", $"Apertura report fallita: {ex.Message}");
            }
        }
        catch (Exception ex) when (ExpectedFailures.IsDeviceRequest(ex) || ExpectedFailures.IsFileSystem(ex))
        {
            Log.Error("Settings", "Diagnostica fallita", ex);
            if (IsCurrent(visit)) TestResult.Failed(TextLookup.Format(SettingsText.ErrorWithMessage, ex.Message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// «Aggiorna dal registratore» nella scheda Telecamere: rilegge l'elenco dal registratore
    /// (un accesso, sola lettura) e lo applica all'elenco delle Impostazioni.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task SyncFromRecorderAsync()
    {
        _cameras.ClearError();
        var target = _target();
        if (string.IsNullOrEmpty(target.Nvr.Ip))
        {
            _cameras.ShowInfo(SettingsText.RecorderAddressMissing);
            return;
        }

        var visit = _visit;
        IsBusy = true;
        _cameras.ShowInfo(SettingsText.ReadingRecorderList);
        try
        {
            using var api = _effects.OpenRecorder(target);
            var info = await ReadAndApplyAsync(api, visit);
            if (IsCurrent(visit)) _cameras.ShowInfo(info);
        }
        catch (Exception ex) when (ExpectedFailures.IsDeviceRequest(ex))
        {
            Log.Warning("Settings", $"Lettura dell'elenco dal registratore non riuscita: {ex.Message}");
            if (IsCurrent(visit)) _cameras.ShowInfo(TextLookup.Format(SettingsText.ReadFailed, ex.Message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Accesso, elenco dei canali e riallineamento; ritorna la frase per l'utente.</summary>
    private async Task<string> ReadAndApplyAsync(NvrApiService api, int visit)
    {
        if (!await api.LoginAsync())
            return api.DescribeLoginFailure();

        var channels = await api.GetChannelsAsync();
        if (channels.Count == 0)
            return SettingsText.RecorderNoChannels;
        if (!IsCurrent(visit))
            return string.Empty;

        var plan = _cameras.ApplyRecorderChannels(channels, api.ChannelBindingsKnown);
        return plan.Describe() + (plan.HasChanges ? " " + SettingsText.TakesEffectOnSave : string.Empty);
    }
}
