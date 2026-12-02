using System.Windows;
using System.Windows.Controls;
using CamelotView.Models;
using CamelotView.ViewModels;
using CamelotView.Windows;

namespace CamelotView.Controls;

/// <summary>
/// Vista «Disposizioni». Elenco, barra, azioni ed editor stanno in <see cref="LayoutsViewModel"/>;
/// qui restano la creazione del modello e le finestre modali che gli servono (conferma e nome).
/// </summary>
public partial class LayoutsView : UserControl
{
    public LayoutsView()
    {
        InitializeComponent();
    }

    /// <summary>Il modello della pagina, creato alla prima apertura.</summary>
    internal LayoutsViewModel? Model => DataContext as LayoutsViewModel;

    /// <summary>
    /// Entrando nella pagina: la prima volta crea il modello sulla configurazione e sullo stato del
    /// dal vivo, ogni volta rilegge l'elenco (un editor lasciato aperto si chiude senza salvare).
    /// </summary>
    public void Show(AppConfig config, Action save, LiveLayoutViewModel live)
    {
        if (Model == null)
            DataContext = new LayoutsViewModel(config, save, live, new LayoutsEffects(Confirm, AskName));
        Model!.Load();
    }

    private bool Confirm(string title, string question) =>
        MessageBox.Show(Window.GetWindow(this)!, question, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    private string? AskName(string title, string prompt, string suggested) =>
        PromptDialog.Ask(Window.GetWindow(this)!, title, prompt, suggested);
}
