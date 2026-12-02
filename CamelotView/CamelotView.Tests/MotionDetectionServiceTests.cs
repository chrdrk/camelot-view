using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// Il rilevamento del movimento per confronto dei fotogrammi (il ripiego), con fotogrammi scritti
/// a mano al posto di LibVLC. I giri di analisi si chiamano direttamente, senza aspettare il timer.
/// Conta soprattutto che un errore in un giro non fermi il rilevamento: il giro gira su un thread
/// del pool, dove un'eccezione non gestita chiuderebbe il programma.
/// </summary>
public class MotionDetectionServiceTests
{
    private static readonly byte[] Dark = new byte[100];
    private static readonly byte[] Light = Enumerable.Repeat((byte)255, 100).ToArray();

    /// <summary>Fotogrammi a copione: per ogni canale, cosa restituire alla chiamata n (da 0).</summary>
    private sealed class ScriptedFrames(Func<int, int, byte[]?> script) : IFrameSource
    {
        private readonly Dictionary<int, int> _calls = new();

        public void EnableCapture(int channel, int width, int height) { }

        public void DisableCapture(int channel) { }

        public byte[]? GetLastFrame(int channel)
        {
            int n = _calls.GetValueOrDefault(channel);
            _calls[channel] = n + 1;
            return script(channel, n);
        }
    }

    /// <summary>Un servizio avviato sui canali dati, con il timer così lento da non scattare mai durante il test.</summary>
    private static MotionDetectionService Started(Func<int, int, byte[]?> script, params int[] channels)
    {
        var service = new MotionDetectionService(new ScriptedFrames(script)) { AnalysisIntervalMs = 3_600_000 };
        service.Start(channels);
        return service;
    }

    private static List<(int Channel, bool Motion)> Record(MotionDetectionService service)
    {
        var events = new List<(int, bool)>();
        service.MotionStateChanged += (_, e) => events.Add((e.Channel, e.IsMotionDetected));
        return events;
    }

    [Fact]
    public void Due_fotogrammi_diversi_danno_un_movimento()
    {
        using var service = Started((_, n) => n == 0 ? Dark : Light, 1);
        var events = Record(service);

        service.AnalyzeOnce();
        service.AnalyzeOnce();

        Assert.Equal(new[] { (1, true) }, events);
    }

    [Fact]
    public void Un_errore_in_un_giro_non_ferma_i_giri_successivi()
    {
        using var service = Started((_, n) => n switch
        {
            0 => throw new InvalidOperationException("fotogramma non disponibile"),
            1 => Dark,
            _ => Light
        }, 1);
        var events = Record(service);

        service.AnalyzeOnce();      // l'errore resta nel giro: non esce
        service.AnalyzeOnce();
        service.AnalyzeOnce();

        Assert.Equal(new[] { (1, true) }, events);
    }

    [Fact]
    public void Un_canale_che_fallisce_non_ferma_gli_altri()
    {
        using var service = Started((ch, n) => ch == 1
            ? throw new InvalidOperationException("canale guasto")
            : n == 0 ? Dark : Light, 1, 2);
        var events = Record(service);

        service.AnalyzeOnce();
        service.AnalyzeOnce();

        Assert.Equal(new[] { (2, true) }, events);
    }

    [Fact]
    public void Un_errore_di_chi_ascolta_non_ferma_la_fine_del_movimento()
    {
        using var service = Started((_, n) => n == 0 ? Dark : Light, 1);
        service.MotionCooldownMs = 0;
        var events = Record(service);
        service.MotionStateChanged += (_, _) => throw new InvalidOperationException("chi ascolta ha un difetto");

        service.AnalyzeOnce();
        service.AnalyzeOnce();      // movimento: chi ascolta lancia
        Thread.Sleep(20);
        service.AnalyzeOnce();      // fotogramma uguale al precedente: il movimento finisce, e chi ascolta lancia di nuovo

        Assert.Equal(new[] { (1, true), (1, false) }, events);
    }

    [Fact]
    public void Dopo_lo_stop_un_giro_non_fa_niente()
    {
        int calls = 0;
        using var service = Started((_, _) =>
        {
            calls++;
            return Dark;
        }, 1);

        service.Stop();
        service.AnalyzeOnce();

        Assert.Equal(0, calls);
    }
}
