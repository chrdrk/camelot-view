using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// Le disposizioni sotto un solo nome: chiavi, elenco, barra del dal vivo, eliminazione, la
/// geometria delle personalizzate e la forma più vicina a una disposizione calcolata.
/// </summary>
public class LayoutCatalogTests
{
    internal static AppConfig Config()
    {
        var config = LiveLayoutViewModelTests.Config();
        config.CustomLayouts.Add(new CustomLayout { Id = "a1", Name = "Cancello", Shape = "2x2", Channels = [4, 3, null, 1] });
        config.CustomLayouts.Add(new CustomLayout { Id = "b2", Name = "Grande", Shape = "1+5", Channels = [2] });
        config.LayoutPresets.Add(new LayoutPreset { Name = "Notte", LayoutType = "focus", FocusCamera = 2, Positions = { [1] = 0, [2] = 1 } });
        return config;
    }

    [Fact]
    public void Le_chiavi_distinguono_le_tre_specie()
    {
        var config = Config();

        Assert.Equal(LayoutType.Wide, LayoutCatalog.AutomaticOf("wide"));
        Assert.Null(LayoutCatalog.AutomaticOf("5x2"));
        Assert.Null(LayoutCatalog.AutomaticOf("custom:a1"));
        Assert.Equal("Cancello", LayoutCatalog.FindCustom(config, "custom:a1")?.Name);
        Assert.Null(LayoutCatalog.FindCustom(config, "a1"));
        Assert.Null(LayoutCatalog.FindCustom(config, null));
        Assert.Equal("Notte", LayoutCatalog.FindPhoto(config, "preset:NOTTE")?.Name);
        Assert.Null(LayoutCatalog.FindPhoto(config, "Notte"));
        Assert.True(LayoutCatalog.SameKey("preset:notte", "preset:Notte"));
        Assert.False(LayoutCatalog.SameKey("custom:A1", "custom:a1"));
        Assert.False(LayoutCatalog.SameKey(null, null));
    }

    [Fact]
    public void Le_automatiche_tengono_i_pulsanti_di_sempre_le_altre_un_identificativo_dalla_chiave()
    {
        Assert.Equal(["LayoutGridButton", "LayoutWideButton", "LayoutFocusButton", "LayoutFullscreenButton", "LayoutButton:custom:a1", "LayoutButton:custom:b2", "LayoutButton:preset:Notte"],
            LayoutCatalog.All(Config()).Select(e => e.ButtonId));
    }

    [Fact]
    public void L_elenco_ha_le_automatiche_poi_le_personalizzate_poi_le_fotografie_per_nome()
    {
        var config = Config();
        config.LayoutPresets.Add(new LayoutPreset { Name = "alba" });

        var all = LayoutCatalog.All(config);

        Assert.Equal(["Griglia", "Due file", "Principale + altre", "Singola", "Cancello", "Grande", "alba", "Notte"], all.Select(e => e.Name));
        Assert.Equal(["Automatica", "Personalizzata", "Fotografia"], all.Select(e => e.KindText).Distinct());
    }

    [Fact]
    public void Senza_una_scelta_la_barra_ha_le_quattro_automatiche()
    {
        var config = Config();

        Assert.Null(config.LayoutBar);
        Assert.Equal(["grid", "wide", "focus", "fullscreen"], LayoutCatalog.BarKeys(config));
        Assert.Equal(["custom:a1", "custom:b2", "preset:Notte"], LayoutCatalog.OtherEntries(config).Select(e => e.Key));
    }

    [Fact]
    public void La_barra_salta_le_chiavi_che_non_ci_sono_più_e_i_doppioni_e_ne_tiene_sei()
    {
        var config = Config();
        config.LayoutPresets.Add(new LayoutPreset { Name = "Giorno" });
        config.LayoutBar = ["custom:sparita", "preset:notte", "custom:a1", "grid", "grid", null!, "wide", "focus", "fullscreen", "custom:b2"];

        Assert.Equal(["preset:Notte", "custom:a1", "grid", "wide", "focus", "fullscreen"], LayoutCatalog.BarKeys(config));
        Assert.Equal(["custom:b2", "preset:Giorno"], LayoutCatalog.OtherEntries(config).Select(e => e.Key));
    }

