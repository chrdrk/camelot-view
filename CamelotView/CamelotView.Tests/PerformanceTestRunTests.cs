using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// La valutazione della prova prestazioni, su letture inventate: un PC che regge, uno con il
/// processore saturo, uno che perde fotogrammi senza processore saturo, e i casi in cui i
/// dati non arrivano proprio (telecamera, registratore o rete), che non vanno addebitati al PC.
/// </summary>
public class PerformanceTestRunTests
{
    private const long UsualBytes = 500_000;

    /// <summary>
    /// Simula <paramref name="seconds"/> letture di un secondo. <paramref name="perSecond"/> dà
    /// fotogrammi mostrati e persi; <paramref name="bytes"/> i byte arrivati (di norma regolari).
    /// </summary>
    private static PerformanceReport Run(int seconds, Func<int, int, (int Shown, int Lost)> perSecond, int channels = 2,
        double systemCpu = 20, double freeMemory = 50, Func<int, int, long>? bytes = null)
    {
        var run = new PerformanceTestRun();
        var totals = new (int Shown, int Lost, long Bytes)[channels];
        run.Add(Sample(0));
        for (int second = 1; second <= seconds; second++)
        {
            for (int channel = 0; channel < channels; channel++)
            {
                var (shown, lost) = perSecond(channel, second);
                totals[channel] = (totals[channel].Shown + shown, totals[channel].Lost + lost,
                                   totals[channel].Bytes + (bytes?.Invoke(channel, second) ?? UsualBytes));
            }
            run.Add(Sample(1));
        }
        return run.Evaluate();

        PerformanceSample Sample(double interval) => new(
            interval,
            Enumerable.Range(0, channels).ToDictionary(c => c + 1, c => new StreamCounters(totals[c].Shown, totals[c].Lost, 0, 0, totals[c].Bytes)),
            10, systemCpu, 800, freeMemory);
    }

    [Fact]
    public void Flussi_regolari_e_PC_scarico_danno_esito_buono()
    {
        // I contatori di LibVLC oscillano di qualche fotogramma da un secondo all'altro
        var report = Run(30, (c, s) => (s % 2 == 0 ? 27 : 23, 0));

        Assert.Equal(PerformanceLevel.Good, report.Level);
        Assert.All(report.Streams, s => Assert.Equal(25.0, s.ShownPerSecond, 1));
        Assert.All(report.Streams, s => Assert.Equal(0, s.LocalStutterSeconds + s.ArrivalGapSeconds));
        Assert.Empty(report.Suggestions);
    }

    [Fact]
    public void Fotogrammi_persi_con_processore_saturo_danno_esito_insufficiente_e_indicano_il_processore()
    {
        var report = Run(30, (c, s) => (21, 5), systemCpu: 96);

        Assert.Equal(PerformanceLevel.Insufficient, report.Level);
        Assert.All(report.Streams, s => Assert.True(s.LostPercent > 15));
        Assert.Contains(report.Findings, f => f.Contains("processore è saturo", StringComparison.Ordinal));
    }

    [Fact]
    public void Fotogrammi_persi_senza_processore_saturo_indicano_la_scheda_video()
    {
        var report = Run(30, (c, s) => (22, 3), systemCpu: 30);

        Assert.Equal(PerformanceLevel.Insufficient, report.Level);
        Assert.Contains(report.Suggestions, s => s.Contains("scheda video", StringComparison.Ordinal));
    }

    [Fact]
    public void Scatti_con_i_dati_che_arrivano_regolari_sono_a_carico_del_PC_anche_senza_fotogrammi_persi()
    {
        // Un secondo su tre a video va un terzo dei fotogrammi, ma dalla rete arriva tutto
        var report = Run(30, (c, s) => (s % 3 == 0 ? 8 : 25, 0));

        Assert.Equal(PerformanceLevel.Insufficient, report.Level);
        Assert.All(report.Streams, s => Assert.Equal(10, s.LocalStutterSeconds));
        Assert.All(report.Streams, s => Assert.Equal(0, s.ArrivalGapSeconds));
    }

