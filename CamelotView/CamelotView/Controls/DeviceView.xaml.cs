using System.Windows.Controls;
using System.Windows.Input;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Controls;

/// <summary>
/// Vista "Dispositivo": pannello di gestione dell'NVR in <b>sola lettura</b>. Sostituisce la web
/// UI del dispositivo (che richiede un plugin NPAPI morto) per vedere com'è configurato l'apparato.
/// Dati, stati e comandi stanno in <see cref="DeviceViewModel"/>; qui restano la creazione del
/// modello con le sue dipendenze vere e lo scorrimento della pagina.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "Controllo WPF: nessuno chiama Dispose. La sessione NVR viene rilasciata in OnHidden")]
public partial class DeviceView : UserControl
{
    private readonly DeviceViewModel _model = new(OpenSession, TimeProvider.System);

    public DeviceView()
    {
        InitializeComponent();
        DataContext = _model;
    }

    /// <summary>Entrata nella vista (la chiama MainWindow): avvia il caricamento, con un solo accesso.</summary>
    public void Initialize(AppConfig config) => _model.Activate(config);

    /// <summary>Uscita dalla vista (la chiama MainWindow): annulla il caricamento e rilascia la sessione.</summary>
    public void OnHidden() => _model.Deactivate();

    /// <summary>La sessione con il registratore della configurazione, senza accesso: lo fa la prima lettura.</summary>
    private static NvrApiService OpenSession(AppConfig config)
    {
        var api = new NvrApiService();
        api.Initialize(config.Nvr.Ip, config.Nvr.HttpPort, config.Nvr.Username, config.Nvr.Password);
        return api;
    }

    private void ContentScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        // Le tabelle interne non scorrono (sono a altezza piena): la rotellina
        // deve sempre muovere la pagina
        ContentScroll.ScrollToVerticalOffset(ContentScroll.VerticalOffset - e.Delta);
        e.Handled = true;
    }
}
