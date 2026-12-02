using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// The verdict on a recorder's firmware from the version it declares. The test strings are
/// plausible forms: the program must not depend on how the version is written.
/// </summary>
public class FirmwareCompatibilityTests
{
    [Theory]
    [InlineData("1.2.2", 1, 2, 2)]
    [InlineData("V1.2.2_170928", 1, 2, 2)]
    [InlineData("v1.3.3 build 20180827", 1, 3, 3)]
    [InlineData("IPNVR_V4.0_151215", 4, 0, 0)]
    [InlineData("  Version: 10.12.7 (Official)", 10, 12, 7)]
    public void The_version_is_read_whatever_surrounds_it(string declared, int major, int minor, int patch)
    {
        Assert.Equal(new Version(major, minor, patch), FirmwareCompatibility.ParseVersion(declared));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Official Version")]
    [InlineData("170928")]
    public void Without_a_version_number_nothing_is_invented(string? declared)
    {
        Assert.Null(FirmwareCompatibility.ParseVersion(declared));

        var verdict = FirmwareCompatibility.ForRecorder(declared);
        Assert.Equal(FirmwareSupport.Untested, verdict.Level);
        Assert.Contains("does not declare its firmware version", verdict.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_tested_version_is_recognized()
    {
        var verdict = FirmwareCompatibility.ForRecorder("V1.2.2_170928");

        Assert.Equal(FirmwareSupport.Tested, verdict.Level);
        Assert.Equal("1.2.2", verdict.Version);
        Assert.Contains("the program was tested on", verdict.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1.3.3")]
    [InlineData("V1.2.5_171114")]
    [InlineData("1.3.0")]
    public void The_same_line_is_not_tested_but_has_the_same_interface(string declared)
    {
        var verdict = FirmwareCompatibility.ForRecorder(declared);

        Assert.Equal(FirmwareSupport.SameInterface, verdict.Level);
        Assert.Contains("same interface", verdict.Message, StringComparison.Ordinal);
        Assert.Contains(verdict.Version, verdict.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("4.0")]
    [InlineData("1.4.14_89310")]
    [InlineData("2.3.15.7")]
    [InlineData("1.1")]
    public void Other_versions_are_declared_never_tested(string declared)
    {
        var verdict = FirmwareCompatibility.ForRecorder(declared);

        Assert.Equal(FirmwareSupport.Untested, verdict.Level);
        Assert.Contains("never tested", verdict.Message, StringComparison.Ordinal);
    }
}
