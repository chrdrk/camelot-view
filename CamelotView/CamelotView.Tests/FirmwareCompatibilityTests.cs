using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// Il giudizio sul firmware di un registratore dalla versione che dichiara. Le stringhe di
/// prova sono forme plausibili: il programma non deve dipendere da come è scritta la versione.
/// </summary>
public class FirmwareCompatibilityTests
{
    [Theory]
    [InlineData("1.2.2", 1, 2, 2)]
    [InlineData("V1.2.2_170928", 1, 2, 2)]
    [InlineData("v1.3.3 build 20180827", 1, 3, 3)]
    [InlineData("IPNVR_V4.0_151215", 4, 0, 0)]
    [InlineData("  Version: 10.12.7 (Official)", 10, 12, 7)]
    public void La_versione_si_legge_qualunque_cosa_abbia_intorno(string declared, int major, int minor, int patch)
    {
        Assert.Equal(new Version(major, minor, patch), FirmwareCompatibility.ParseVersion(declared));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Official Version")]
    [InlineData("170928")]
    public void Senza_un_numero_di_versione_non_si_inventa_niente(string? declared)
    {
        Assert.Null(FirmwareCompatibility.ParseVersion(declared));

        var verdict = FirmwareCompatibility.ForRecorder(declared);
        Assert.Equal(FirmwareSupport.Untested, verdict.Level);
        Assert.Contains("non dichiara la versione", verdict.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void La_versione_provata_viene_riconosciuta()
    {
        var verdict = FirmwareCompatibility.ForRecorder("V1.2.2_170928");

        Assert.Equal(FirmwareSupport.Tested, verdict.Level);
        Assert.Equal("1.2.2", verdict.Version);
        Assert.Contains("è stato provato", verdict.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1.3.3")]
    [InlineData("V1.2.5_171114")]
    [InlineData("1.3.0")]
    public void La_stessa_linea_non_e_provata_ma_ha_la_stessa_interfaccia(string declared)
    {
        var verdict = FirmwareCompatibility.ForRecorder(declared);

        Assert.Equal(FirmwareSupport.SameInterface, verdict.Level);
        Assert.Contains("stessa interfaccia", verdict.Message, StringComparison.Ordinal);
        Assert.Contains(verdict.Version, verdict.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("4.0")]
    [InlineData("1.4.14_89310")]
    [InlineData("2.3.15.7")]
    [InlineData("1.1")]
    public void Le_altre_versioni_sono_dichiarate_mai_provate(string declared)
    {
        var verdict = FirmwareCompatibility.ForRecorder(declared);

        Assert.Equal(FirmwareSupport.Untested, verdict.Level);
        Assert.Contains("mai provato", verdict.Message, StringComparison.Ordinal);
    }
}
