using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>La barra di stato della finestra principale: pallino, conto dei flussi, movimento.</summary>
public class StatusBarViewModelTests
{
    private static AppConfig Config(string nvrIp = "192.0.2.10")
    {
        var config = new AppConfig
        {
            Cameras =
            [
                new CameraConfig { Channel = 1, Name = "Ingresso" },
                new CameraConfig { Channel = 2, Name = "Cortile" },
                new CameraConfig { Channel = 3, Name = "Garage" },
            ]
        };
        config.Nvr.Ip = nvrIp;
        return config;
    }

    [Fact]
    public void Senza_telecamere_a_video_il_pallino_è_spento_e_resta_solo_la_sorgente()
    {
        var status = new StatusBarViewModel(Config());

        Assert.Null(status.Refresh([], liveVisible: true));

        Assert.Equal(StreamHealth.Idle, status.Health);
        Assert.Equal("NVR 192.0.2.10", status.ConnectionText);
    }

    [Fact]
    public void Tutti_collegati_danno_il_verde_e_il_conto()
    {
        var status = new StatusBarViewModel(Config());
        status.SetStreamStatus(1, CameraStatus.Connected);
        status.SetStreamStatus(2, CameraStatus.Connected);

        Assert.Null(status.Refresh([1, 2], liveVisible: true));

        Assert.Equal(StreamHealth.AllConnected, status.Health);
        Assert.Equal("NVR 192.0.2.10 · 2/2 stream", status.ConnectionText);
    }

    [Fact]
    public void Un_flusso_ancora_in_collegamento_dà_il_giallo()
    {
        var status = new StatusBarViewModel(Config());
        status.SetStreamStatus(1, CameraStatus.Connected);
        status.SetStreamStatus(2, CameraStatus.Connecting);

        status.Refresh([1, 2, 3], liveVisible: true);       // del 3 non è ancora arrivato niente

        Assert.Equal(StreamHealth.Partial, status.Health);
        Assert.Equal("NVR 192.0.2.10 · 1/3 stream", status.ConnectionText);
    }

    [Fact]
    public void Un_errore_dà_il_rosso_e_l_avviso_solo_sul_dal_vivo()
    {
        var status = new StatusBarViewModel(Config());
        status.SetStreamStatus(1, CameraStatus.Error);
        status.SetStreamStatus(2, CameraStatus.Error);
        status.SetStreamStatus(3, CameraStatus.Connected);

        Assert.Equal("2 stream in errore: riconnessione automatica in corso", status.Refresh([1, 2, 3], liveVisible: true));
        Assert.Equal(StreamHealth.Error, status.Health);

        Assert.Null(status.Refresh([1, 2, 3], liveVisible: false));
        Assert.Equal(StreamHealth.Error, status.Health);
    }

    [Fact]
    public void Contano_solo_i_canali_a_video_e_un_canale_tolto_non_ricorda_lo_stato()
    {
        var status = new StatusBarViewModel(Config());
        status.SetStreamStatus(1, CameraStatus.Connected);
        status.SetStreamStatus(2, CameraStatus.Error);

        Assert.Null(status.Refresh([1], liveVisible: true));      // il 2 è in errore ma non è a video
        Assert.Equal(StreamHealth.AllConnected, status.Health);

        status.ForgetStream(1);
        status.Refresh([1], liveVisible: true);                     // riquadro rimesso: si riparte da «nessuna notizia»
        Assert.Equal(StreamHealth.Partial, status.Health);

        status.SetStreamStatus(3, CameraStatus.Connected);
        status.ForgetAllStreams();
        status.Refresh([3], liveVisible: true);
        Assert.Equal("NVR 192.0.2.10 · 0/1 stream", status.ConnectionText);
    }

    [Theory]
    [InlineData("192.0.2.10", true, "NVR 192.0.2.10")]
    [InlineData("", true, "Telecamere dirette")]
    [InlineData("", false, "Nessun dispositivo configurato")]
    public void La_sorgente_dice_a_che_cosa_è_collegato_il_programma(string nvrIp, bool directCamera, string expected)
    {
        var config = Config(nvrIp);
        if (directCamera) config.Cameras[0].DirectIp = "192.0.2.21";

        Assert.Equal(expected, new StatusBarViewModel(config).ConnectionLabel);
    }

    [Fact]
    public void Cambiata_la_configurazione_la_scritta_torna_alla_sola_sorgente()
    {
        var config = Config();
        var status = new StatusBarViewModel(config);
        status.SetStreamStatus(1, CameraStatus.Connected);
        status.Refresh([1], liveVisible: true);

        config.Nvr.Ip = "192.0.2.11";
        status.ResetConnection();

        Assert.Equal("NVR 192.0.2.11", status.ConnectionText);
    }

    [Fact]
    public void Il_movimento_dice_quale_telecamera_e_quando_poi_resta_come_ultimo()
    {
        var status = new StatusBarViewModel(Config());
        var at = new DateTime(2026, 12, 1, 14, 5, 9, DateTimeKind.Local);

        status.ShowMotion(2, active: true, at);
        Assert.Equal("⚠ Movimento: Cortile · 14:05:09", status.MotionText);
        Assert.True(status.IsMotionActive);

        status.ShowMotion(2, active: false, at.AddSeconds(5));
        Assert.Equal("Ultimo movimento: Cortile · 14:05:14", status.MotionText);
        Assert.False(status.IsMotionActive);
    }

    [Fact]
    public void Il_movimento_di_un_canale_senza_nome_in_configurazione_usa_il_numero()
    {
        var status = new StatusBarViewModel(Config());

        status.ShowMotion(9, active: true, new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Local));

        Assert.Equal("⚠ Movimento: Camera 9 · 08:00:00", status.MotionText);
    }
}
