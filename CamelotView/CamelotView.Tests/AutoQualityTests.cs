using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>La qualità «Auto»: quanto è largo il video in un riquadro e quale flusso basta a riempirlo.</summary>
public class AutoQualityTests
{
    private static CameraConfig Camera(params (string Quality, int Width, int Height)[] streams) => new()
    {
        Channel = 1,
        DetectedStreams = streams.Select(s => new StreamInfo { Quality = s.Quality, Width = s.Width, Height = s.Height }).ToList()
    };

    private static readonly CameraConfig TwoStreams = Camera(("main", 1920, 1080), ("sub", 640, 360));

    // ---------------------------------------------------------------- geometria del riquadro

    [Fact]
    public void In_una_griglia_tre_per_tre_su_uno_schermo_pieno_il_video_è_un_terzo_della_larghezza()
    {
        // area 1920x1080 a scala 100%, riquadri 640x360: proprio 16:9, nessuna banda
        Assert.Equal(640, TileGeometry.EffectiveVideoWidthPx(1920, 1080, 1.0, 3, 3, 1, 1, 16.0 / 9));
    }

    [Fact]
    public void La_scala_dello_schermo_conta_perché_si_ragiona_in_pixel_veri()
    {
        // 4K al 150%: l'area misura 2560x1440 in unità, ma i pixel sono 3840x2160
        Assert.Equal(1280, TileGeometry.EffectiveVideoWidthPx(2560, 1440, 1.5, 3, 3, 1, 1, 16.0 / 9));
    }

    [Fact]
    public void Un_riquadro_più_largo_del_video_lascia_bande_nere_e_comanda_l_altezza()
    {
        // riquadro 1920x360: un video 16:9 alto 360 è largo 640, non 1920
        Assert.Equal(640, TileGeometry.EffectiveVideoWidthPx(1920, 1080, 1.0, 1, 3, 1, 1, 16.0 / 9));
    }

    [Fact]
    public void Il_riquadro_principale_occupa_più_celle()
    {
        // disposizione 3x3 con la principale su 2x2: due terzi dell'area
        Assert.Equal(1280, TileGeometry.EffectiveVideoWidthPx(1920, 1080, 1.0, 3, 3, 2, 2, 16.0 / 9));
    }

    [Fact]
    public void Senza_flussi_noti_si_assume_il_formato_16_9()
    {
        Assert.Equal(0, TileGeometry.VideoAspect(Camera()));
        Assert.Equal(640, TileGeometry.EffectiveVideoWidthPx(1920, 1080, 1.0, 3, 3, 1, 1, videoAspect: 0));
        Assert.Equal(4.0 / 3, TileGeometry.VideoAspect(Camera(("main", 1280, 960))), 3);
    }

    [Fact]
    public void Una_disposizione_senza_righe_o_colonne_non_divide_per_zero()
    {
        Assert.Equal(1920, TileGeometry.EffectiveVideoWidthPx(1920, 1080, 1.0, 0, 0, 1, 1, 16.0 / 9));
    }

    // ---------------------------------------------------------------- cambio di disposizione

    [Theory]
    [InlineData(StreamQuality.SubStream, StreamQuality.MainStream, true)]     // riquadro cresciuto: serve il principale
    [InlineData(StreamQuality.MainStream, StreamQuality.SubStream, false)]    // riquadro rimpicciolito: non si interrompe
    [InlineData(StreamQuality.MainStream, StreamQuality.MainStream, false)]
    [InlineData(StreamQuality.SubStream, StreamQuality.SubStream, false)]
    public void Un_flusso_aperto_si_riavvia_solo_per_salire_di_qualità(StreamQuality open, StreamQuality wanted, bool restart)
    {
        Assert.Equal(restart, TileGeometry.NeedsBetterStream(open, wanted));
    }

    // ---------------------------------------------------------------- scelta del flusso

    [Theory]
    [InlineData(300, 1.0, StreamQuality.SubStream)]      // il secondario basta e avanza
    [InlineData(640, 1.0, StreamQuality.SubStream)]      // giusto giusto
    [InlineData(641, 1.0, StreamQuality.MainStream)]     // un pixel in più: serve il principale
    [InlineData(800, 1.3, StreamQuality.SubStream)]      // ingrandito del 25%: entro la tolleranza del 30%
    [InlineData(900, 1.3, StreamQuality.MainStream)]     // ingrandito del 40%: troppo
    [InlineData(4000, 1.0, StreamQuality.MainStream)]    // più grande di tutto: il più grande che c'è
    public void Si_sceglie_il_flusso_più_piccolo_che_riempie_il_riquadro(int widthPx, double tolerance, StreamQuality expected)
    {
        Assert.Equal(expected, TwoStreams.ChooseQuality(widthPx, tolerance));
    }

    [Fact]
    public void Senza_flussi_rilevati_si_resta_sul_principale()
    {
        Assert.Equal(StreamQuality.MainStream, Camera().ChooseQuality(200));
        Assert.Equal(StreamQuality.MainStream, Camera(("sub", 0, 0)).ChooseQuality(200));
    }

    [Fact]
    public void Con_il_solo_secondario_rilevato_si_usa_quello_anche_se_è_piccolo()
    {
        Assert.Equal(StreamQuality.SubStream, Camera(("sub", 640, 360)).ChooseQuality(1920));
    }
}
