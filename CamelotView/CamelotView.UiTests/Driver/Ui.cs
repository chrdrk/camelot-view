using System.Windows.Automation;

namespace CamelotView.UiTests;

/// <summary>
/// Comandi di UI Automation sui controlli del programma. Usano i «pattern» di UI Automation
/// (premere, selezionare, spuntare, scrivere), che non richiedono il fuoco né spostano il mouse:
/// le prove non disturbano chi sta usando il PC.
/// </summary>
public static class Ui
{
    public static void Invoke(this AutomationElement e) =>
        ((InvokePattern)e.GetCurrentPattern(InvokePattern.Pattern)).Invoke();

    public static void Select(this AutomationElement e) =>
        ((SelectionItemPattern)e.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();

    public static bool IsSelected(this AutomationElement e) =>
        ((SelectionItemPattern)e.GetCurrentPattern(SelectionItemPattern.Pattern)).Current.IsSelected;

    public static void Toggle(this AutomationElement e) =>
        ((TogglePattern)e.GetCurrentPattern(TogglePattern.Pattern)).Toggle();

    public static bool IsOn(this AutomationElement e) =>
        ((TogglePattern)e.GetCurrentPattern(TogglePattern.Pattern)).Current.ToggleState == ToggleState.On;

    /// <summary>Porta la casella nello stato voluto (spuntata o no).</summary>
    public static void SetChecked(this AutomationElement e, bool on)
    {
        if (e.IsOn() != on) e.Toggle();
    }

    public static void SetValue(this AutomationElement e, string value) =>
        ((ValuePattern)e.GetCurrentPattern(ValuePattern.Pattern)).SetValue(value);

    /// <summary>Il testo di un campo (ValuePattern) o, per un testo fisso, il suo nome.</summary>
    public static string Value(this AutomationElement e) =>
        e.TryGetCurrentPattern(ValuePattern.Pattern, out var p) ? ((ValuePattern)p).Current.Value : e.Current.Name;

    public static string Name(this AutomationElement e) => e.Current.Name;

    public static bool IsEnabled(this AutomationElement e) => e.Current.IsEnabled;

    /// <summary>
    /// Vero se il controllo occupa spazio a video. Un controllo nascosto (Collapsed) ha dimensioni
    /// nulle; uno solo fuori dalla parte visibile di una lista scorrevole no, e conta come mostrato.
    /// </summary>
    public static bool IsShown(this AutomationElement? e)
    {
        if (e == null) return false;
        try
        {
            var r = e.Current.BoundingRectangle;
            return !r.IsEmpty && r.Width > 0 && r.Height > 0;
        }
        catch (ElementNotAvailableException)
        {
            return false;
        }
    }

    public static AutomationElement? FindById(this AutomationElement root, string automationId) =>
        root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));

    public static AutomationElement? FindByName(this AutomationElement root, string name, ControlType? type = null)
    {
        Condition condition = new PropertyCondition(AutomationElement.NameProperty, name);
        if (type != null) condition = new AndCondition(condition, new PropertyCondition(AutomationElement.ControlTypeProperty, type));
        return root.FindFirst(TreeScope.Descendants, condition);
    }

    public static List<AutomationElement> FindAllOfType(this AutomationElement root, ControlType type) =>
        [.. root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, type)).Cast<AutomationElement>()];

    /// <summary>L'elemento selezionato di una casella a elenco, letto senza aprirla quando si può.</summary>
    public static string SelectedText(this AutomationElement combo)
    {
        if (combo.TryGetCurrentPattern(SelectionPattern.Pattern, out var p))
        {
            var selection = ((SelectionPattern)p).Current.GetSelection();
            if (selection.Length > 0) return selection[0].Current.Name;
        }
        return combo.TryGetCurrentPattern(ValuePattern.Pattern, out var v) ? ((ValuePattern)v).Current.Value : string.Empty;
    }

    /// <summary>Gli elementi di una casella a elenco: la apre, li legge e la richiude.</summary>
    public static List<string> ComboItems(this AutomationElement combo)
    {
        var expand = (ExpandCollapsePattern)combo.GetCurrentPattern(ExpandCollapsePattern.Pattern);
        expand.Expand();
        try
        {
            var items = Wait.ForValue(() =>
            {
                var found = combo.FindAllOfType(ControlType.ListItem);
                return found.Count > 0 ? found : null;
            }, TimeSpan.FromSeconds(3)) ?? [];
            return items.Select(i => i.Current.Name).ToList();
        }
        finally
        {
            expand.Collapse();
        }
    }

    /// <summary>Sceglie un elemento di una casella a elenco per nome: la apre, lo seleziona, la richiude.</summary>
    public static void ChooseComboItem(this AutomationElement combo, string itemName)
    {
        var expand = (ExpandCollapsePattern)combo.GetCurrentPattern(ExpandCollapsePattern.Pattern);
        expand.Expand();
        try
        {
            var item = Wait.ForValue(() => combo.FindByName(itemName, ControlType.ListItem), TimeSpan.FromSeconds(3));
            Assert.True(item != null, $"Nella casella «{combo.Current.AutomationId}» non c'è l'elemento «{itemName}»");
            item.Select();
        }
        finally
        {
            expand.Collapse();
        }
    }
}
