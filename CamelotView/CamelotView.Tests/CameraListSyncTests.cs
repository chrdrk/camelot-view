using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// Riallineamento dell'elenco delle telecamere a quello del registratore. Elenchi scritti a
/// mano, nessuna rete.
/// </summary>
public class CameraListSyncTests
{
    private static ChannelInfo Bound(int channel, string name, string ip = "192.0.2.10") =>
        new() { Channel = channel, Name = name, HasIpc = true, IpcIp = ip };

    private static ChannelInfo Free(int channel) =>
        new() { Channel = channel, Name = $"Camera {channel}", HasIpc = false, IpcIp = null };

    private static LocalCamera Local(int channel, string name, string recorderName = "", string directIp = "") =>
        new(channel, name, recorderName, directIp);

    [Fact]
    public void Elenco_uguale_non_cambia_niente()
    {
        var plan = CameraListSync.Plan(
            [Local(1, "Ingresso", "Ingresso"), Local(2, "Cortile", "Cortile")],
            [Bound(1, "Ingresso"), Bound(2, "Cortile"), Free(3)],
            bindingsKnown: true);

        Assert.False(plan.HasChanges);
        Assert.Contains("corrisponde", plan.Describe(), StringComparison.Ordinal);
    }

    [Fact]
    public void Una_telecamera_nuova_sul_registratore_viene_aggiunta_con_il_suo_nome()
    {
        var plan = CameraListSync.Plan(
            [Local(1, "Ingresso", "Ingresso")],
            [Bound(1, "Ingresso"), Bound(2, "Cortile", "192.0.2.12")],
            bindingsKnown: true);

        var added = Assert.Single(plan.ToAdd);
        Assert.Equal(2, added.Channel);
        Assert.Equal("Cortile", added.Name);
        Assert.Equal("192.0.2.12", added.IpcIp);
        Assert.Equal("Cortile", plan.RecorderNames[2]);   // ricordato: seguirà i cambi di nome fatti sul registratore
        Assert.Contains("CH2 «Cortile»", plan.Describe(), StringComparison.Ordinal);
    }

    [Fact]
    public void I_canali_non_consecutivi_restano_quelli_del_registratore()
    {
        // Registratore con telecamere su 1, 2 e 5: il programma non deve inventare 3 e 4
        var plan = CameraListSync.Plan(
            [],
            [Bound(1, "A"), Bound(2, "B"), Free(3), Free(4), Bound(5, "C")],
            bindingsKnown: true);

        Assert.Equal([1, 2, 5], plan.ToAdd.Select(c => c.Channel));
    }

    [Fact]
    public void Un_canale_rimasto_senza_telecamera_viene_tolto_anche_se_sta_in_mezzo()
    {
        var plan = CameraListSync.Plan(
            [Local(1, "A", "A"), Local(2, "B", "B"), Local(3, "C", "C")],
            [Bound(1, "A"), Free(2), Bound(3, "C")],
            bindingsKnown: true);

        Assert.Equal([2], plan.ToRemove);
        Assert.Empty(plan.ToAdd);
        Assert.Contains("CH2", plan.Describe(), StringComparison.Ordinal);
    }

    [Fact]
    public void Una_telecamera_con_IP_diretto_resta_anche_se_il_canale_è_libero()
    {
        var plan = CameraListSync.Plan(
            [Local(1, "A", "A"), Local(2, "Garage", directIp: "192.0.2.50")],
            [Bound(1, "A"), Free(2)],
            bindingsKnown: true);

        Assert.Empty(plan.ToRemove);
    }

    [Fact]
    public void Un_nome_mai_cambiato_segue_quello_del_registratore()
    {
        var plan = CameraListSync.Plan(
            [Local(1, "Camera 1"), Local(2, "Magazzino", recorderName: "Magazzino")],
            [Bound(1, "Ingresso"), Bound(2, "Bar")],
            bindingsKnown: true);

        Assert.Equal("Ingresso", plan.NewNames[1]);   // nome generato dal programma
        Assert.Equal("Bar", plan.NewNames[2]);        // uguale all'ultimo letto dal registratore
        Assert.Empty(plan.KeptNames);
        Assert.Equal("Bar", plan.RecorderNames[2]);
    }

    [Fact]
    public void Un_nome_scelto_dall_utente_resta_e_viene_segnalato()
    {
        var plan = CameraListSync.Plan(
            [Local(1, "Porta sul retro", recorderName: "Retro")],
            [Bound(1, "Retro nuovo")],
            bindingsKnown: true);

        Assert.Empty(plan.NewNames);
        Assert.False(plan.HasChanges);
        Assert.Equal(("Porta sul retro", "Retro nuovo"), plan.KeptNames[1]);
        Assert.Equal("Retro nuovo", plan.RecorderNames[1]);
        Assert.Contains("Nomi tuoi", plan.Describe(), StringComparison.Ordinal);
    }

    [Fact]
    public void Senza_storia_un_nome_diverso_non_viene_sovrascritto()
    {
        // Configurazioni salvate prima che il programma ricordasse il nome del registratore
        var plan = CameraListSync.Plan([Local(1, "Magazzino")], [Bound(1, "Bar")], bindingsKnown: true);

        Assert.Empty(plan.NewNames);
        Assert.True(plan.KeptNames.ContainsKey(1));
    }

    [Fact]
    public void Il_nome_generico_del_registratore_non_sostituisce_un_nome_vero()
    {
        var plan = CameraListSync.Plan([Local(1, "Ingresso")], [Bound(1, "Camera 1")], bindingsKnown: true);

        Assert.Empty(plan.NewNames);
        Assert.Empty(plan.KeptNames);
        Assert.Empty(plan.RecorderNames);
    }

    [Fact]
    public void Se_il_registratore_non_dice_quali_canali_sono_usati_l_elenco_non_si_tocca()
    {
        var plan = CameraListSync.Plan(
            [Local(1, "Camera 1")],
            [Bound(1, "Ingresso"), Bound(2, "Camera 2"), Bound(3, "Camera 3")],
            bindingsKnown: false);

        Assert.Empty(plan.ToAdd);
        Assert.Empty(plan.ToRemove);
        Assert.Equal("Ingresso", plan.NewNames[1]);   // i nomi sì
        Assert.Contains("non dice quali canali", plan.Describe(), StringComparison.Ordinal);
    }

    [Fact]
    public void Un_registratore_che_non_dichiara_nessuna_telecamera_non_svuota_l_elenco()
    {
        // Registratori con ingressi analogici: nessun canale ha una telecamera di rete
        var plan = CameraListSync.Plan(
            [Local(1, "A"), Local(2, "B")],
            [Free(1), Free(2), Free(3), Free(4)],
            bindingsKnown: true);

        Assert.False(plan.BindingsKnown);
        Assert.Empty(plan.ToRemove);
        Assert.Empty(plan.ToAdd);
    }

    [Fact]
    public void Un_IP_diretto_diverso_da_quello_del_registratore_viene_segnalato_e_non_cambiato()
    {
        var plan = CameraListSync.Plan(
            [Local(1, "A", "A", directIp: "192.0.2.50"), Local(2, "B", "B", directIp: "192.0.2.11")],
            [Bound(1, "A", "192.0.2.10"), Bound(2, "B", "192.0.2.11")],
            bindingsKnown: true);

        Assert.False(plan.HasChanges);
        Assert.Equal(("192.0.2.50", "192.0.2.10"), Assert.Single(plan.DirectIpMismatch).Value);
        Assert.Contains("CH1 192.0.2.50", plan.Describe(), StringComparison.Ordinal);
    }
}
