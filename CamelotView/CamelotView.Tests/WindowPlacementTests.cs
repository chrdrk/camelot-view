using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>Il calcolo che riporta la finestra dentro uno schermo (la parte senza Windows).</summary>
public class WindowPlacementTests
{
    [Fact]
    public void Un_rettangolo_gia_dentro_l_area_resta_dov_e()
    {
        Assert.Equal((100, 50, 800, 600), WindowPlacement.FitInto(100, 50, 800, 600, 0, 0, 1920, 1040));
    }

    [Fact]
    public void Un_rettangolo_fuori_viene_centrato_nell_area_senza_cambiare_dimensioni()
    {
        // Schermo a sinistra del principale: coordinate negative
        Assert.Equal((-1360, 220, 800, 600), WindowPlacement.FitInto(100, 50, 800, 600, -1920, 0, 0, 1040));
    }

    [Fact]
    public void Un_rettangolo_piu_grande_dell_area_viene_ridotto()
    {
        Assert.Equal((0, 0, 1280, 720), WindowPlacement.FitInto(-50, -50, 3000, 2000, 0, 0, 1280, 720));
    }
}
