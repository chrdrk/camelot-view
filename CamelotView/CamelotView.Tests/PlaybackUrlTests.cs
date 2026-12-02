using CamelotView.Models;

namespace CamelotView.Tests;

public class PlaybackUrlTests
{
    private static readonly DateTime Start = new(2026, 11, 27, 9, 0, 55);
    private static readonly DateTime Stop = new(2026, 11, 27, 9, 5, 0);

    [Fact]
    public void L_URL_veloce_cambia_solo_il_path()
    {
        var config = new AppConfig();
        var normal = config.GetPlaybackUrl(4, Start, Stop);
        var fast = config.GetFastPlaybackUrl(4, Start, Stop);

        Assert.Contains("/recording?", normal, StringComparison.Ordinal);
        Assert.Equal(normal.Replace("/recording?", "/recording_comb?", StringComparison.Ordinal), fast);
        Assert.Contains("ch=4", fast, StringComparison.Ordinal);
        Assert.Contains("start=20261127090055", fast, StringComparison.Ordinal);
        Assert.Contains("stop=20261127090500", fast, StringComparison.Ordinal);
    }

    [Fact]
    public void Il_flusso_secondario_e_stream_1()
    {
        var config = new AppConfig();
        var main = config.GetFastPlaybackUrl(2, Start, Stop);
        var sub = config.GetFastPlaybackUrl(2, Start, Stop, subStream: true);

        Assert.Contains("stream=0", main, StringComparison.Ordinal);
        Assert.Equal(main!.Replace("stream=0", "stream=1", StringComparison.Ordinal), sub);
    }

    [Fact]
    public void Con_un_modello_di_URL_di_un_altro_produttore_il_modo_veloce_non_c_e()
    {
        var config = new AppConfig
        {
            RtspPlaybackTemplate = "rtsp://{username}:{password}@{ip}:{port}/Streaming/tracks/{channel}01?starttime={start}&endtime={stop}"
        };

        Assert.Null(config.GetFastPlaybackUrl(1, Start, Stop));
        Assert.Null(config.GetFastPlaybackUrl(1, Start, Stop, subStream: true));
    }

    [Fact]
    public void Senza_il_parametro_stream_non_si_puo_chiedere_il_secondario()
    {
        var config = new AppConfig
        {
            RtspPlaybackTemplate = "rtsp://{username}:{password}@{ip}:{port}/recording?ch={channel}&start={start}&stop={stop}"
        };

        Assert.NotNull(config.GetFastPlaybackUrl(1, Start, Stop));
        Assert.Null(config.GetFastPlaybackUrl(1, Start, Stop, subStream: true));
    }
}
