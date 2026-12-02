using System.Windows.Controls;
using System.Windows.Input;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Controls;

/// <summary>
/// "Device" view: management panel of the NVR, <b>read-only</b>. It replaces the web
/// UI of the device (which needs a dead NPAPI plugin) to see how the unit is configured.
/// Data, states and commands live in <see cref="DeviceViewModel"/>; what remains here is the creation of the
/// model with its real dependencies and the scrolling of the page.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "WPF control: nobody calls Dispose. The NVR session is released in OnHidden")]
public partial class DeviceView : UserControl
{
    private readonly DeviceViewModel _model = new(OpenSession, TimeProvider.System);

    public DeviceView()
    {
        InitializeComponent();
        DataContext = _model;
    }

    /// <summary>Entering the view (MainWindow calls it): starts the loading, with a single login.</summary>
    public void Initialize(AppConfig config) => _model.Activate(config);

    /// <summary>Leaving the view (MainWindow calls it): cancels the loading and releases the session.</summary>
    public void OnHidden() => _model.Deactivate();

    /// <summary>The session with the recorder of the configuration, without login: the first read does it.</summary>
    private static NvrApiService OpenSession(AppConfig config)
    {
        var api = new NvrApiService();
        api.Initialize(config.Nvr.Ip, config.Nvr.HttpPort, config.Nvr.Username, config.Nvr.Password);
        return api;
    }

    private void ContentScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        // The inner tables do not scroll (they are full height): the wheel
        // must always move the page
        ContentScroll.ScrollToVerticalOffset(ContentScroll.VerticalOffset - e.Delta);
        e.Handled = true;
    }
}
