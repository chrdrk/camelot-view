using System.IO;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>Le righe del registro: forma, livelli, e nessuna credenziale che ci finisca dentro.</summary>
public class LogWriterTests
{
    private static readonly DateTime Noon = new(2025, 1, 2, 12, 34, 56, 789);

    private static (LogWriter Log, StringWriter Output) Create(LogLevel minimum = LogLevel.Info)
    {
        var output = new StringWriter();
        return (new LogWriter(output, () => Noon) { MinimumLevel = minimum }, output);
    }

    [Fact]
    public void Una_riga_dice_quando_con_che_livello_e_chi_scrive()
    {
        var (log, output) = Create();

        log.Write(LogLevel.Info, "Playback", "Velocità x4");

        Assert.Equal("[12:34:56.789] INFO  [Playback] Velocità x4" + Environment.NewLine, output.ToString());
    }

    [Theory]
    [InlineData(LogLevel.Info, LogLevel.Debug, false)]
    [InlineData(LogLevel.Info, LogLevel.Info, true)]
    [InlineData(LogLevel.Info, LogLevel.Error, true)]
    [InlineData(LogLevel.Debug, LogLevel.Debug, true)]
    [InlineData(LogLevel.Warning, LogLevel.Info, false)]
    public void Sotto_il_livello_minimo_non_si_scrive(LogLevel minimum, LogLevel level, bool written)
    {
        var (log, output) = Create(minimum);

        log.Write(level, "Test", "riga");

        Assert.Equal(written, output.ToString().Length > 0);
    }

    [Fact]
    public void Un_errore_porta_con_sé_l_eccezione_completa()
    {
        var (log, output) = Create();

        log.Write(LogLevel.Error, "Recordings", "Ricerca fallita", new InvalidOperationException("dettaglio"));

        var text = output.ToString();
        Assert.Contains("ERRORE [Recordings] Ricerca fallita", text, StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException: dettaglio", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Play rtsp://admin:segreto@192.0.2.10:554/ch01.264", "Play rtsp://***@192.0.2.10:554/ch01.264")]
    [InlineData("Play rtsp://admin@192.0.2.10/ch01.264 (da 0 s)", "Play rtsp://***@192.0.2.10/ch01.264 (da 0 s)")]
    [InlineData("due: rtsp://a:b@192.0.2.10/x e http://c:d@192.0.2.11/y", "due: rtsp://***@192.0.2.10/x e http://***@192.0.2.11/y")]
    [InlineData("rtsp://192.0.2.10:554/ch01.264", "rtsp://192.0.2.10:554/ch01.264")]             // niente da togliere
    [InlineData("scrivi a nome@example.com", "scrivi a nome@example.com")]                       // non è un indirizzo con credenziali
    [InlineData("rtsp://192.0.2.10/percorso@strano", "rtsp://192.0.2.10/percorso@strano")]       // la «@» nel percorso resta
    public void Le_credenziali_negli_indirizzi_vengono_tolte(string message, string expected)
    {
        Assert.Equal(expected, LogWriter.MaskCredentials(message));
    }

    [Fact]
    public void Le_credenziali_non_arrivano_nel_registro_nemmeno_dentro_un_eccezione()
    {
        var (log, output) = Create();

        log.Write(LogLevel.Error, "Camera", "Apertura di rtsp://admin:segreto@192.0.2.10/ch01.264 fallita",
            new IOException("rtsp://admin:segreto@192.0.2.10/ch01.264 non risponde"));

        Assert.DoesNotContain("segreto", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("admin", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Una_destinazione_chiusa_non_ferma_il_programma()
    {
        var output = new StringWriter();
        var log = new LogWriter(output);
        output.Dispose();

        log.Write(LogLevel.Info, "Test", "riga");   // non deve lanciare
    }
}
