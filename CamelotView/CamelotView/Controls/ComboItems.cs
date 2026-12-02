using System.Windows.Controls;

namespace CamelotView.Controls;

/// <summary>The items of a combo box filled from code: text in the content, value in the Tag.</summary>
public static class ComboItems
{
    /// <summary>Rebuilds the items of a list only if they have changed (text and value in the Tag).</summary>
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
    /// Selects the item with that value. It does not fall back on another item: it would choose it
    /// as if the user had chosen it.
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