    [Fact]
    public void Nella_barra_si_aggiunge_in_fondo_fino_a_sei_e_si_toglie()
    {
        var config = Config();
        config.LayoutPresets.Add(new LayoutPreset { Name = "Giorno" });

        Assert.True(LayoutCatalog.SetInBar(config, "custom:a1", true));
        Assert.False(LayoutCatalog.SetInBar(config, "custom:a1", true));
        Assert.True(LayoutCatalog.SetInBar(config, "preset:notte", true));
        Assert.False(LayoutCatalog.SetInBar(config, "custom:b2", true));        // piena
        Assert.False(LayoutCatalog.SetInBar(config, "custom:sparita", true));
        Assert.Equal(["grid", "wide", "focus", "fullscreen", "custom:a1", "preset:Notte"], config.LayoutBar);

        Assert.True(LayoutCatalog.SetInBar(config, "grid", false));
        Assert.False(LayoutCatalog.SetInBar(config, "grid", false));
        Assert.True(LayoutCatalog.SetInBar(config, "custom:b2", true));
        Assert.Equal(["wide", "focus", "fullscreen", "custom:a1", "preset:Notte", "custom:b2"], LayoutCatalog.BarKeys(config));
    }

    [Fact]
    public void Nella_barra_si_sposta_avanti_e_indietro_entro_i_bordi()
    {
        var config = Config();

        Assert.True(LayoutCatalog.Move(config, "focus", -1));
        Assert.Equal(["grid", "focus", "wide", "fullscreen"], config.LayoutBar);
        Assert.True(LayoutCatalog.Move(config, "grid", +1));
        Assert.Equal(["focus", "grid", "wide", "fullscreen"], config.LayoutBar);
        Assert.False(LayoutCatalog.Move(config, "focus", -1));
        Assert.False(LayoutCatalog.Move(config, "fullscreen", +1));
        Assert.False(LayoutCatalog.Move(config, "custom:a1", -1));          // non sta nella barra
    }

    [Fact]
    public void Si_eliminano_personalizzate_e_fotografie_anche_dalla_barra_le_automatiche_no()
    {
        var config = Config();
        config.LayoutBar = ["grid", "custom:a1", "preset:Notte"];

        Assert.True(LayoutCatalog.Remove(config, "custom:a1"));
        Assert.True(LayoutCatalog.Remove(config, "preset:NOTTE"));
        Assert.False(LayoutCatalog.Remove(config, "grid"));
        Assert.False(LayoutCatalog.Remove(config, "custom:a1"));

        Assert.Equal(["Grande"], config.CustomLayouts.Select(l => l.Name));
        Assert.Empty(config.LayoutPresets);
        Assert.Equal(["grid"], config.LayoutBar);
    }

    [Fact]
    public void Una_personalizzata_mette_le_telecamere_nei_posti_e_una_ripetuta_solo_nel_primo()
    {
        var layout = new CustomLayout { Name = "Doppia", Shape = "2x2", Channels = [3, 3, null, 1, 2] };

        var definition = LayoutCatalog.CustomDefinition(layout);

        Assert.Equal("Doppia", definition.Name);
        Assert.Equal((2, 2), (definition.Rows, definition.Columns));
        Assert.Equal([3, null, null, 1], definition.Cells.Select(c => c.CameraChannel));
    }

    [Fact]
    public void Una_forma_sconosciuta_vale_due_per_due()
    {
        var layout = new CustomLayout { Shape = "ritoccata", Channels = [1] };

        Assert.Equal("2x2", LayoutCatalog.ShapeOf(layout).Id);
        Assert.Equal(4, LayoutCatalog.CustomDefinition(layout).Cells.Count);
    }

    [Fact]
    public void Le_miniature_mostrano_posti_grandi_e_posti_vuoti()
    {
        var entry = LayoutCatalog.Find(Config(), "custom:b2")!;

        Assert.Equal((3, 3), (entry.Preview.Rows, entry.Preview.Columns));
        Assert.Equal([true, false, false, false, false, false], entry.Preview.Cells.Select(c => c.IsLarge));
        Assert.Equal([false, true, true, true, true, true], entry.Preview.Cells.Select(c => c.IsEmpty));
        Assert.Equal(entry.Preview, LayoutCatalog.Find(Config(), "custom:b2")!.Preview);
        Assert.NotEqual(entry.Preview, LayoutCatalog.Find(Config(), "custom:a1")!.Preview);
    }

