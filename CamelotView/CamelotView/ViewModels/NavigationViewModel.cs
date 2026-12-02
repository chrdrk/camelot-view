using CommunityToolkit.Mvvm.ComponentModel;

namespace CamelotView.ViewModels;

/// <summary>Viste principali dell'applicazione, selezionate dalla barra laterale.</summary>
public enum AppView
{
    Live,
    Recordings,
    Device,
    Settings,
    Layouts
}

/// <summary>Un cambio di vista deciso: da quale si esce, in quale si entra.</summary>
public sealed record ViewChange(AppView From, AppView To);

/// <summary>
/// La vista attiva della finestra principale e le regole per cambiarla. Il cambio vero (fermare
/// il movimento, chiudere i riquadri, aprire l'altra vista, riaprire il movimento a TEARDOWN
/// finiti) è una sequenza ordinata e la esegue la finestra; qui si decide quale vista e se si
/// cambia. Una richiesta per la vista in cui si è già non cambia niente: così la barra laterale,
/// allineata dal codice, può far scattare i suoi eventi senza effetti.
///
/// Si crea e si usa dal thread dell'interfaccia.
/// </summary>
public sealed partial class NavigationViewModel : ObservableObject
{
    /// <summary>La vista a video. All'avvio è il dal vivo.</summary>
    [ObservableProperty]
    public partial AppView CurrentView { get; private set; }

    /// <summary>
    /// Chiede di passare a una vista. Ritorna il cambio da eseguire, oppure null se si è già lì;
    /// da qui in avanti <see cref="CurrentView"/> è la vista nuova.
    /// </summary>
    public ViewChange? Navigate(AppView target)
    {
        if (target == CurrentView) return null;
        var change = new ViewChange(CurrentView, target);
        CurrentView = target;
        return change;
    }

    /// <summary>
    /// La vista di un tasto funzione (F1 dal vivo, F2 registrazioni, F3 impostazioni, F4
    /// dispositivo, F5 disposizioni), o null. A tutto schermo la barra laterale è nascosta e i tasti non cambiano
    /// vista: l'utente resterebbe senza comandi.
    /// </summary>
    /// <param name="number">Il numero del tasto funzione (1 per F1).</param>
    /// <param name="fullscreen">Vero se la finestra è a tutto schermo.</param>
    public static AppView? ViewForFunctionKey(int number, bool fullscreen) => fullscreen ? null : number switch
    {
        1 => AppView.Live,
        2 => AppView.Recordings,
        3 => AppView.Settings,
        4 => AppView.Device,
        5 => AppView.Layouts,
        _ => null
    };

    /// <summary>Entrando a tutto schermo: il tutto schermo ha senso solo sul dal vivo. Null se ci si è già.</summary>
    public AppView? ViewForFullscreen() => CurrentView == AppView.Live ? null : AppView.Live;

    /// <summary>Uscendo dalle Impostazioni, salvando o annullando, si torna al dal vivo.</summary>
    public static AppView ViewAfterSettings => AppView.Live;

    /// <summary>
    /// La scritta della barra di stato entrando in una vista senza video. Per il dal vivo è vuota:
    /// lì la scrive la disposizione appena applicata.
    /// </summary>
    public static string Caption(AppView view) => view switch
    {
        AppView.Recordings => "Registrazioni: ricerca in sola lettura sull'NVR",
        AppView.Device => "Dispositivo: stato e configurazione dell'NVR in sola lettura",
        AppView.Settings => "Impostazioni",
        AppView.Layouts => "Disposizioni: forme, telecamere e barra del dal vivo",
        _ => string.Empty
    };
}
