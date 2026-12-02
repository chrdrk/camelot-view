using CommunityToolkit.Mvvm.ComponentModel;

namespace CamelotView.ViewModels;

/// <summary>
/// Una telecamera nella scheda «Telecamere» delle Impostazioni: la copia di lavoro, che arriva
/// nella configurazione solo con «Salva» (<see cref="CameraListViewModel.ApplyTo"/>).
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

    /// <summary>«Auto», «Main» o «Sub» (il Tag delle voci della casella «Qualità»).</summary>
    [ObservableProperty]
    public partial string Quality { get; set; }

    [ObservableProperty]
    public partial double MotionSensitivity { get; set; }

    /// <summary>Indirizzo della telecamera per il collegamento diretto; vuoto = via NVR. Mai null.</summary>
    public string DirectIp
    {
        get;
        set => SetProperty(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>Nome del canale sul registratore all'ultima lettura (non si vede: serve al confronto).</summary>
    public string RecorderName { get; set; } = string.Empty;
}