    [Fact]
    public void Una_sola_telecamera_che_perde_fotogrammi_fra_tante_regolari_non_e_colpa_del_PC()
    {
        // Sei telecamere, processore scarico: solo la seconda perde il 5% (come una telecamera
        // con il flusso irregolare). Un PC in affanno li perderebbe su tutte
        var report = Run(30, (c, s) => c == 1 ? (20, s % 2 == 0 ? 2 : 0) : (25, 0), channels: 6, systemCpu: 12);

        Assert.Equal(PerformanceLevel.Good, report.Level);
        Assert.NotEqual(PerformanceLevel.Good, report.Streams[1].Level);
        Assert.Contains(report.Findings, f => f.Contains("non in questo PC", StringComparison.Ordinal));
    }

    [Fact]
    public void I_fotogrammi_persi_su_flussi_che_arrivano_gia_incompleti_non_sono_colpa_del_PC()
    {
        // Tre telecamere su sei perdono fotogrammi, ma il controllo dei tempi dice che i loro
        // flussi arrivano rallentati: il PC non c'entra (caso misurato su un impianto)
        var run = new PerformanceTestRun();
        var totals = new int[6, 2];
        run.Add(Sample(0));
        for (int second = 1; second <= 30; second++)
        {
            for (int c = 0; c < 6; c++) { totals[c, 0] += c < 3 ? 21 : 25; totals[c, 1] += c < 3 ? 2 : 0; }
            run.Add(Sample(1));
        }
        PerformanceSample Sample(double interval) => new(interval,
            Enumerable.Range(0, 6).ToDictionary(c => c + 1, c => new StreamCounters(totals[c, 0], totals[c, 1], 0, 0, 500_000L * totals[c, 0] / 25)),
            10, 12, 800, 50);

        Assert.Equal(PerformanceLevel.Insufficient, run.Evaluate().Level);

        var report = run.Evaluate(new HashSet<int> { 1, 2, 3 });
        Assert.Equal(PerformanceLevel.Good, report.Level);
        Assert.True(report.Streams[0].SourceLimited);
        Assert.False(report.Streams[5].SourceLimited);
        Assert.Contains(report.Findings, f => f.Contains("non contano in questo giudizio", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Findings, f => f.Contains("non stavano riproducendo", StringComparison.Ordinal));
    }

    [Fact]
    public void Molte_telecamere_che_perdono_fotogrammi_restano_colpa_del_PC()
    {
        var report = Run(30, (c, s) => c < 3 ? (21, 3) : (25, 0), channels: 6, systemCpu: 12);

        Assert.Equal(PerformanceLevel.Insufficient, report.Level);
    }

    [Fact]
    public void Pochi_fotogrammi_persi_danno_esito_al_limite()
    {
        // 4% di persi sul primo canale: sopra il rumore di fondo, sotto la soglia degli scatti evidenti
        var report = Run(50, (c, s) => (c == 0 && s % 2 == 0 ? 23 : 25, c == 0 && s % 2 == 0 ? 2 : 0));

        Assert.Equal(PerformanceLevel.Borderline, report.Level);
        Assert.Equal(PerformanceLevel.Borderline, report.Streams[0].Level);
        Assert.Equal(PerformanceLevel.Good, report.Streams[1].Level);
    }

    [Fact]
    public void Il_rumore_di_fondo_dei_fotogrammi_persi_non_abbassa_l_esito()
    {
        // Un fotogramma perso ogni quattro secondi (1%): succede anche a PC scarico
        var report = Run(40, (c, s) => (25, s % 4 == 0 ? 1 : 0), channels: 6);

        Assert.Equal(PerformanceLevel.Good, report.Level);
        Assert.All(report.Streams, s => Assert.Equal(PerformanceLevel.Good, s.Level));
    }

    [Fact]
    public void Una_telecamera_a_cui_non_arrivano_i_dati_non_e_colpa_del_PC()
    {
        // Il canale 1 resta tre secondi senza dati, poi li riceve tutti insieme e ne scarta
        // dieci perché ormai in ritardo: né il buco né quella coda vanno addebitati al PC
        var report = Run(30,
            (c, s) => c == 0 && s is >= 10 and <= 12 ? (0, 0) : c == 0 && s == 13 ? (25, 10) : (25, 0),
            bytes: (c, s) => c == 0 && s is >= 10 and <= 12 ? 0 : UsualBytes);

        Assert.Equal(PerformanceLevel.Good, report.Level);
        Assert.Equal(3, report.Streams[0].ArrivalGapSeconds);
        Assert.Equal(0, report.Streams[0].LocalStutterSeconds);
        Assert.Equal(0.0, report.Streams[0].LostPercent, 3);
        Assert.Equal(0, report.SharedArrivalGapSeconds);
        Assert.Contains(report.Findings, f => f.Contains("Non dipende da questo PC", StringComparison.Ordinal));
    }

    [Fact]
    public void Dati_che_non_arrivano_da_piu_telecamere_negli_stessi_secondi_indicano_il_registratore()
    {
        var report = Run(30,
            (c, s) => s is 10 or 11 ? (2, 0) : (25, 0),
            channels: 4,
            bytes: (c, s) => s is 10 or 11 ? UsualBytes / 10 : UsualBytes);

        Assert.Equal(PerformanceLevel.Good, report.Level);
        Assert.Equal(2, report.SharedArrivalGapSeconds);
        Assert.Contains(report.Findings, f => f.Contains("registratore", StringComparison.Ordinal));
        Assert.Contains(report.Suggestions, s => s.Contains("Alleggerisci il registratore", StringComparison.Ordinal));
    }

    [Fact]
    public void Processore_molto_impegnato_o_memoria_quasi_finita_abbassano_un_esito_buono()
    {
        Assert.Equal(PerformanceLevel.Borderline, Run(20, (c, s) => (25, 0), systemCpu: 78).Level);
        Assert.Equal(PerformanceLevel.Borderline, Run(20, (c, s) => (25, 0), freeMemory: 6).Level);
    }

    [Fact]
    public void Un_flusso_riconnesso_durante_la_prova_non_produce_numeri_negativi()
    {
        var run = new PerformanceTestRun();
        run.Add(new PerformanceSample(0, new Dictionary<int, StreamCounters> { [1] = new(1000, 0, 0, 0) }, 0, 0, 0, 100));
        run.Add(new PerformanceSample(1, new Dictionary<int, StreamCounters> { [1] = new(1025, 0, 0, 0) }, 10, 20, 800, 50));
        run.Add(new PerformanceSample(1, new Dictionary<int, StreamCounters> { [1] = new(3, 0, 0, 0) }, 10, 20, 800, 50));      // ripartito da zero
        run.Add(new PerformanceSample(1, new Dictionary<int, StreamCounters> { [1] = new(28, 0, 0, 0) }, 10, 20, 800, 50));

        var stream = Assert.Single(run.Evaluate().Streams);
        Assert.Equal(25.0, stream.ShownPerSecond, 1);
        Assert.Equal(1, stream.SourceGlitches);
    }

    [Fact]
    public void Senza_flussi_misurabili_l_esito_dice_che_la_prova_non_e_riuscita()
    {
        var run = new PerformanceTestRun();
        run.Add(new PerformanceSample(0, new Dictionary<int, StreamCounters>(), 0, 0, 0, 100));
        run.Add(new PerformanceSample(1, new Dictionary<int, StreamCounters>(), 10, 20, 800, 50));

        Assert.Equal(PerformanceLevel.NoData, run.Evaluate().Level);
    }
}
