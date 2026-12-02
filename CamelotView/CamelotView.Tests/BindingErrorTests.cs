using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using CamelotView.Controls;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// Gli errori dei collegamenti ai dati arrivano al registro, e le pagine Dispositivo e Impostazioni
/// non ne hanno: la vista vera, creata su un thread STA con il tema del programma, collegata al suo
/// modello. Niente finestra a video: la pagina viene solo misurata. Le prove stanno in una classe
/// sola perché non girino in parallelo: condividono l'applicazione WPF e le sue risorse (le altre
/// classi che la usano stanno nella stessa collezione, <see cref="WpfApplication"/>).
/// </summary>
[Collection(WpfApplication)]
public class BindingErrorTests
{
    /// <summary>La collezione delle prove che usano l'applicazione WPF: girano una alla volta.</summary>
    internal const string WpfApplication = "Applicazione WPF";

    /// <summary>Raccoglie gli errori dei collegamenti mentre gira <paramref name="body"/>.</summary>
    internal static List<string> CollectBindingErrors(Action body)
    {
        var errors = new List<string>();
        // Lo stesso collegamento che fa l'applicazione all'avvio, con gli errori raccolti qui
        var listener = BindingErrorListener.Register(message => { lock (errors) errors.Add(message); });
        try
        {
            body();
        }
        finally
        {
            BindingErrorListener.Unregister(listener);
            listener.Dispose();
        }
        return errors;
    }

    public sealed class Sample
    {
        public string Name { get; } = "esempio";
    }

    [Fact]
    public void Un_percorso_che_non_esiste_finisce_fra_gli_errori() => UiThread.RunSta(() =>
    {
        var text = new TextBlock();
        var errors = CollectBindingErrors(() =>
        {
            text.DataContext = new Sample();
            text.SetBinding(TextBlock.TextProperty, new Binding("Nmae"));
            text.SetBinding(TextBlock.ToolTipProperty, new Binding(nameof(Sample.Name)));
        });

        var error = Assert.Single(errors);
        Assert.Contains("Nmae", error, StringComparison.Ordinal);
        Assert.Equal("esempio", text.ToolTip);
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

    private static Color ThemeColor(string key) => ((SolidColorBrush)Application.Current.FindResource(key)).Color;

    [Fact]
    public void La_pagina_Dispositivo_non_ha_collegamenti_sbagliati_e_colora_gli_errori() => UiThread.RunSta(() =>
    {
        // Le risorse del tema, come in App.xaml: la vista le cerca nell'applicazione
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/CamelotView;component/Themes/DarkTheme.xaml")
        });
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));

        var recorder = new FakeNvrWeb();
        recorder.Answer("frmUserManage", """{"Result":-1}""");
        using var model = new DeviceViewModel(recorder.Open, TimeProvider.System);
        DeviceView? view = null;

        var errors = CollectBindingErrors(() =>
        {
            view = new DeviceView { DataContext = model };
            model.Activate(FakeNvrWeb.Config());
            PumpUntil(model.RefreshCommand.ExecutionTask!);
            view.Measure(new Size(1600, 4000));
            view.Arrange(new Rect(0, 0, 1600, 4000));
            view.UpdateLayout();
        });

        Assert.Empty(errors);
        T Named<T>(string name) where T : class => Assert.IsType<T>(view!.FindName(name));

