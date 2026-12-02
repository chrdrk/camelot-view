using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CamelotView.Controls;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;
using static CamelotView.Tests.BindingErrorTests;

namespace CamelotView.Tests;

/// <summary>
/// Disegna su file le pagine senza video, con dati inventati e senza aprire finestre: serve a
/// guardarne l'aspetto dopo una modifica e a fare le immagini della documentazione. A richiesta:
/// gira solo se la variabile d'ambiente <c>CAMELOTVIEW_RENDER_DIR</c> indica la cartella dove
/// scrivere i PNG; altrimenti non fa niente.
/// </summary>
[Collection(WpfApplication)]
public class RenderedPagesTests
{
    private static string? OutputFolder => Environment.GetEnvironmentVariable("CAMELOTVIEW_RENDER_DIR");

    [Fact]
    public void La_pagina_Disposizioni_si_disegna_su_file() => UiThread.RunSta(() =>
    {
        if (string.IsNullOrWhiteSpace(OutputFolder)) return;
        UseTheme();

        var config = LayoutCatalogTests.Config();
        var live = new LiveLayoutViewModel(config, () => { });

        var list = new LayoutsView();
        list.Show(config, () => { }, live);
        Save(list, "disposizioni-elenco.png");

        var editor = new LayoutsView();
        editor.Show(config, () => { }, live);
        Layout(editor);
        Named<Button>(editor, "NewLayoutButton").Command.Execute(null);
        Layout(editor);
        Named<ListBox>(editor, "NormalShapesList").SelectedIndex = 6;   // una forma con il riquadro grande
        Save(editor, "disposizioni-editor.png");

        var bar = new LayoutBar();
        bar.Show(LayoutCatalog.BarEntries(config), LayoutCatalog.OtherEntries(config), "grid");
        Save(bar, "barra-disposizioni.png", 1400, 60);
    });

    private static void Layout(FrameworkElement view, int width = 1600, int height = 1000)
    {
        view.Measure(new Size(width, height));
        view.Arrange(new Rect(0, 0, width, height));
        view.UpdateLayout();
    }

    private static void Save(FrameworkElement view, string name, int width = 1600, int height = 1000)
    {
        var frame = new Border { Background = (Brush)Application.Current.Resources["Brush.Bg.Window"], Child = view };
        Layout(frame, width, height);
        Layout(frame, width, height);   // la seconda misura sistema ciò che nasce dalla prima (righe degli elenchi)

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(OutputFolder!);
        using var file = File.Create(Path.Combine(OutputFolder!, name));
        encoder.Save(file);
    }
}
