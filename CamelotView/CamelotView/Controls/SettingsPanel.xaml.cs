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
/// «Settings» view. Fields, validation, saving and commands live in
/// <see cref="SettingsViewModel"/>; what remains here is the creation of the model with its real
/// dependencies, the password bridge (the <see cref="PasswordBox"/> does not data-bind), the
/// file chooser window and the focus on the field to correct when "Save" is rejected.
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
    /// Event raised when the user closes the panel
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
    /// Loads the settings from the configuration (the configuration is not touched until the save)
    /// </summary>
    public void LoadSettings(AppConfig config)
    {
        _model.Load(config);
        NvrPasswordBox.Password = _model.NvrPassword;
    }

    /// <summary>
    /// Saves the settings into the configuration.
    /// Returns true if the NVR configuration (ip/ports/credentials/channels/template) has changed.
    /// </summary>
    public bool SaveToConfig(AppConfig config) => _model.SaveTo(config);

    /// <summary>Password bridge: the box does not data-bind, the model keeps a copy of it.</summary>
    private void NvrPasswordBox_PasswordChanged(object sender, RoutedEventArgs e) => _model.NvrPassword = NvrPasswordBox.Password;

    /// <summary>"Save" rejected: the tab of the field to correct is opened.</summary>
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

    // ---- Real dependencies of the model ----

    /// <summary>The session with the recorder of the configuration, without login: the first read does it.</summary>
    private static NvrApiService OpenRecorder(AppConfig config)
    {
        var api = new NvrApiService();
        api.Initialize(config.Nvr.Ip, config.Nvr.HttpPort, config.Nvr.Username, config.Nvr.Password);
        return api;
    }

    /// <summary>The diagnostics report in the log folder, with date and time in the name.</summary>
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
/// Arguments of the settings panel close event
/// </summary>
public class SettingsClosedEventArgs : EventArgs
{
    public bool SaveChanges { get; }

    /// <summary>
    /// True if the NVR configuration (ip/ports/credentials/channels/template) has changed.
    /// </summary>
    public bool NvrChanged { get; }

    /// <summary>True if the panel stays open: "Save" without going back to the live view.</summary>
    public bool StayOpen { get; }

    public SettingsClosedEventArgs(bool saveChanges, bool nvrChanged = false, bool stayOpen = false)
    {
        SaveChanges = saveChanges;
        NvrChanged = nvrChanged;
        StayOpen = stayOpen;
    }
}