        Assert.Equal("2 telecamere su 4 canali", Named<TextBlock>("ChannelsStatusText").Text);
        Assert.Equal("Elenco utenti non disponibile", Named<TextBlock>("UsersStatusText").Text);
        Assert.StartsWith("Aggiornato alle ", Named<TextBlock>("GlobalStatusText").Text, StringComparison.Ordinal);
        Assert.Equal(ThemeColor("Brush.Danger"), ((SolidColorBrush)Named<TextBlock>("UsersStatusText").Foreground).Color);
        Assert.Equal(ThemeColor("Brush.Fg.Muted"), ((SolidColorBrush)Named<TextBlock>("ChannelsStatusText").Foreground).Color);
        Assert.True(Named<Button>("RefreshButton").IsEnabled);
        Assert.Equal(2, Named<DataGrid>("ChannelsGrid").Items.Count);
        Assert.Equal(2, Named<ItemsControl>("DiskList").Items.Count);
    });

    internal static T Named<T>(FrameworkElement view, string name) where T : class => Assert.IsType<T>(view.FindName(name));

    /// <summary>
    /// La pagina Impostazioni vera, con il tema e il suo modello, caricata con la configurazione e
    /// misurata con ogni scheda selezionata (il contenuto di una scheda nasce quando la si apre).
    /// </summary>
    private static SettingsPanel OpenSettingsPage(AppConfig config, List<SettingsClosedEventArgs> closed, out List<string> errors)
    {
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/CamelotView;component/Themes/DarkTheme.xaml")
        });
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));

        SettingsPanel? view = null;
        errors = CollectBindingErrors(() =>
        {
            view = new SettingsPanel();
            view.SettingsClosed += (_, e) => closed.Add(e);
            view.LoadSettings(config);
            var tabs = Named<TabControl>(view, "SettingsTabs");
            for (int i = tabs.Items.Count - 1; i >= 0; i--)
            {
                tabs.SelectedIndex = i;
                view.Measure(new Size(1600, 2000));
                view.Arrange(new Rect(0, 0, 1600, 2000));
                view.UpdateLayout();
            }
        });
        return view!;
    }

    /// <summary>I valori caricati arrivano nei controlli.</summary>
    private static void AssertShowsConfig(SettingsPanel view)
    {
        Assert.Equal("192.0.2.10", Named<TextBox>(view, "NvrIpBox").Text);
        Assert.Equal("prova", Named<PasswordBox>(view, "NvrPasswordBox").Password);
        Assert.Equal("2", Named<TextBox>(view, "ChannelCountBox").Text);
        Assert.Equal(2, Named<ItemsControl>(view, "CameraList").Items.Count);
        Assert.Equal(0, Named<ComboBox>(view, "MotionModeCombo").SelectedIndex);
        Assert.Equal(60, Named<Slider>(view, "MotionSoundVolumeSlider").Value);
        Assert.Equal("23:30", Named<TextBox>(view, "ScheduledExitTimeBox").Text);
        Assert.Equal(-1, Named<ComboBox>(view, "PresetCombo").SelectedIndex);
        Assert.Equal(Visibility.Collapsed, Named<TextBlock>(view, "CameraDirectError").Visibility);
        Assert.Equal(Visibility.Collapsed, Named<TextBlock>(view, "ScheduledExitError").Visibility);
    }

    /// <summary>Campi che si attivano con una spunta: attesa dell'avvio automatico, orario e spegnimento della chiusura programmata.</summary>
    private static void AssertDependentFields(SettingsPanel view)
    {
        Assert.Equal(Named<CheckBox>(view, "AutostartCheck").IsChecked == true, Named<TextBox>(view, "AutostartDelayBox").IsEnabled);
        Assert.True(Named<TextBox>(view, "ScheduledExitTimeBox").IsEnabled);
        Named<CheckBox>(view, "ScheduledExitCheck").IsChecked = false;
        Assert.False(Named<TextBox>(view, "ScheduledExitTimeBox").IsEnabled);
        Assert.False(Named<CheckBox>(view, "ShutdownPcCheck").IsEnabled);
        Named<CheckBox>(view, "ScheduledExitCheck").IsChecked = true;
        Assert.True(Named<TextBox>(view, "ScheduledExitTimeBox").IsEnabled);
        Assert.True(Named<CheckBox>(view, "ShutdownPcCheck").IsEnabled);
    }

    /// <summary>
    /// La pagina Impostazioni vera, con le dipendenze vere del suo modello: si usano solo i gesti
    /// che non toccano niente fuori (senza indirizzo nessuna connessione; l'avvio automatico non
    /// cambia, quindi il salvataggio non lo scrive).
    /// </summary>
    [Fact]
    public void La_pagina_Impostazioni_non_ha_collegamenti_sbagliati_e_lega_i_campi_al_modello() => UiThread.RunSta(() =>
    {
        var config = FakeSettingsEffects.Config();
        var closed = new List<SettingsClosedEventArgs>();
        var view = OpenSettingsPage(config, closed, out var errors);

        Assert.Empty(errors);
        AssertShowsConfig(view);
        AssertDependentFields(view);

        // Esito in rosso, senza connessioni: manca l'indirizzo
        Named<TextBox>(view, "NvrIpBox").Text = "";
        Named<Button>(view, "TestConnectionButton").Command.Execute(null);
        Assert.Equal("Inserisci l'indirizzo IP", Named<TextBlock>(view, "TestResultText").Text);
        Assert.Equal(ThemeColor("Brush.Danger"), ((SolidColorBrush)Named<TextBlock>(view, "TestResultText").Foreground).Color);

        // Orario sbagliato: l'errore compare mentre si scrive, «Salva» porta alla sua scheda
        Named<TextBox>(view, "ScheduledExitTimeBox").Text = "25:00";
        Assert.Equal(Visibility.Visible, Named<TextBlock>(view, "ScheduledExitError").Visibility);
        Named<Button>(view, "SaveButton").Command.Execute(null);
        Assert.Empty(closed);
        Assert.Same(Named<TabItem>(view, "StartupTab"), Named<TabControl>(view, "SettingsTabs").SelectedItem);

        // Corretti i campi, «Salva» chiude e ciò che è scritto nei controlli arriva nella configurazione
        Named<TextBox>(view, "ScheduledExitTimeBox").Text = "22:00";
        Named<TextBox>(view, "NvrIpBox").Text = "192.0.2.20";
        Named<PasswordBox>(view, "NvrPasswordBox").Password = "nuova";
        Named<Button>(view, "SaveButton").Command.Execute(null);
        var close = Assert.Single(closed);
        Assert.True(close.SaveChanges);
        Assert.True(close.NvrChanged);

        Assert.True(view.SaveToConfig(config));
        Assert.Equal(("192.0.2.20", "nuova", "22:00"), (config.Nvr.Ip, config.Nvr.Password, config.ScheduledExit.Time));
    });

    /// <summary>Il tema del programma nell'applicazione e il thread dell'interfaccia come contesto, come all'avvio.</summary>
    internal static void UseTheme()
    {
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/CamelotView;component/Themes/DarkTheme.xaml")
        });
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
    }

    /// <summary>Misura il contenuto di una finestra mai mostrata: i modelli degli elenchi nascono qui.</summary>
    private static void Layout(Window window)
    {
        var content = (FrameworkElement)window.Content;
        content.Measure(new Size(860, 3000));
        content.Arrange(new Rect(0, 0, 860, 3000));
        content.UpdateLayout();
    }

    private static Color Foreground(TextBlock text) => ((SolidColorBrush)text.Foreground).Color;

    /// <summary>
    /// La configurazione iniziale vera, con le dipendenze vere del suo modello: si usano solo i gesti
    /// che non toccano niente fuori (la prova senza indirizzo non apre connessioni; niente ricerca,
    /// niente «Salva e inizia», che chiuderebbe una finestra non modale).
    /// </summary>
    [Fact]
    public void La_configurazione_iniziale_non_ha_collegamenti_sbagliati_e_lega_i_campi_al_modello() => UiThread.RunSta(() =>
    {
        UseTheme();
        var config = new AppConfig { Nvr = { Username = "operatore", Password = "segreta", HttpPort = 8080 } };
        config.Cameras.Add(new CameraConfig { Channel = 1, Name = "Camera 1" });
        config.Cameras.Add(new CameraConfig { Channel = 2, Name = "Camera 2" });
        Windows.FirstRunDialog? window = null;

        var errors = CollectBindingErrors(() =>
        {
            window = new Windows.FirstRunDialog(config);
            Layout(window);
        });

        Assert.Empty(errors);
        var model = Assert.IsType<FirstRunViewModel>(window!.DataContext);
        Assert.Equal(("", "554", "8080", "operatore", "2"),
            (Named<TextBox>(window, "IpBox").Text, Named<TextBox>(window, "RtspPortBox").Text, Named<TextBox>(window, "HttpPortBox").Text,
             Named<TextBox>(window, "UserBox").Text, Named<TextBox>(window, "CameraCountBox").Text));
        Assert.Equal("segreta", Named<PasswordBox>(window, "PasswordBox").Password);
        Assert.Equal(0, Named<ComboBox>(window, "PresetCombo").SelectedIndex);
        Assert.Equal(model.Presets[0].Notes, Named<TextBlock>(window, "PresetNotesText").Text);
        Assert.Equal(Visibility.Hidden, Named<ProgressBar>(window, "ScanProgress").Visibility);
        Assert.Equal(Visibility.Collapsed, Named<ListBox>(window, "DevicesList").Visibility);
        Assert.True(Named<Button>(window, "ScanButton").IsEnabled);

        // Ciò che si scrive nei controlli arriva nel modello, password compresa
        Named<TextBox>(window, "IpBox").Text = "192.0.2.10";
        Named<TextBox>(window, "CameraCountBox").Text = "3";
        Named<PasswordBox>(window, "PasswordBox").Password = "nuova";
        Named<ComboBox>(window, "PresetCombo").SelectedIndex = 1;
        Assert.Equal(("192.0.2.10", "3", "nuova"), (model.Ip, model.CameraCount, model.Password));
        Assert.Same(model.Presets[1], model.SelectedPreset);
        Assert.Equal(model.Presets[1].Notes, Named<TextBlock>(window, "PresetNotesText").Text);

        // Esito in rosso, senza connessioni: manca l'indirizzo
        Named<TextBox>(window, "IpBox").Text = "";
        Named<Button>(window, "TestButton").Command.Execute(null);
        Assert.Equal("Inserire un indirizzo IP", Named<TextBlock>(window, "TestResultText").Text);
        Assert.Equal(ThemeColor("Brush.Danger"), Foreground(Named<TextBlock>(window, "TestResultText")));

        // Un indirizzo scelto dall'elenco della ricerca finisce nel campo
        model.Devices.Add("192.0.2.21");
        Named<ListBox>(window, "DevicesList").SelectedIndex = 0;
        Assert.Equal("192.0.2.21", Named<TextBox>(window, "IpBox").Text);
        Assert.Same(model.SkipCommand, Named<Button>(window, "SkipButton").Command);
        Assert.Same(model.StartCommand, Named<Button>(window, "StartButton").Command);
    });

    /// <summary>Le caselle di testo di una riga di un elenco, dopo la misura.</summary>
    private static List<TextBlock> TextsOfRow(ItemsControl list, int index)
    {
        var found = new List<TextBlock>();
        void Walk(DependencyObject node)
        {
            if (node is TextBlock text) found.Add(text);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Walk(VisualTreeHelper.GetChild(node, i));
        }
        Walk(list.ItemContainerGenerator.ContainerFromIndex(index));
        return found;
    }

    /// <summary>
    /// La prova prestazioni vera su un modello con dipendenze finte (niente LibVLC né sessioni):
    /// prima durante l'attesa, poi con l'esito, con i colori presi dal tema.
    /// </summary>
    [Fact]
    public void La_prova_prestazioni_non_ha_collegamenti_sbagliati_e_colora_l_esito() => UiThread.RunSta(() =>
    {
        UseTheme();
        var fakes = new PerformanceTestViewModelTests.Fakes();
        fakes.Answers[fakes.Urls[2]] = PerformanceTestViewModelTests.WithJump();
        var cameras = PerformanceTestViewModelTests.Cameras;
        using var model = new PerformanceTestViewModel(cameras, fakes.Effects());
        Windows.PerformanceTestWindow? window = null;

        var errors = CollectBindingErrors(() =>
        {
            window = new Windows.PerformanceTestWindow(model, cameras, _ => null);
            model.Start();
            Layout(window);

            Assert.Equal(Visibility.Visible, Named<StackPanel>(window, "RunningPanel").Visibility);
            Assert.Equal(Visibility.Collapsed, Named<StackPanel>(window, "ResultPanel").Visibility);
            Assert.Equal(Visibility.Collapsed, Named<Button>(window, "CopyButton").Visibility);
            Assert.Equal(Visibility.Collapsed, Named<Button>(window, "RepeatButton").Visibility);
            Assert.Equal("Annulla", Named<Button>(window, "CloseButton").Content);
            Assert.Equal("Attendo che i flussi siano a regime…", Named<TextBlock>(window, "RemainingText").Text);
            Assert.StartsWith("Misuro la disposizione a video (4 telecamere)", Named<TextBlock>(window, "RunningText").Text, StringComparison.Ordinal);

            PumpUntil(PerformanceTestViewModelTests.RunFirstHalf(model, fakes.Clock, PerformanceTestViewModelTests.Regular));
            Layout(window);
        });

        Assert.Empty(errors);
        Assert.Equal(Visibility.Collapsed, Named<StackPanel>(window!, "RunningPanel").Visibility);
        Assert.Equal(Visibility.Visible, Named<StackPanel>(window!, "ResultPanel").Visibility);
        Assert.Equal(Visibility.Visible, Named<Button>(window!, "CopyButton").Visibility);
        Assert.Equal(Visibility.Visible, Named<Button>(window!, "RepeatButton").Visibility);
        Assert.Equal(Visibility.Visible, Named<StackPanel>(window!, "SuggestionsPanel").Visibility);
        Assert.Equal("Chiudi", Named<Button>(window!, "CloseButton").Content);
        Assert.Equal("Copia risultato", Named<Button>(window!, "CopyButton").Content);

        Assert.Equal("Questo PC regge senza scatti", Named<TextBlock>(window!, "VerdictText").Text);
        Assert.Equal(ThemeColor("Brush.Success"), Foreground(Named<TextBlock>(window!, "VerdictText")));
        Assert.Equal(20, Named<TextBlock>(window!, "VerdictText").FontSize);
        Assert.Equal(ThemeColor("Brush.Warning"), Foreground(Named<TextBlock>(window!, "ArrivalText")));
        Assert.EndsWith("Scheda video: finta.", Named<TextBlock>(window!, "SystemText").Text, StringComparison.Ordinal);
        Assert.NotEmpty(Named<ItemsControl>(window!, "FindingsList").Items);
        Assert.NotEmpty(Named<ItemsControl>(window!, "SuggestionsList").Items);

        // Righe: nome, flusso, fotogrammi, persi, scatti, flusso ricevuto, con i colori del tono
        var streams = Named<ItemsControl>(window!, "StreamsList");
        Assert.Equal(4, streams.Items.Count);
        var ingresso = TextsOfRow(streams, 0);
        Assert.Equal(["Ingresso", "principale", 25.0.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture), "0%", "0 s", "completo"],
            ingresso.Select(t => t.Text));
        Assert.Equal(ThemeColor("Brush.Fg.Primary"), Foreground(ingresso[3]));
        Assert.Equal(ThemeColor("Brush.Fg.Primary"), Foreground(ingresso[5]));
        var cortile = TextsOfRow(streams, 1);
        Assert.Equal(ThemeColor("Brush.Fg.Muted"), Foreground(cortile[3]));
        Assert.Equal(ThemeColor("Brush.Warning"), Foreground(cortile[5]));
        var garage = TextsOfRow(streams, 3);
        Assert.Equal(["Garage", "—", "non misurata", "—", "—", "non controllato"], garage.Select(t => t.Text));
        Assert.Equal(ThemeColor("Brush.Fg.Muted"), Foreground(garage[3]));
        Assert.Equal(ThemeColor("Brush.Fg.Muted"), Foreground(garage[5]));

        // «Copia risultato» passa dal comando del modello
        Named<Button>(window!, "CopyButton").Command.Execute(null);
        Assert.Equal("Copiato", Named<Button>(window!, "CopyButton").Content);
        Assert.Equal([model.ResultText], fakes.Copied);
    });
}
