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
/// Draws the pages without video to file, with invented data and without opening windows: it
/// serves to look at them after a change and to make the documentation images. Each page is
/// drawn in both interface languages (<c>name.it.png</c>, <c>name.en.png</c>), so an English
/// text too long for its place shows up next to the Italian one. On request: it runs only if
/// the environment variable <c>CAMELOTVIEW_RENDER_DIR</c> names the folder where the PNGs are
/// written; otherwise it does nothing.
/// </summary>
[Collection(WpfApplication)]
public class RenderedPagesTests
{
    private static string? OutputFolder => Environment.GetEnvironmentVariable("CAMELOTVIEW_RENDER_DIR");

    /// <summary>
    /// Runs <paramref name="draw"/> once per language, with the interface language changed only
    /// on the test's thread and put back as it was at the end: the views read their texts when
    /// they are created, so <paramref name="draw"/> creates them from scratch each time. It
    /// receives the file suffix ("it", "en").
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
    public void The_Layouts_page_is_drawn_to_file() => UiThread.RunSta(() =>
    {
        if (string.IsNullOrWhiteSpace(OutputFolder)) return;
        UseTheme();

        InEachLanguage(language =>
        {
            var config = LayoutCatalogTests.Config();
            var live = new LiveLayoutViewModel(config, () => { });

            var list = new LayoutsView();
            list.Show(config, () => { }, live);
            Save(list, $"layouts-list.{language}.png");

            var editor = new LayoutsView();
            editor.Show(config, () => { }, live);
            Layout(editor);
            Named<Button>(editor, "NewLayoutButton").Command.Execute(null);
            Layout(editor);
            Named<ListBox>(editor, "NormalShapesList").SelectedIndex = 6;   // a shape with the big tile
            Save(editor, $"layouts-editor.{language}.png");

            var bar = new LayoutBar();
            bar.Show(LayoutCatalog.BarEntries(config), LayoutCatalog.OtherEntries(config), "grid");
            Save(bar, $"layout-bar.{language}.png", 1400, 60);
        });
    });

    /// <summary>The Settings tabs, one per image (the content of a tab is created when it is opened).</summary>
    [Fact]
    public void The_Settings_tabs_are_drawn_to_file() => UiThread.RunSta(() =>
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
                Save(view, $"settings-{tab.Replace("Tab", "", StringComparison.Ordinal).ToLowerInvariant()}.{language}.png", 1400, 1000);
            }
        });
    });

    /// <summary>The Device page read from a fake recorder (<see cref="FakeNvrWeb"/>).</summary>
    [Fact]
    public void The_Device_page_is_drawn_to_file() => UiThread.RunSta(() =>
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
            Save(view, $"device.{language}.png", 1400, 1300);
            model.Deactivate();
        });
    });

    [Fact]
    public void The_first_run_wizard_is_drawn_to_file() => UiThread.RunSta(() =>
    {
        if (string.IsNullOrWhiteSpace(OutputFolder)) return;
        UseTheme();

        InEachLanguage(language =>
        {
            var config = new AppConfig { Nvr = { Username = "operatore", Password = "segreta" } };
            config.Cameras.Add(new CameraConfig { Channel = 1, Name = "Camera 1" });
            config.Cameras.Add(new CameraConfig { Channel = 2, Name = "Camera 2" });
            var window = new Windows.FirstRunDialog(config);
            // The outcome in red, without connections: the address is missing
            Assert.IsType<FirstRunViewModel>(window.DataContext).TestConnectionCommand.Execute(null);
            SaveWindow(window, $"first-run.{language}.png");
        });
    });

    /// <summary>The performance test with its outcome, on fake dependencies (no LibVLC, no sessions).</summary>
    [Fact]
    public void The_performance_test_is_drawn_to_file() => UiThread.RunSta(() =>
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
            SaveWindow(window, $"performance-test.{language}.png");
        });
    });

    /// <summary>The small window that asks for a name, with the warning that appears if it is left empty.</summary>
    [Fact]
    public void The_window_that_asks_for_a_name_is_drawn_to_file() => UiThread.RunSta(() =>
    {
        if (string.IsNullOrWhiteSpace(OutputFolder)) return;
        UseTheme();

        InEachLanguage(language =>
        {
            var dialog = new Windows.PromptDialog(LayoutsText.SavePhotoTitle, LayoutsText.SavePhotoPrompt, "");
            var error = Named<TextBlock>(dialog, "ErrorText");
            error.Text = CommonText.EnterName;
            error.Visibility = Visibility.Visible;
            SaveWindow(dialog, $"name-prompt.{language}.png");
        });
    });

    /// <summary>Lets the UI thread work until the task finishes (at most 10 s).</summary>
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

    private static void Layout(FrameworkElement view, int width = 1600, int height = 1000)
    {
        view.Measure(new Size(width, height));
        view.Arrange(new Rect(0, 0, width, height));
        view.UpdateLayout();
    }

    /// <summary>
    /// A window never shown: its content is drawn, detached from the window, with the window's
    /// background, font and width; the height is the one the content asks for (the windows
    /// size to their content).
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
        Layout(frame, width, height);   // the second measure fixes what the first one creates (list rows)

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(OutputFolder!);
        using var file = File.Create(Path.Combine(OutputFolder!, name));
        encoder.Save(file);
    }
}
