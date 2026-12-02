using System.Windows;
using CamelotView.Localization;

namespace CamelotView.Windows;

/// <summary>
/// Piccola finestra modale a tema per chiedere una stringa (es. il nome di una
/// disposizione). Sostituisce l'InputBox mancante in WPF senza dipendenze extra.
/// </summary>
public partial class PromptDialog : Window
{
    public string Value => InputBox.Text.Trim();

    internal PromptDialog(string title, string message, string initialValue)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        InputBox.Text = initialValue;
        Loaded += (_, _) =>
        {
            InputBox.Focus();
            InputBox.SelectAll();
        };
    }

    /// <summary>
    /// Mostra la finestra e restituisce il testo inserito, oppure null se annullata
    /// o lasciata vuota.
    /// </summary>
    public static string? Ask(Window owner, string title, string message, string initialValue = "")
    {
        var dialog = new PromptDialog(title, message, initialValue);
        if (owner.IsVisible)
            dialog.Owner = owner;
        return dialog.ShowDialog() == true ? dialog.Value : null;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(InputBox.Text))
        {
            ErrorText.Text = CommonText.EnterName;
            ErrorText.Visibility = Visibility.Visible;
            InputBox.Focus();
            return;
        }

        DialogResult = true;
    }
}
