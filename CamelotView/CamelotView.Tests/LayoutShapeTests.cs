using CamelotView.Models;

namespace CamelotView.Tests;

/// <summary>
/// Il catalogo delle forme di disposizione: ogni forma deve riempire la sua griglia senza buchi
/// né sovrapposizioni, e la disposizione che ne nasce deve mettere le telecamere al posto giusto.
/// </summary>
public class LayoutShapeTests
{
    public static TheoryData<string> ShapeIds => new(LayoutShapes.All.Select(s => s.Id));

    [Theory]
    [MemberData(nameof(ShapeIds))]
    public void Ogni_forma_copre_la_griglia_una_volta_sola(string id)
    {
        var shape = LayoutShapes.Find(id)!;

        for (int r = 0; r < shape.Rows; r++)
        {
            for (int c = 0; c < shape.Columns; c++)
                Assert.Single(shape.Slots, s => LayoutShapes.Covers(s, r, c));
        }

        Assert.All(shape.Slots, s =>
        {
            Assert.True(s.Row >= 0 && s.Column >= 0 && s.RowSpan >= 1 && s.ColumnSpan >= 1);
            Assert.True(s.Row + s.RowSpan <= shape.Rows && s.Column + s.ColumnSpan <= shape.Columns);
        });
    }

    [Theory]
    [MemberData(nameof(ShapeIds))]
    public void I_posti_grandi_vengono_prima_dei_piccoli(string id)
    {
        var shape = LayoutShapes.Find(id)!;

        Assert.All(shape.Slots.Take(shape.LargeSlots), s => Assert.True(shape.IsLarge(s)));
        Assert.All(shape.Slots.Skip(shape.LargeSlots), s => Assert.False(shape.IsLarge(s)));
    }

    [Theory]
    [MemberData(nameof(ShapeIds))]
    public void I_riquadri_di_una_forma_hanno_tutti_le_stesse_proporzioni(string id)
    {
        // Così nessun video viene schiacciato: ogni posto occupa tante righe quante colonne, in
        // proporzione alla griglia
        var shape = LayoutShapes.Find(id)!;

        Assert.All(shape.Slots, s => Assert.Equal(s.RowSpan * shape.Slots[^1].ColumnSpan, s.ColumnSpan * shape.Slots[^1].RowSpan));
    }

    [Theory]
    [InlineData("1x1", 1, 0, false)]
    [InlineData("2x2", 4, 0, false)]
    [InlineData("1+5", 6, 1, false)]
    [InlineData("1+7", 8, 1, false)]
    [InlineData("3x3", 9, 0, false)]
    [InlineData("2+8", 10, 2, false)]
    [InlineData("1+12", 13, 1, false)]
    [InlineData("4x4", 16, 0, false)]
    [InlineData("w1+3", 4, 1, true)]
    [InlineData("w2+4", 6, 2, true)]
    [InlineData("w4+3", 7, 4, true)]
    [InlineData("w1+8", 9, 1, true)]
    [InlineData("3x4", 12, 0, true)]
    public void Le_forme_hanno_i_posti_che_il_nome_promette(string id, int slots, int large, bool wide)
    {
        var shape = LayoutShapes.Find(id);

        Assert.NotNull(shape);
        Assert.Equal((slots, large, wide), (shape.Slots.Count, shape.LargeSlots, shape.Wide));
    }

    [Fact]
    public void Il_catalogo_non_ha_forme_oltre_a_quelle_elencate_nei_test()
    {
        Assert.Equal(13, LayoutShapes.All.Count);
    }

    [Fact]
    public void Gli_identificativi_sono_unici_e_uno_sconosciuto_non_si_trova()
    {
        Assert.Equal(LayoutShapes.All.Count, LayoutShapes.All.Select(s => s.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(LayoutShapes.All.Count, LayoutShapes.All.Select(s => s.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.Null(LayoutShapes.Find("7x7"));
        Assert.Null(LayoutShapes.Find(null));
    }

    [Fact]
    public void Nella_forma_da_tredici_il_riquadro_grande_sta_al_centro()
    {
        var shape = LayoutShapes.Find("1+12")!;

        Assert.Equal(new LayoutSlot(1, 1, 2, 2), shape.Slots[0]);
        // Attorno, in ordine di lettura: la riga in alto, i due lati, la riga in basso
        Assert.Equal(
            [(0, 0), (0, 1), (0, 2), (0, 3), (1, 0), (1, 3), (2, 0), (2, 3), (3, 0), (3, 1), (3, 2), (3, 3)],
            shape.Slots.Skip(1).Select(s => (s.Row, s.Column)));
    }

    [Fact]
    public void Nella_forma_larga_da_sette_i_quattro_medi_stanno_a_sinistra_e_i_tre_piccoli_in_colonna()
    {
        var shape = LayoutShapes.Find("w4+3")!;

        Assert.All(shape.Slots.Take(4), s => Assert.Equal((3, 3), (s.RowSpan, s.ColumnSpan)));
        Assert.All(shape.Slots.Skip(4), s => Assert.Equal((2, 2, 6), (s.RowSpan, s.ColumnSpan, s.Column)));
    }

    [Fact]
    public void La_disposizione_di_una_forma_mette_i_canali_nei_posti_e_lascia_vuoti_gli_altri()
    {
        var shape = LayoutShapes.Find("1+5")!;

        var layout = LayoutDefinition.FromShape(shape, [7, 2, null, 9]);

        Assert.Equal((3, 3, LayoutType.Focus), (layout.Rows, layout.Columns, layout.Type));
        Assert.Equal([7, 2, null, 9, null, null], layout.Cells.Select(c => c.CameraChannel));
        // Il primo posto è quello grande, in alto a sinistra
        Assert.Equal((0, 0, 2, 2), (layout.Cells[0].Row, layout.Cells[0].Column, layout.Cells[0].RowSpan, layout.Cells[0].ColumnSpan));
        Assert.Equal([0, 1, 2, 3, 4, 5], layout.Cells.Select(c => c.Position));
    }

    [Fact]
    public void La_forma_1_piu_5_coincide_con_la_disposizione_Principale_piu_altre_di_oggi()
    {
        var cameras = Enumerable.Range(1, 6).Select(i => new CameraConfig { Channel = i, Enabled = true, Position = i - 1 }).ToList();
        var today = LayoutDefinition.CreateFocus(1, cameras);

        var fromShape = LayoutDefinition.FromShape(LayoutShapes.Find("1+5")!, [1, 2, 3, 4, 5, 6]);

        Assert.Equal(
            today.Cells.Select(c => (c.Row, c.Column, c.RowSpan, c.ColumnSpan, c.CameraChannel)),
            fromShape.Cells.Select(c => (c.Row, c.Column, c.RowSpan, c.ColumnSpan, c.CameraChannel)));
    }

    [Fact]
    public void Una_griglia_uniforme_e_una_forma_singola_hanno_il_loro_tipo()
    {
        Assert.Equal(LayoutType.Grid, LayoutDefinition.FromShape(LayoutShapes.Find("3x3")!, []).Type);
        Assert.Equal(LayoutType.Fullscreen, LayoutDefinition.FromShape(LayoutShapes.Find("1x1")!, [4]).Type);
    }
}
