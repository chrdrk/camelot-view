using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using CamelotView.Localization;
using CamelotView.Services;

namespace CamelotView.Controls;

/// <summary>
/// The layout buttons in the bar of the live view: one per layout of the bar, with
/// thumbnail and name, and "More ▾" with the gallery of those that do not fit (it disappears if there
/// are none). It shows what it receives and tells which layout was chosen (<see cref="Chosen"/>):
/// the decisions belong to the model of the live view. The buttons are rebuilt only when the
/// layouts change; aligning the selection fires the choice of the one already on screen, which the
/// model ignores.
/// </summary>
public sealed class LayoutBar : StackPanel
{
    private readonly Button _more = new() { Margin = new Thickness(0, 0, 4, 0) };
    private List<LayoutEntry> _bar = [];
    private List<LayoutEntry> _others = [];

    /// <summary>A layout chosen by the user (or aligned from code): its key.</summary>
    public event EventHandler<string>? Chosen;

    public LayoutBar()
    {
        Orientation = Orientation.Horizontal;
        _more.SetResourceReference(StyleProperty, "Button.Default");
        _more.Name = "LayoutMoreButton";
        _more.ToolTip = LiveText.MoreButtonTooltip;
        _more.Click += (_, _) =>
        {
            if (_more.ContextMenu is not { } menu) return;
            menu.PlacementTarget = _more;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        };
    }

    /// <summary>The number of Ctrl+1 … Ctrl+9 (also from the numeric keypad), 0 for any other key.</summary>
    public static int ShortcutNumber(Key key, ModifierKeys modifiers)
    {
        if (modifiers != ModifierKeys.Control) return 0;
        if (key is >= Key.D1 and <= Key.D9) return key - Key.D1 + 1;
        return key is >= Key.NumPad1 and <= Key.NumPad9 ? key - Key.NumPad1 + 1 : 0;
    }

    /// <summary>Shows the layouts of the bar and of the gallery, with the one on screen selected.</summary>
    public void Show(IReadOnlyList<LayoutEntry> bar, IReadOnlyList<LayoutEntry> others, string activeKey)
    {
        if (!bar.SequenceEqual(_bar) || !others.SequenceEqual(_others)) Rebuild(bar, others);

        foreach (var radio in Children.OfType<RadioButton>())
            radio.IsChecked = LayoutCatalog.SameKey((string)radio.Tag, activeKey);

        var hidden = others.FirstOrDefault(e => LayoutCatalog.SameKey(e.Key, activeKey));
        _more.Content = hidden == null ? LiveText.MoreButton : TextLookup.Format(LiveText.MoreButtonWithActive, hidden.Name);
    }

    private void Rebuild(IReadOnlyList<LayoutEntry> bar, IReadOnlyList<LayoutEntry> others)
    {
        _bar = bar.ToList();
        _others = others.ToList();
        Children.Clear();

        for (int i = 0; i < bar.Count; i++)
        {
            var entry = bar[i];
            var radio = new RadioButton
            {
                GroupName = "LayoutBar",
                Tag = entry.Key,
                Content = Item(entry),
                ToolTip = TextLookup.Format(LiveText.LayoutButtonTooltip, entry.Name, entry.KindText.ToLowerInvariant(), i + 1),
            };
            radio.SetResourceReference(StyleProperty, "Toolbar.Radio");
            AutomationProperties.SetAutomationId(radio, entry.ButtonId);
            AutomationProperties.SetName(radio, entry.Name);
            radio.Checked += (_, _) => Chosen?.Invoke(this, entry.Key);
            Children.Add(radio);
        }

        var menu = new ContextMenu();
        foreach (var entry in others)
        {
            var item = new MenuItem
            {
                Header = entry.Name,
                Icon = new LayoutThumbnail { Preview = entry.Preview, Width = 20, Height = 14 },
            };
            AutomationProperties.SetAutomationId(item, "LayoutOther:" + entry.Key);
            item.Click += (_, _) =>
            {
                // With the mouse the menu closes by itself; chosen from UI Automation or from code it does not
                menu.IsOpen = false;
                Chosen?.Invoke(this, entry.Key);
            };
            menu.Items.Add(item);
        }
        _more.ContextMenu = menu;
        if (others.Count > 0) Children.Add(_more);
    }

    /// <summary>The content of a button: thumbnail and name.</summary>
    private static StackPanel Item(LayoutEntry entry)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new LayoutThumbnail { Preview = entry.Preview, Width = 22, Height = 15, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(new TextBlock { Text = entry.Name, VerticalAlignment = VerticalAlignment.Center });
        return content;
    }
}
