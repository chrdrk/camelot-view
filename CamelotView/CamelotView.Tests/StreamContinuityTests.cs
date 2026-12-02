using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// Il giudizio sulla continuità di un flusso dai tempi dei fotogrammi, su sequenze inventate
/// che ricalcano quelle misurate: flussi regolari, il difetto visto su un canale vero (video
/// consegnato al 66% con un salto di 4 secondi ogni 13) e i casi limite del contatore.
/// </summary>
public class StreamContinuityTests
{
    private const uint Step25 = 3600;     // 40 ms a 90 kHz

    /// <summary>Flusso regolare: un fotogramma ogni <paramref name="stepTicks"/>, consegnato in tempo reale.</summary>
    private static ContinuityAnalyzer Regular(double seconds, uint stepTicks = Step25, uint first = 1000)
    {
        var analyzer = new ContinuityAnalyzer();
        uint ts = first;
        for (double t = 0; t < seconds; t += stepTicks / ContinuityAnalyzer.ClockRate)
        {
            analyzer.AddFrame(ts, t);
            ts = unchecked(ts + stepTicks);
        }
        return analyzer;
    }

    [Fact]
    public void Un_flusso_regolare_a_25_fotogrammi_e_completo()
    {
        var result = Regular(20).Build();

        Assert.True(result.IsComplete);
        Assert.Equal(25.0, result.FramesPerSecond, 1);
        Assert.Equal(1.0, result.Pace, 2);
        Assert.Empty(result.Jumps);
        Assert.Equal("completo", result.Describe());
    }

    [Fact]
    public void Il_flusso_secondario_a_15_fotogrammi_con_passi_alterni_e_completo()
    {
        // Le telecamere ricavano 15 fotogrammi da 25: passi da 80, 80 e 40 ms
        var analyzer = new ContinuityAnalyzer();
        uint ts = 0; double t = 0;
        uint[] pattern = { 7200, 7200, 3600 };
        for (int i = 0; i < 300; i++)
        {
            analyzer.AddFrame(ts, t);
            ts += pattern[i % 3];
            t += pattern[i % 3] / ContinuityAnalyzer.ClockRate;
        }

        var result = analyzer.Build();
        Assert.True(result.IsComplete);
        Assert.Equal(15.0, result.FramesPerSecond, 1);
    }

    [Fact]
    public void Il_difetto_visto_dal_vero_viene_riconosciuto_video_rallentato_e_salti_in_avanti()
    {
        // I fotogrammi hanno tempi regolari ma arrivano ogni 60 ms invece di 40; ogni 13 secondi
        // d'orologio la sorgente salta avanti di 4,3 secondi per rimettersi in pari
        var analyzer = new ContinuityAnalyzer();
        uint ts = 5000; double nextJump = 13;
        for (double t = 0; t < 45; t += 0.0606)
        {
            if (t >= nextJump)
            {
                ts += (uint)(4.3 * ContinuityAnalyzer.ClockRate);
                nextJump += 13;
            }
            analyzer.AddFrame(ts, t);
            ts += Step25;
        }

        var result = analyzer.Build();
        Assert.False(result.IsComplete);
        Assert.Equal(3, result.Jumps.Count);
        Assert.Equal(12.9, result.MissingSeconds, 1);
        Assert.InRange(result.Pace, 0.62, 0.70);
        Assert.Equal(13.0, result.Jumps[0].AtSeconds, 0);
        Assert.Contains("3 salti", result.Describe(), StringComparison.Ordinal);
    }

    [Fact]
    public void Un_flusso_consegnato_piano_ma_senza_salti_risulta_rallentato()
    {
        var analyzer = new ContinuityAnalyzer();
        uint ts = 0;
        for (double t = 0; t < 20; t += 0.0606)
        {
            analyzer.AddFrame(ts, t);
            ts += Step25;
        }

        var result = analyzer.Build();
        Assert.False(result.IsComplete);
        Assert.Empty(result.Jumps);
        Assert.Contains("rallentato", result.Describe(), StringComparison.Ordinal);
    }

    [Fact]
    public void Il_giro_del_contatore_dei_tempi_non_viene_scambiato_per_un_salto()
    {
        // Il contatore a 32 bit ricomincia da zero durante il controllo
        var result = Regular(20, first: uint.MaxValue - 100 * Step25).Build();

        Assert.True(result.IsComplete);
        Assert.Empty(result.Jumps);
    }

    [Fact]
    public void Tempi_che_tornano_indietro_segnalano_un_flusso_ripartito()
    {
        var analyzer = new ContinuityAnalyzer();
        uint ts = 9_000_000; double t = 0;
        for (int i = 0; i < 400; i++)
        {
            if (i == 200) ts = 1000;                      // la sorgente ha riavviato il flusso
            analyzer.AddFrame(ts, t);
            ts += Step25;
            t += 0.04;
        }

        var result = analyzer.Build();
        Assert.False(result.IsComplete);
        Assert.Single(result.Jumps);
    }

    [Fact]
    public void Un_silenzio_lungo_con_i_tempi_regolari_e_una_interruzione()
    {
        // Tre secondi senza che arrivi niente, poi i fotogrammi arretrati tutti insieme
        var analyzer = new ContinuityAnalyzer();
        uint ts = 0;
        for (int i = 0; i < 500; i++)
        {
            double due = i * 0.04;
            analyzer.AddFrame(ts, due is > 8 and < 11 ? 11 : due);
            ts += Step25;
        }

        var result = analyzer.Build();
        Assert.False(result.IsComplete);
        Assert.Empty(result.Jumps);
        Assert.Contains("interruzione", result.Describe(), StringComparison.Ordinal);
    }

    [Fact]
    public void Senza_fotogrammi_il_controllo_non_e_valido()
    {
        var analyzer = new ContinuityAnalyzer();
        analyzer.AddFrame(0, 0);

        var result = analyzer.Build();
        Assert.False(result.Measured);
        Assert.False(result.IsComplete);
        Assert.Equal("non controllato", result.Describe());
    }

    [Fact]
    public void Il_riepilogo_distingue_tutti_completi_da_uno_incompleto_e_dice_quale()
    {
        var ok = Regular(20).Build();
        var slow = new ContinuityAnalyzer();
        uint ts = 0;
        for (double t = 0; t < 20; t += 0.0606) { slow.AddFrame(ts, t); ts += Step25; }

        var allGood = ContinuitySummary.Build(new[] { ("Camera 1", ok), ("Camera 3", ok) });
        Assert.True(allGood.AllComplete);
        Assert.Equal("Flussi in arrivo: tutti completi", allGood.Headline);
        Assert.Empty(allGood.Suggestions);

        var oneBad = ContinuitySummary.Build(new[] { ("Camera 1", ok), ("Camera 2", slow.Build()), ("Camera 3", ok) });
        Assert.False(oneBad.AllComplete);
        Assert.Equal("Flussi in arrivo: 1 su 3 incompleto", oneBad.Headline);
        Assert.Contains(oneBad.Findings, f => f.Contains("Camera 2", StringComparison.Ordinal));
        Assert.Contains(oneBad.Findings, f => f.Contains("Questo PC non c'entra", StringComparison.Ordinal));
    }

    [Fact]
    public void Se_nessun_flusso_si_lascia_controllare_il_riepilogo_lo_dice()
    {
        var none = ContinuitySummary.Build(new[] { ("Camera 1", ContinuityResult.Failed("rifiutato")) });

        Assert.False(none.AllComplete);
        Assert.Equal("Flussi in arrivo: non controllati", none.Headline);
    }
}
