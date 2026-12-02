using System.Windows;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Windows;

/// <summary>
/// First-run wizard: the recorder (address, ports, credentials), with network search
/// and detection of the channels. Fields, search, test and writing of the configuration live in
/// <see cref="FirstRunViewModel"/>, which writes on the AppConfig it receives; the save to file is
/// up to the caller (only if DialogResult == true). What remains here: the creation of the model
/// with its real dependencies, the password bridge (the <see cref="System.Windows.Controls.PasswordBox"/>
/// does not data-bind), the warning for the missing address and the close with the outcome.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "WPF window: nobody calls Dispose. The model (the search in progress) is released in OnClosed")]
public partial class FirstRunDialog : Window
{
    private readonly FirstRunViewModel _model;

    public FirstRunDialog(AppConfig config)
    {
        InitializeComponent();
        _model = new FirstRunViewModel(config, new FirstRunEffects(OpenRecorder, VideoConnectionCheck.CheckAsync, ScanNetworkAsync));
        DataContext = _model;
        PasswordBox.Password = _model.Password;
        _model.CloseRequested += Model_CloseRequested;
        _model.AddressMissing += Model_AddressMissing;
    }

    /// <summary>Password bridge: the box does not data-bind, the model keeps a copy of it.</summary>
    private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e) => _model.Password = PasswordBox.Password;

    private void Model_AddressMissing(object? sender, EventArgs e) =>
        MessageBox.Show(SetupText.AddressMissingMessage, SetupText.AddressMissingCaption, MessageBoxButton.OK, MessageBoxImage.Warning);

    private void Model_CloseRequested(object? sender, FirstRunClosingEventArgs e)
    {
        DialogResult = e.Saved;
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _model.CloseRequested -= Model_CloseRequested;
        _model.AddressMissing -= Model_AddressMissing;
        _model.Dispose();
        base.OnClosed(e);
    }

    // ---- Real dependencies of the model ----

    /// <summary>The session with the recorder of the configuration, without login: the first read does it.</summary>
    private static NvrApiService OpenRecorder(AppConfig config)
    {
        var api = new NvrApiService();
        api.Initialize(config.Nvr.Ip, config.Nvr.HttpPort, config.Nvr.Username, config.Nvr.Password);
        return api;
    }

    /// <summary>
    /// The search for devices in the local network. The events of the service come from the pool
    /// threads and pass to the model's <see cref="IProgress{T}"/>, which bring them back onto the UI
    /// thread. One service per search: the handlers disappear with it.
    /// </summary>
    private static Task ScanNetworkAsync(DiscoveryProgress progress, CancellationToken token)
    {
        var discovery = new DeviceDiscoveryService();
        discovery.DeviceFound += (_, device) => progress.DeviceFound.Report(device.Ip);
        discovery.ProgressChanged += (_, percent) => progress.Percent.Report(percent);
        discovery.StatusChanged += (_, status) => progress.Status.Report(status);
        return discovery.ScanSubnetAsync(token);
    }
}
