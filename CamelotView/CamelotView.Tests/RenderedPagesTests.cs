using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CamelotView.Controls;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;
using static CamelotView.Tests.BindingErrorTests;

namespace CamelotView.Tests;

/// <summary>
/// Disegna su file le pagine senza video, con dati inventati e senza aprire finestre: serve a
/// guardarne l'aspetto dopo una modifica e a fare le immagini della documentazione. Ogni pagina
/// si disegna in tutte e due le lingue dell'interfaccia (<c>nome.it.png</c>, <c>nome.en.png</c>),
/// così un testo inglese troppo lungo per il suo posto si vede accanto a quello italiano. A
/// richiesta: gira solo se la variabile d'ambiente <c>CAMELOTVIEW_RENDER_DIR</c> indica la
/// cartella dove scrivere i PNG; altrimenti non fa niente.
/// </summary>
[Collection(WpfApplication)]
public class RenderedPagesTests
{
    private static string? OutputFolder => Environment.GetEnvironmentVariable("CAMELOTVIEW_RENDER_DIR");

    /// <summary>
    /// Esegue <paramref name="draw"/> una volta per lingua, con la lingua dell'interfaccia cambiata
    /// solo sul thread della prova e rimessa com'era alla fine: le viste leggono i testi quando
    /// nascono, quindi <paramref name="draw"/> le crea ogni volta da capo. Riceve il suffisso del
    /// file («it», «en»).
    /// </summary>
    private static void InEachLanguage(Action<string> draw)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var language in AppLanguage.Supported.Reverse())
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                draw(language);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void La_pagina_Disposizioni_si_disegna_su_file() => UiThread.RunSta(() =>
    {
        if (string.IsNullOrWhiteSpace(OutputFolder)) return;
        UseTheme();

        InEachLanguage(language =>
        {
            var config = LayoutCatalogTests.Config();
            var live = new LiveLayoutViewModel(config, () => { });

            var list = new LayoutsView();
            list.Show(config, () => { }, live);
            Save(list, $"disposizioni-elenco.{language}.png");

            var editor = new LayoutsView();
            editor.Show(config, () => { }, live);
            Layout(editor);
            Named<Button>(editor, "NewLayoutButton").Command.Execute(null);
            Layout(editor);
            Named<ListBox>(editor, "NormalShapesList").SelectedIndex = 6;   // una forma con il riquadro grande
            Save(editor, $"disposizioni-editor.{language}.png");

            var bar = new LayoutBar();
            bar.Show(LayoutCatalog.BarEntries(config), LayoutCatalog.OtherEntries(config), "grid");
            Save(bar, $"barra-disposizioni.{language}.png", 1400, 60);
        });
    });

    /// <summary>Le schede delle Impostazioni, una per immagine (il contenuto di una scheda nasce quando la si apre).</summary>
    [Fact]
    public void Le_schede_delle_Impostazioni_si_disegnano_su_file() => UiThread.RunSta(() =>
    {
        if (string.IsNullOrWhiteSpace(OutputFolder)) return;
        UseTheme();

        string[] tabs = ["NvrTab", "CamerasTab", "MotionTab", "StartupTab", "AdvancedTab"];
        InEachLanguage(language =>
        {
            foreach (var tab in tabs)
            {
                var view = new SettingsPanel();
                view.LoadSettings(FakeSettingsEffects.Config());
                Named<TabControl>(view, "SettingsTabs").SelectedItem = Named<TabItem>(view, tab);
                Save(view, $"impostazioni-{tab.Replace("Tab", "", StringComparison.Ordinal).ToLowerInvariant()}.{language}.png", 1400, 1000);
            }
        });
    });

    /// <summary>La pagina Dispositivo letta da un registratore finto (<see cref="FakeNvrWeb"/>).</summary>
    [Fact]
    public void La_pagina_Dispositivo_si_disegna_su_file() => UiThread.RunSta(() =>
    {
        if (string.IsNullOrWhiteSpace(OutputFolder)) return;
        UseTheme();

        InEachLanguage(language =>
        {
            var recorder = new FakeNvrWeb();
            using var model = new DeviceViewModel(recorder.Open, TimeProvider.System);
            var view = new DeviceView { DataContext = model };
            model.Activate(FakeNvrWeb.Config());
            PumpUntil(model.RefreshCommand.ExecutionTask!);
            Save(view, $"dispositivo.{language}.png", 1400, 1300);
            model.Deactivate();
        });
    });

    [Fact]
    public void La_configurazione_iniziale_si_disegna_su_file() => UiThread.RunSta(() =>
    {
        if (string.IsNullOrWhiteSpace(OutputFolder)) return;
        UseTheme();

        InEachLanguage(language =>
        {
            var config = new AppConfig { Nvr = { Username = "operatore", Password = "segreta" } };
            config.Cameras.Add(new CameraConfig { Channel = 1, Name = "Camera 1" });
            config.Cameras.Add(new CameraConfig { Channel = 2, Name = "Camera 2" });
            var window = new Windows.FirstRunDialog(config);
            // L'esito in rosso, senza connessioni: manca l'indirizzo
            Assert.IsType<FirstRunViewModel>(window.DataContext).TestConnectionCommand.Execute(null);
            SaveWindow(window, $"configurazione-iniziale.{language}.png");
        });
    });

    /// <summary>La prova prestazioni con l'esito, su dipendenze finte (niente LibVLC né sessioni).</summary>
    [Fact]
    public void La_prova_prestazioni_si_disegna_su_file() => UiThread.RunSta(() =>
    {
        if (string.IsNullOrWhiteSpace(OutputFolder)) return;
        UseTheme();

        InEachLanguage(language =>
        {
            var fakes = new PerformanceTestViewModelTests.Fakes();
            fakes.Answers[fakes.Urls[2]] = PerformanceTestViewModelTests.WithJump();
            var cameras = PerformanceTestViewModelTests.Cameras;
            using var model = new PerformanceTestViewModel(cameras, fakes.Effects());
            var window = new Windows.PerformanceTestWindow(model, cameras, _ => null);
            model.Start();
            PumpUntil(PerformanceTestViewModelTests.RunFirstHalf(model, fakes.Clock, PerformanceTestViewModelTests.Regular));
            SaveWindow(window, $"prova-prestazioni.{language}.png");
        });
    });

    /// <summary>La piccola finestra che chiede un nome, con l'avviso che compare se lo si lascia vuoto.</summary>
    [Fact]
    public void La_finestra_che_chiede_un_nome_si_disegna_su_file() => UiThread.RunSta(() =>
    {
        if (string.IsNullOrWhiteSpace(OutputFolder)) return;
        UseTheme();

        InEachLanguage(language =>
        {
            var dialog = new Windows.PromptDialog(LayoutsText.SavePhotoTitle, LayoutsText.SavePhotoPrompt, "");
            var error = Named<TextBlock>(dialog, "ErrorText");
            error.Text = CommonText.EnterName;
            error.Visibility = Visibility.Visible;
            SaveWindow(dialog, $"richiesta-nome.{language}.png");
        });
    });

    /// <summary>Lascia lavorare il thread dell'interfaccia finché il compito non finisce (al massimo 10 s).</summary>
    private static void PumpUntil(Task task)
    {
        var frame = new DispatcherFrame();
        _ = task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        timeout.Tick += (_, _) => frame.Continue = false;
        timeout.Start();
        Dispatcher.PushFrame(frame);
        timeout.Stop();
        Assert.True(task.IsCompletedSuccessfully, "Il caricamento non è finito");
    }

    private static void Layout(FrameworkElement view, int width = 1600, int height = 1000)
    {
        view.Measure(new Size(width, height));
        view.Arrange(new Rect(0, 0, width, height));
        view.UpdateLayout();
    }

    /// <summary>
    /// Una finestra mai mostrata: se ne disegna il contenuto, staccato dalla finestra, con lo
    /// sfondo, il carattere e la larghezza della finestra; l'altezza è quella che il contenuto
    /// chiede (le finestre si adattano al contenuto).
    /// </summary>
    private static void SaveWindow(Window window, string name)
    {
        var content = (FrameworkElement)window.Content;
        var dataContext = window.DataContext;
        window.Content = null;
        content.DataContext = dataContext;

        int width = (int)window.Width;
        content.Measure(new Size(width, double.PositiveInfinity));
        int height = (int)Math.Ceiling(content.DesiredSize.Height);
        Save(content, name, width, height, window);
    }

    private static void Save(FrameworkElement view, string name, int width = 1600, int height = 1000, Window? like = null)
    {
        var frame = new Border
        {
            Background = like?.Background ?? (Brush)Application.Current.Resources["Brush.Bg.Window"],
            Child = view
        };
        if (like != null)
        {
            TextElement.SetForeground(frame, like.Foreground);
            TextElement.SetFontFamily(frame, like.FontFamily);
            TextElement.SetFontSize(frame, like.FontSize);
        }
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
