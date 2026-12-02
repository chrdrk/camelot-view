using CommunityToolkit.Mvvm.ComponentModel;

namespace CamelotView.ViewModels;

/// <summary>
/// A camera in the "Cameras" tab of the Settings: the working copy, which reaches
/// the configuration only with "Save" (<see cref="CameraListViewModel.ApplyTo"/>).
/// </summary>
public sealed partial class CameraSettingsViewModel : ObservableObject
{
    public CameraSettingsViewModel()
    {
        Name = string.Empty;
        Enabled = true;
        MotionDetectionEnabled = true;
        Quality = "Auto";
        MotionSensitivity = 0.02;
    }

    public int Channel { get; init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    public partial string Name { get; set; }

    public string DisplayName => $"CH{Channel}: {Name}";

    [ObservableProperty]
    public partial bool Enabled { get; set; }

    [ObservableProperty]
    public partial bool MotionDetectionEnabled { get; set; }

    /// <summary>"Auto", "Main" or "Sub" (the Tag of the items of the "Quality" box).</summary>
    [ObservableProperty]
    public partial string Quality { get; set; }

    [ObservableProperty]
    public partial double MotionSensitivity { get; set; }

    /// <summary>Address of the camera for the direct connection; empty = via the NVR. Never null.</summary>
    public string DirectIp
    {
        get;
        set => SetProperty(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>Name of the channel on the recorder at the last read (not shown: it is used for the comparison).</summary>
    public string RecorderName { get; set; } = string.Empty;
}
