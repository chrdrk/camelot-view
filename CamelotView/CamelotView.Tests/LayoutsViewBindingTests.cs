using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using CamelotView.Controls;
using CamelotView.Models;
using CamelotView.ViewModels;
using static CamelotView.Tests.BindingErrorTests;

namespace CamelotView.Tests;

/// <summary>
/// La pagina «Disposizioni» vera, creata su un thread STA con il tema del programma: nessun errore
/// nei collegamenti ai dati e controlli legati al modello. Solo gesti che non aprono finestre
/// (niente «Elimina» né «Salva la disposizione a video»). Nella collezione di
/// <see cref="BindingErrorTests"/>: l'applicazione WPF è una sola e le prove che la usano non
/// girano in parallelo.
/// </summary>
[Collection(WpfApplication)]
public class LayoutsViewBindingTests
{
    private int _saves;

    /// <summary>La pagina con il suo modello sulla configurazione di prova, misurata dopo ogni gesto di <paramref name="gestures"/>.</summary>
    private LayoutsView OpenPage(AppConfig config, out List<string> errors, params Action<LayoutsView>[] gestures)
    {
        UseTheme();
        var live = new LiveLayoutViewModel(config, () => _saves++);
        LayoutsView? view = null;
        errors = CollectBindingErrors(() =>
        {
            view = new LayoutsView();
            view.Show(config, () => _saves++, live);
            Measure(view);
            foreach (var gesture in gestures)
            {
                gesture(view);
                Measure(view);
            }
        });
        return view!;
    }

    private static void Measure(LayoutsView view)
    {
        view.Measure(new Size(1600, 1200));
        view.Arrange(new Rect(0, 0, 1600, 1200));
        view.UpdateLayout();
    }

    [Fact]
    public void L_elenco_non_ha_collegamenti_sbagliati_e_la_spunta_scrive_nella_barra() => UiThread.RunSta(() =>
    {
        var config = LayoutCatalogTests.Config();
        var view = OpenPage(config, out var errors,
            v => Named<ListBox>(v, "LayoutList").SelectedIndex = 4,     // la personalizzata «Cancello»: l'editor
            v => Named<ListBox>(v, "LayoutList").SelectedIndex = 0);    // la griglia: la spiegazione

        Assert.Empty(errors);
        var model = view.Model!;
        var list = Named<ListBox>(view, "LayoutList");
        Assert.Equal(7, list.Items.Count);
        Assert.Equal("Nella barra del dal vivo: 4 su 6", Named<TextBlock>(view, "BarSummaryText").Text);
        Assert.Equal(Visibility.Visible, Named<Border>(view, "InfoPanel").Visibility);
        Assert.Equal(Visibility.Collapsed, Named<Border>(view, "EditorPanel").Visibility);
        Assert.Equal(model.SelectedInfo, Named<TextBlock>(view, "SelectedInfoText").Text);

        // La spunta «Nella barra» di una riga scrive nella barra del file
        var row = (FrameworkElement)list.ItemContainerGenerator.ContainerFromItem(model.Entries.Single(e => e.Key == "custom:a1"));
        Assert.Equal("LayoutItem:custom:a1", AutomationProperties.GetAutomationId(row));
        var inBar = Assert.Single(Descendants<CheckBox>(row));
        Assert.Equal("LayoutInBar:custom:a1", AutomationProperties.GetAutomationId(inBar));
        inBar.IsChecked = true;
        Assert.Equal(["grid", "wide", "focus", "fullscreen", "custom:a1"], config.LayoutBar);
        Assert.Equal("Ctrl+5", model.Entries[4].Shortcut);
        Assert.Equal(1, _saves);
    });

    [Fact]
    public void L_editor_non_ha_collegamenti_sbagliati_e_lega_forma_e_posti_al_modello() => UiThread.RunSta(() =>
    {
        var config = LayoutCatalogTests.Config();
        var view = OpenPage(config, out var errors, v => Named<Button>(v, "NewLayoutButton").Command.Execute(null));

        Assert.Empty(errors);
        var editor = view.Model!.Editor!;
        Assert.Equal(Visibility.Visible, Named<Border>(view, "EditorPanel").Visibility);
        Assert.Equal(Visibility.Collapsed, Named<Border>(view, "InfoPanel").Visibility);
        Assert.Equal("Nuova disposizione", Named<TextBox>(view, "LayoutNameBox").Text);
        Assert.Equal(8, Named<ListBox>(view, "NormalShapesList").Items.Count);
        Assert.Equal(5, Named<ListBox>(view, "WideShapesList").Items.Count);
        Assert.Equal(editor.SelectedNormalShape, Named<ListBox>(view, "NormalShapesList").SelectedItem);
        Assert.Equal(4, Named<ItemsControl>(view, "SlotGrid").Items.Count);

        // Ciò che si sceglie nei controlli arriva al modello
        Named<TextBox>(view, "LayoutNameBox").Text = "Dai controlli";
        Assert.Equal("Dai controlli", editor.Name);
        Named<ListBox>(view, "WideShapesList").SelectedIndex = 0;
        Measure(view);
        Assert.Equal("w1+3", editor.Shape.Id);
        Assert.Null(Named<ListBox>(view, "NormalShapesList").SelectedItem);
        var combos = Descendants<ComboBox>(Named<ItemsControl>(view, "SlotGrid"));
        Assert.Equal(4, combos.Count);
        Assert.Equal("SlotCamera1", AutomationProperties.GetAutomationId(combos[0]));
        combos[3].SelectedItem = editor.Cameras.Single(c => c.Channel == 1);
        Assert.Equal([null, 2, 3, 1], editor.Channels);
        Assert.Equal(CameraChoice.Empty, combos[0].SelectedItem);

        Named<Button>(view, "EditorSaveButton").Command.Execute(null);
        Assert.Equal("Dai controlli", config.CustomLayouts[^1].Name);
        Assert.Equal("Disposizione «Dai controlli» salvata", Named<TextBlock>(view, "LayoutsMessageText").Text);
        Assert.Equal(1, _saves);
    });

    /// <summary>I controlli di quel tipo dentro un elemento, dopo la misura.</summary>
    private static List<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        var found = new List<T>();
        void Walk(DependencyObject node)
        {
            if (node is T match) found.Add(match);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Walk(VisualTreeHelper.GetChild(node, i));
        }
        Walk(root);
        return found;
    }
}
