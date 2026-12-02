using System.Globalization;
using System.Text.RegularExpressions;
using CamelotView.Localization;

namespace CamelotView.Services;

/// <summary>How well a recorder's firmware is known compared with those the program was tested on.</summary>
public enum FirmwareSupport
{
    /// <summary>The version the program was developed and tested on.</summary>
    Tested,

    /// <summary>Never tested on a device, but with the same interface in the firmware files.</summary>
    SameInterface,

    /// <summary>Never seen: it may work or not.</summary>
    Untested
}

/// <summary>The verdict on a firmware version, with the sentence to show the user.</summary>
public sealed record FirmwareVerdict(FirmwareSupport Level, string Version, string Message);

/// <summary>
/// Tells the user whether the firmware of the recorder they connected to is among the tested ones.
///
/// The reasoning is on the version and not on the model because the devices do not declare
/// the commercial model (the same firmware is in devices sold under different model codes), while
/// they do declare the version, and the version decides which interface there is. The list comes
/// from the comparison of the 100 series firmware described in COMPATIBILITY.md: 1.2.2 tested on an
/// IPNVR116D, 1.3.3 compared on the files. The 2015-2016 "4.0" line does not get this far: it does
/// not have the web interface the program uses, so the login fails earlier.
/// </summary>
public static partial class FirmwareCompatibility
{
    private static readonly Version TestedVersion = new(1, 2, 2);

    [GeneratedRegex(@"(\d+)\.(\d+)(?:\.(\d+))?", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();

    /// <summary>
    /// Reads the version number inside the string declared by the device, whatever surrounds
    /// it (prefixes, dates, codes). Null if there is no recognizable number.
    /// </summary>
    public static Version? ParseVersion(string? declared)
    {
        if (string.IsNullOrWhiteSpace(declared)) return null;
        var match = VersionPattern().Match(declared);
        if (!match.Success) return null;

        static int Part(Group g) => g.Success && int.TryParse(g.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
        return new Version(Part(match.Groups[1]), Part(match.Groups[2]), Part(match.Groups[3]));
    }

    /// <summary>The verdict on a recorder's firmware, from the version it declares.</summary>
    public static FirmwareVerdict ForRecorder(string? declaredVersion)
    {
        var version = ParseVersion(declaredVersion);
        if (version == null)
        {
            return new FirmwareVerdict(FirmwareSupport.Untested, string.Empty, RecorderText.FirmwareUndeclared);
        }

        var text = version.ToString(3);
        if (version == TestedVersion)
        {
            return new FirmwareVerdict(FirmwareSupport.Tested, text, TextLookup.Format(RecorderText.FirmwareTested, text));
        }

        if (version.Major == 1 && version.Minor is 2 or 3)
        {
            return new FirmwareVerdict(FirmwareSupport.SameInterface, text,
                TextLookup.Format(RecorderText.FirmwareSameInterface, text, TestedVersion));
        }

        return new FirmwareVerdict(FirmwareSupport.Untested, text, TextLookup.Format(RecorderText.FirmwareUntested, text));
    }
}
