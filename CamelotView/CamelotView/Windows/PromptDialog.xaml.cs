using System.Windows;
using CamelotView.Localization;

namespace CamelotView.Windows;

/// <summary>
/// Small themed modal window to ask for a string (e.g. the name of a
/// layout). It replaces the InputBox missing in WPF without extra dependencies.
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
    /// Shows the window and returns the text entered, or null if cancelled
    /// or left empty.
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
