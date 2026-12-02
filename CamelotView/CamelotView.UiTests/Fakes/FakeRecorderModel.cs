using System.Globalization;

namespace CamelotView.UiTests.Fakes;

/// <summary>A channel of the fake recorder: name and, if a camera is assigned, its address.</summary>
public sealed record FakeChannel(int Number, string Name, string? CameraAddress);

/// <summary>How the fake recorder's web interface answers.</summary>
public enum FakeWebMode
{
    /// <summary>The interface of the 100 series recorders from 2017 on: Digest login and JSON answers.</summary>
    Normal,

    /// <summary>Like the 2015-2016 recorders: the /digest/... address does not exist (404).</summary>
    NotSupported
}

/// <summary>
/// What the fake recorder declares about itself: channels, names, assigned cameras, firmware.
/// Invented data only: the camera addresses are the ones reserved for documentation
/// (192.0.2.x) and the hardware addresses are built from numbers.
/// </summary>
public sealed class FakeRecorderModel
{
    private readonly object _lock = new();
    private List<FakeChannel> _channels = [];

    public FakeRecorderModel(IEnumerable<FakeChannel> channels) => SetChannels(channels);

    /// <summary>Four channels, all with a camera: "Finta 1" … "Finta 4".</summary>
    public static FakeRecorderModel FourCameras() =>
        new(Enumerable.Range(1, 4).Select(n => new FakeChannel(n, $"Finta {n}", DocumentationAddress(10 + n))));

    public IReadOnlyList<FakeChannel> Channels
    {
        get
        {
            lock (_lock) return [.. _channels];
        }
    }

    /// <summary>Changes the channel list, as if someone had modified it on the recorder.</summary>
    public void SetChannels(IEnumerable<FakeChannel> channels)
    {
        lock (_lock) _channels = [.. channels.OrderBy(c => c.Number)];
    }

    /// <summary>The recordings the search returns, day by day.</summary>
    public FakeRecordingCatalog Recordings { get; } = new();

    public string FirmwareVersion { get; set; } = "1.2.2 2017-09-27";

    public string UserName { get; set; } = "prova";

    public string Password { get; set; } = "finta";

    /// <summary>An address of the network reserved for documentation (RFC 5737).</summary>
    public static string DocumentationAddress(int last) => string.Create(CultureInfo.InvariantCulture, $"192.0.2.{last}");

    /// <summary>
    /// An invented hardware address: "locally administered" prefix (02) and the number at the end.
    /// Built here because in the repository files it must not appear written out in full.
    /// </summary>
    public static string MadeUpHardwareAddress(int n)
    {
        byte[] bytes = [0x02, 0x00, 0x00, 0x00, 0x00, (byte)n];
        return string.Join(":", bytes.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
    }
}
