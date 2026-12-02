using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Controls;

/// <summary>
/// Vista «Impostazioni». Campi, convalida, salvataggio e comandi stanno in
/// <see cref="SettingsViewModel"/>; qui restano la creazione del modello con le sue dipendenze
/// vere, il ponte della password (la <see cref="PasswordBox"/> non si collega ai dati), la
/// finestra di scelta del file e il fuoco sul campo da correggere quando «Salva» viene rifiutato.
/// </summary>
public partial class SettingsPanel : UserControl
{
    private readonly SettingsViewModel _model = new(new SettingsEffects(
        OpenRecorder,
        VideoConnectionCheck.CheckAsync,
        SaveDiagnosticsReportAsync,
        OpenWithShell,
        () => AutostartService.IsEnabled,
        enable => enable ? AutostartService.Enable() : AutostartService.Disable(),
        MotionSoundService.PlayPreview));

    /// <summary>
    /// Evento generato quando l'utente chiude il pannello
    /// </summary>
    public event EventHandler<SettingsClosedEventArgs>? SettingsClosed;

    public SettingsPanel()
    {
        InitializeComponent();
        DataContext = _model;
        _model.CloseRequested += (_, e) => SettingsClosed?.Invoke(this, new SettingsClosedEventArgs(e.Save, e.NvrChanged, e.StayOpen));
        _model.SaveRejected += Model_SaveRejected;
    }

    /// <summary>
    /// Carica le impostazioni dalla configurazione (la configurazione non viene toccata fino al salvataggio)
    /// </summary>
    public void LoadSettings(AppConfig config)
    {
        _model.Load(config);
        NvrPasswordBox.Password = _model.NvrPassword;
    }

    /// <summary>
    /// Salva le impostazioni nella configurazione.
    /// Ritorna true se la configurazione NVR (ip/porte/credenziali/canali/template) è cambiata.
    /// </summary>
    public bool SaveToConfig(AppConfig config) => _model.SaveTo(config);

    /// <summary>Ponte della password: la casella non si collega ai dati, il modello ne tiene una copia.</summary>
    private void NvrPasswordBox_PasswordChanged(object sender, RoutedEventArgs e) => _model.NvrPassword = NvrPasswordBox.Password;

    /// <summary>«Salva» rifiutato: si apre la scheda del campo da correggere.</summary>
    private void Model_SaveRejected(object? sender, SettingsRejectedEventArgs e)
    {
        if (e.Field == SettingsField.DirectIp)
        {
            SettingsTabs.SelectedItem = CamerasTab;
            return;
        }

        SettingsTabs.SelectedItem = StartupTab;
        ScheduledExitTimeBox.Focus();
        ScheduledExitTimeBox.SelectAll();
    }

    private void MotionSoundBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = SettingsText.SoundDialogTitle,
            Filter = SettingsText.SoundDialogFilter,
            CheckFileExists = true
        };
        var current = _model.SoundFile.Trim();
        if (current.Length > 0 && File.Exists(current))
            dialog.InitialDirectory = Path.GetDirectoryName(current);

        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            _model.ChooseSoundFile(dialog.FileName);
    }

    // ---- Dipendenze vere del modello ----

    /// <summary>La sessione con il registratore della configurazione, senza accesso: lo fa la prima lettura.</summary>
    private static NvrApiService OpenRecorder(AppConfig config)
    {
        var api = new NvrApiService();
        api.Initialize(config.Nvr.Ip, config.Nvr.HttpPort, config.Nvr.Username, config.Nvr.Password);
        return api;
    }

    /// <summary>Il rapporto di diagnostica nella cartella dei log, con data e ora nel nome.</summary>
    private static async Task<string> SaveDiagnosticsReportAsync(string report)
    {
        Directory.CreateDirectory(Log.LogDirectory);
        var path = Path.Combine(Log.LogDirectory, TextLookup.Format(SettingsText.ReportFileName,
            DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)));
        await File.WriteAllTextAsync(path, report);
        return path;
    }

    private static void OpenWithShell(string path) =>
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
}

/// <summary>
/// Argomenti evento chiusura pannello impostazioni
/// </summary>
public class SettingsClosedEventArgs : EventArgs
{
    public bool SaveChanges { get; }

    /// <summary>
    /// True se la configurazione NVR (ip/porte/credenziali/canali/template) è cambiata.
    /// </summary>
    public bool NvrChanged { get; }

    /// <summary>True se il pannello resta aperto: «Salva» senza tornare al dal vivo.</summary>
    public bool StayOpen { get; }

    public SettingsClosedEventArgs(bool saveChanges, bool nvrChanged = false, bool stayOpen = false)
    {
        SaveChanges = saveChanges;
        NvrChanged = nvrChanged;
        StayOpen = stayOpen;
    }
}
