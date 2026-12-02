using System.Windows;
using System.Windows.Controls;
using CamelotView.Models;
using CamelotView.ViewModels;
using CamelotView.Windows;

namespace CamelotView.Controls;

/// <summary>
/// "Layouts" view. List, bar, actions and editor live in <see cref="LayoutsViewModel"/>;
/// what remains here is the creation of the model and the modal windows it needs (confirmation and name).
/// </summary>
public partial class LayoutsView : UserControl
{
    public LayoutsView()
    {
        InitializeComponent();
    }

    /// <summary>The model of the page, created at the first opening.</summary>
    internal LayoutsViewModel? Model => DataContext as LayoutsViewModel;

    /// <summary>
    /// Entering the page: the first time it creates the model on the configuration and on the state of
    /// the live view, every time it rereads the list (an editor left open closes without saving).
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
