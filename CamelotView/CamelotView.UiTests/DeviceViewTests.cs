using System.Text.RegularExpressions;
using System.Windows.Automation;
using CamelotView.UiTests.Fakes;
using Xunit.Abstractions;

namespace CamelotView.UiTests;

/// <summary>La pagina Dispositivo contro la finta interfaccia web del registratore.</summary>
public sealed class DeviceViewTests(ITestOutputHelper output)
{
    private static FakeRecorder FiveChannelsThreeCameras() => new(new FakeRecorderModel(
    [
        new FakeChannel(1, "Ingresso", FakeRecorderModel.DocumentationAddress(11)),
        new FakeChannel(2, "Cortile", FakeRecorderModel.DocumentationAddress(12)),
        new FakeChannel(3, "", null),
        new FakeChannel(4, "Garage", FakeRecorderModel.DocumentationAddress(14)),
        new FakeChannel(5, "", null),
    ]));

    private static void OpenDevicePage(AppSession app)
    {
        app.Find("NavDevice").Select();
        Wait.For(() => app.IsShown("GlobalStatusText"), TimeSpan.FromSeconds(10), () => "la pagina Dispositivo non è comparsa");
    }

    private static string WaitForGlobalStatus(AppSession app, Func<string, bool> done)
    {
        Wait.For(() => done(app.Text("GlobalStatusText")), TimeSpan.FromSeconds(30), () => $"stato generale: «{app.Text("GlobalStatusText")}»");
        var status = app.Text("GlobalStatusText");
        app.Note($"stato generale: {status}");
        return status;
    }

    private static int Rows(AppSession app, string gridId) =>
        ((GridPattern)app.Find(gridId).GetCurrentPattern(GridPattern.Pattern)).Current.RowCount;

    [UiFact]
    public void La_pagina_legge_tutte_le_schede_con_un_solo_accesso_e_Aggiorna_lo_riusa()
    {
        using var recorder = FiveChannelsThreeCameras();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(3);
        OpenDevicePage(app);

        WaitForGlobalStatus(app, s => s.StartsWith("Aggiornato alle", StringComparison.Ordinal));
        Assert.Equal("3 telecamere su 5 canali", app.Text("ChannelsStatusText"));
        Assert.Equal("2 account", app.Text("UsersStatusText"));
        Assert.Equal("1 sessioni da 1 origini", app.Text("SessionsStatusText"));
        Assert.Equal("", app.Text("DeviceStatusText"));
        // Nella tabella dei canali solo quelli con una telecamera
        Assert.Equal(3, Rows(app, "ChannelsGrid"));
        Assert.Equal(3, Rows(app, "PlansGrid"));
        Assert.Equal(3, Rows(app, "MotionGrid"));
        Assert.Equal(2, Rows(app, "UsersGrid"));
        Assert.Equal(1, Rows(app, "SessionsGrid"));

        var page = app.MainWindow!;
        foreach (var label in new[] { "Versione firmware", "Compatibilità", "Canali", "Indirizzo IP", "DNS", "Ora del dispositivo", "NTP" })
            Assert.True(page.FindByName(label) != null, $"Voce «{label}» non trovata nella pagina");
        Assert.NotNull(page.FindByName("Ingresso"));
        Assert.Equal(1, recorder.Web.Logins);

        // «Aggiorna» rilegge tutto con la stessa sessione: nessun accesso in più sul registratore
        int reads = recorder.Web.Calls.Count(c => c == "GetFactoryInfo");
        int completed = app.Log.Matching(new Regex("Caricamento completato")).Count;
        app.Find("RefreshButton").Invoke();
        Wait.For(() => app.Log.Matching(new Regex("Caricamento completato")).Count > completed, TimeSpan.FromSeconds(30),
            () => $"«Aggiorna» non ha riletto la pagina; stato «{app.Text("GlobalStatusText")}»");
        WaitForGlobalStatus(app, s => s.StartsWith("Aggiornato alle", StringComparison.Ordinal));
        Assert.True(recorder.Web.Calls.Count(c => c == "GetFactoryInfo") > reads);
        Assert.Equal(1, recorder.Web.Logins);
        Assert.Equal(3, Rows(app, "ChannelsGrid"));

        app.Find("NavLive").Select();
        app.WaitForStreams(3);
        app.CloseAndVerify();
    }

    [UiFact]
    public void Un_registratore_senza_l_interfaccia_web_viene_riconosciuto_e_il_dal_vivo_funziona()
    {
        using var recorder = new FakeRecorder();
        recorder.Web.Mode = FakeWebMode.NotSupported;
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        OpenDevicePage(app);

        var status = WaitForGlobalStatus(app, s => s.Contains("interfaccia web", StringComparison.Ordinal));
        Assert.Contains("non ha l'interfaccia web che il programma conosce", status, StringComparison.Ordinal);
        Assert.Equal("Non disponibile", app.Text("ChannelsStatusText"));
        Assert.Equal(0, recorder.Web.Logins);

        app.Find("NavLive").Select();
        app.WaitForStreams(4);
        app.CloseAndVerify();
    }

    [UiFact]
    public void Credenziali_rifiutate_dall_interfaccia_web_vengono_dette_all_utente()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        // Sul registratore la password è cambiata (il video resta collegato con quella di prima)
        recorder.Model.Password = "cambiata";
        OpenDevicePage(app);

        var status = WaitForGlobalStatus(app, s => s.Contains("nome utente o password", StringComparison.Ordinal));
        Assert.Contains("non accetta nome utente o password", status, StringComparison.Ordinal);
        Assert.Equal("Non disponibile", app.Text("DeviceStatusText"));
        Assert.Equal(0, recorder.Web.Logins);

        app.CloseAndVerify();
    }
}