    [Fact]
    public void La_miniatura_di_una_fotografia_usa_le_posizioni_e_la_visibilità_fotografate()
    {
        var config = Config();
        config.LayoutPresets[0] = new LayoutPreset { Name = "Due", LayoutType = "grid", Positions = { [1] = 0, [2] = 1, [3] = 2, [4] = 3 }, HiddenChannels = [3, 4] };

        var photo = LayoutCatalog.DefinitionOf(config, "preset:Due")!;

        Assert.Equal([1, 2], photo.Cells.Select(c => c.CameraChannel));
        Assert.Equal(4, LayoutCatalog.DefinitionOf(config, "grid")!.Cells.Count);
        Assert.Null(LayoutCatalog.DefinitionOf(config, "custom:sparita"));
    }

    [Fact]
    public void La_fotografia_di_una_personalizzata_ha_la_sua_miniatura()
    {
        var config = Config();
        config.LayoutPresets[0].LayoutType = "custom:a1";

        Assert.Equal(LayoutCatalog.Find(config, "custom:a1")!.Preview, LayoutCatalog.Find(config, "preset:Notte")!.Preview);
    }

    [Fact]
    public void I_nomi_si_confrontano_senza_maiuscole_e_un_nome_preso_riceve_un_numero()
    {
        var config = Config();

        Assert.True(LayoutCatalog.IsNameTaken(config, " griglia ", null));
        Assert.False(LayoutCatalog.IsNameTaken(config, "Cancello", "custom:a1"));
        Assert.True(LayoutCatalog.IsNameTaken(config, "Cancello", "custom:b2"));
        Assert.Equal("Ingresso", LayoutCatalog.UniqueName(config, "Ingresso"));
        Assert.Equal("Cancello 2", LayoutCatalog.UniqueName(config, "Cancello"));
        config.CustomLayouts.Add(new CustomLayout { Id = "c3", Name = "Cancello 2" });
        Assert.Equal("Cancello 3", LayoutCatalog.UniqueName(config, "Cancello"));
    }

    [Fact]
    public void Un_identificativo_nuovo_non_è_mai_già_usato()
    {
        var config = Config();
        var id = LayoutCatalog.NewCustomId(config);

        Assert.Equal(8, id.Length);
        Assert.DoesNotContain(id, config.CustomLayouts.Select(l => l.Id));
    }

    [Theory]
    [InlineData("fullscreen", "1x1")]
    [InlineData("focus", "1+5")]
    [InlineData("grid", "2x2")]
    [InlineData("wide", "3x4")]
    public void La_forma_più_vicina_a_un_automatica(string key, string shape)
    {
        var config = Config();
        Assert.Equal(shape, LayoutCatalog.ShapeLike(LayoutCatalog.DefinitionOf(config, key)!).Id);
    }

    [Fact]
    public void Con_tante_telecamere_la_forma_più_vicina_è_la_griglia_che_le_contiene()
    {
        var nine = Enumerable.Range(1, 9).Select(i => new CameraConfig { Channel = i, Position = i }).ToList();
        Assert.Equal("3x3", LayoutCatalog.ShapeLike(LayoutDefinition.CreateGrid(nine)).Id);

        // Dieci telecamere in griglia sono 3 righe per 4 colonne: la forma larga
        var ten = Enumerable.Range(1, 10).Select(i => new CameraConfig { Channel = i, Position = i }).ToList();
        Assert.Equal("3x4", LayoutCatalog.ShapeLike(LayoutDefinition.CreateGrid(ten)).Id);
        Assert.Equal("3x4", LayoutCatalog.ShapeLike(LayoutDefinition.CreateWide(ten)).Id);

        var many = Enumerable.Range(1, 20).Select(i => new CameraConfig { Channel = i, Position = i }).ToList();
        Assert.Equal("4x4", LayoutCatalog.ShapeLike(LayoutDefinition.CreateGrid(many)).Id);
    }
}
