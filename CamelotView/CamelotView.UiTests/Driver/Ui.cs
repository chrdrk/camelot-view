using System.Windows.Automation;

namespace CamelotView.UiTests;

/// <summary>
/// UI Automation commands on the program's controls. They use the UI Automation "patterns"
/// (press, select, check, type), which need no focus and do not move the mouse:
/// the tests do not disturb whoever is using the PC.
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

    /// <summary>Brings the check box to the wanted state (checked or not).</summary>
    public static void SetChecked(this AutomationElement e, bool on)
    {
        if (e.IsOn() != on) e.Toggle();
    }

    public static void SetValue(this AutomationElement e, string value) =>
        ((ValuePattern)e.GetCurrentPattern(ValuePattern.Pattern)).SetValue(value);

    /// <summary>The text of a field (ValuePattern) or, for a static text, its name.</summary>
    public static string Value(this AutomationElement e) =>
        e.TryGetCurrentPattern(ValuePattern.Pattern, out var p) ? ((ValuePattern)p).Current.Value : e.Current.Name;

    public static string Name(this AutomationElement e) => e.Current.Name;

    public static bool IsEnabled(this AutomationElement e) => e.Current.IsEnabled;

    /// <summary>
    /// True if the control takes up space on screen. A hidden control (Collapsed) has zero
    /// size; one that is merely outside the visible part of a scrolling list does not, and counts as shown.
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

    /// <summary>The selected item of a combo box, read without opening it when possible.</summary>
    public static string SelectedText(this AutomationElement combo)
    {
        if (combo.TryGetCurrentPattern(SelectionPattern.Pattern, out var p))
        {
            var selection = ((SelectionPattern)p).Current.GetSelection();
            if (selection.Length > 0) return selection[0].Current.Name;
        }
        return combo.TryGetCurrentPattern(ValuePattern.Pattern, out var v) ? ((ValuePattern)v).Current.Value : string.Empty;
    }

    /// <summary>The items of a combo box: it opens it, reads them and closes it again.</summary>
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

    /// <summary>Chooses an item of a combo box by name: it opens it, selects it, closes it again.</summary>
    public static void ChooseComboItem(this AutomationElement combo, string itemName)
    {
        var expand = (ExpandCollapsePattern)combo.GetCurrentPattern(ExpandCollapsePattern.Pattern);
        expand.Expand();
        try
        {
            var item = Wait.ForValue(() => combo.FindByName(itemName, ControlType.ListItem), TimeSpan.FromSeconds(3));
            Assert.True(item != null, $"The combo box «{combo.Current.AutomationId}» has no item «{itemName}»");
            item.Select();
        }
        finally
        {
            expand.Collapse();
        }
    }
}
