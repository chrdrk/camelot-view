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
/// Data binding errors reach the log, and the Device and Settings pages have none: the real
/// view, created on an STA thread with the program's theme, bound to its model. No window on
/// screen: the page is only measured. The tests sit in a single class so that they do not run
/// in parallel: they share the WPF application and its resources (the other classes that use
/// it sit in the same collection, <see cref="WpfApplication"/>).
/// </summary>
[Collection(WpfApplication)]
public class BindingErrorTests
{
    /// <summary>The collection of the tests that use the WPF application: they run one at a time.</summary>
    internal const string WpfApplication = "WPF application";

    /// <summary>Collects the binding errors while <paramref name="body"/> runs.</summary>
    internal static List<string> CollectBindingErrors(Action body)
    {
        var errors = new List<string>();
        // The same hook-up the application makes at startup, with the errors collected here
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
    public void A_path_that_does_not_exist_ends_up_among_the_errors() => UiThread.RunSta(() =>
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

    /// <summary>Lets the UI thread work until the task ends (10 s at most).</summary>
    private static void PumpUntil(Task task)
    {
        var frame = new DispatcherFrame();
        _ = task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        timeout.Tick += (_, _) => frame.Continue = false;
        timeout.Start();
        Dispatcher.PushFrame(frame);
        timeout.Stop();
        Assert.True(task.IsCompletedSuccessfully, "The loading did not finish");
    }

    private static Color ThemeColor(string key) => ((SolidColorBrush)Application.Current.FindResource(key)).Color;

    [Fact]
    public void The_Device_page_has_no_wrong_bindings_and_colors_the_errors() => UiThread.RunSta(() =>
    {
        // The theme resources, as in App.xaml: the view looks for them in the application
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
    /// The real Settings page, with the theme and its model, loaded with the configuration and
    /// measured with every tab selected (the content of a tab is created when it is opened).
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

    /// <summary>The loaded values reach the controls.</summary>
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

    /// <summary>Fields enabled by a check box: the start-with-Windows delay, the time and the shutdown of the scheduled exit.</summary>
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
    /// The real Settings page, with the real dependencies of its model: only the actions that
    /// touch nothing outside are used (without an address no connection; start with Windows does
    /// not change, so saving does not write it).
    /// </summary>
    [Fact]
    public void The_Settings_page_has_no_wrong_bindings_and_binds_the_fields_to_the_model() => UiThread.RunSta(() =>
    {
        var config = FakeSettingsEffects.Config();
        var closed = new List<SettingsClosedEventArgs>();
        var view = OpenSettingsPage(config, closed, out var errors);

        Assert.Empty(errors);
        AssertShowsConfig(view);
        AssertDependentFields(view);

        // Outcome in red, without connections: the address is missing
        Named<TextBox>(view, "NvrIpBox").Text = "";
        Named<Button>(view, "TestConnectionButton").Command.Execute(null);
        Assert.Equal("Inserisci l'indirizzo IP", Named<TextBlock>(view, "TestResultText").Text);
        Assert.Equal(ThemeColor("Brush.Danger"), ((SolidColorBrush)Named<TextBlock>(view, "TestResultText").Foreground).Color);

        // Wrong time: the error appears while typing, "Save" goes to its tab
        Named<TextBox>(view, "ScheduledExitTimeBox").Text = "25:00";
        Assert.Equal(Visibility.Visible, Named<TextBlock>(view, "ScheduledExitError").Visibility);
        Named<Button>(view, "SaveButton").Command.Execute(null);
        Assert.Empty(closed);
        Assert.Same(Named<TabItem>(view, "StartupTab"), Named<TabControl>(view, "SettingsTabs").SelectedItem);

        // With the fields fixed, "Save" closes and what is written in the controls reaches the configuration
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

    /// <summary>The program's theme in the application and the UI thread as the context, as at startup.</summary>
    internal static void UseTheme()
    {
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/CamelotView;component/Themes/DarkTheme.xaml")
        });
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
    }

    /// <summary>Measures the content of a window never shown: the list templates are created here.</summary>
    private static void Layout(Window window)
    {
        var content = (FrameworkElement)window.Content;
        content.Measure(new Size(860, 3000));
        content.Arrange(new Rect(0, 0, 860, 3000));
        content.UpdateLayout();
    }

    private static Color Foreground(TextBlock text) => ((SolidColorBrush)text.Foreground).Color;

    /// <summary>
    /// The real first-run wizard, with the real dependencies of its model: only the actions that
    /// touch nothing outside are used (the test without an address opens no connections; no search,
    /// no "Save and start", which would close a non-modal window).
    /// </summary>
    [Fact]
    public void The_first_run_wizard_has_no_wrong_bindings_and_binds_the_fields_to_the_model() => UiThread.RunSta(() =>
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

        // What is written in the controls reaches the model, password included
        Named<TextBox>(window, "IpBox").Text = "192.0.2.10";
        Named<TextBox>(window, "CameraCountBox").Text = "3";
        Named<PasswordBox>(window, "PasswordBox").Password = "nuova";
        Named<ComboBox>(window, "PresetCombo").SelectedIndex = 1;
        Assert.Equal(("192.0.2.10", "3", "nuova"), (model.Ip, model.CameraCount, model.Password));
        Assert.Same(model.Presets[1], model.SelectedPreset);
        Assert.Equal(model.Presets[1].Notes, Named<TextBlock>(window, "PresetNotesText").Text);

        // Outcome in red, without connections: the address is missing
        Named<TextBox>(window, "IpBox").Text = "";
        Named<Button>(window, "TestButton").Command.Execute(null);
        Assert.Equal("Inserire un indirizzo IP", Named<TextBlock>(window, "TestResultText").Text);
        Assert.Equal(ThemeColor("Brush.Danger"), Foreground(Named<TextBlock>(window, "TestResultText")));

        // An address picked from the search list ends up in the field
        model.Devices.Add("192.0.2.21");
        Named<ListBox>(window, "DevicesList").SelectedIndex = 0;
        Assert.Equal("192.0.2.21", Named<TextBox>(window, "IpBox").Text);
        Assert.Same(model.SkipCommand, Named<Button>(window, "SkipButton").Command);
        Assert.Same(model.StartCommand, Named<Button>(window, "StartButton").Command);
    });

    /// <summary>The text blocks of one row of a list, after the measure.</summary>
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
    /// The real performance test on a model with fake dependencies (no LibVLC, no sessions):
    /// first during the wait, then with the outcome, with the colors taken from the theme.
    /// </summary>
    [Fact]
    public void The_performance_test_has_no_wrong_bindings_and_colors_the_outcome() => UiThread.RunSta(() =>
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

        // Rows: name, stream, frames, lost, stutters, stream received, with the tone colors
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

        // "Copy result" goes through the model's command
        Named<Button>(window!, "CopyButton").Command.Execute(null);
        Assert.Equal("Copiato", Named<Button>(window!, "CopyButton").Content);
        Assert.Equal([model.ResultText], fakes.Copied);
    });
}
