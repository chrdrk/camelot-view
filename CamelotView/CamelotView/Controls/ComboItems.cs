using System.Windows.Controls;

namespace CamelotView.Controls;

/// <summary>Le voci di una casella a elenco riempita dal codice: testo nel contenuto, valore nel Tag.</summary>
public static class ComboItems
{
    /// <summary>Rifà le voci di un elenco solo se sono cambiate (testo e valore nel Tag).</summary>
    public static void Fill(ComboBox combo, List<(string Label, object? Value)> items)
    {
        bool same = combo.Items.Count == items.Count
            && items.Select((item, i) => combo.Items[i] is ComboBoxItem existing
                                         && Equals(existing.Content, item.Label) && Equals(existing.Tag, item.Value)).All(x => x);
        if (same) return;

        combo.Items.Clear();
        foreach (var (label, value) in items)
            combo.Items.Add(new ComboBoxItem { Content = label, Tag = value });
    }

    /// <summary>
    /// Seleziona la voce con quel valore. Non ripiega su un'altra voce: la sceglierebbe come se
    /// l'avesse scelta l'utente.
    /// </summary>
    public static void Select(ComboBox combo, object? value)
    {
        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboBoxItem item && Equals(item.Tag, value))
            {
                combo.SelectedIndex = i;
                return;
            }
        }
    }
}
