using System.Windows;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Windows;

/// <summary>
/// Configurazione iniziale: il registratore (indirizzo, porte, credenziali), con ricerca in rete
/// e rilevamento dei canali. Campi, ricerca, prova e scrittura della configurazione stanno in
/// <see cref="FirstRunViewModel"/>, che scrive sull'AppConfig ricevuto; il salvataggio su file è
/// a carico del chiamante (solo se DialogResult == true). Qui restano la creazione del modello
/// con le sue dipendenze vere, il ponte della password (la <see cref="System.Windows.Controls.PasswordBox"/>
/// non si collega ai dati), l'avviso per l'indirizzo mancante e la chiusura con l'esito.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "Finestra WPF: nessuno chiama Dispose. Il modello (la ricerca in corso) viene rilasciato in OnClosed")]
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

    /// <summary>Ponte della password: la casella non si collega ai dati, il modello ne tiene una copia.</summary>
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

    // ---- Dipendenze vere del modello ----

    /// <summary>La sessione con il registratore della configurazione, senza accesso: lo fa la prima lettura.</summary>
    private static NvrApiService OpenRecorder(AppConfig config)
    {
        var api = new NvrApiService();
        api.Initialize(config.Nvr.Ip, config.Nvr.HttpPort, config.Nvr.Username, config.Nvr.Password);
        return api;
    }

    /// <summary>
    /// La ricerca dei dispositivi nella rete locale. Gli eventi del servizio arrivano dai thread
    /// del pool e passano ai <see cref="IProgress{T}"/> del modello, che li riportano sul thread
    /// dell'interfaccia. Un servizio per ricerca: i gestori spariscono con lui.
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
