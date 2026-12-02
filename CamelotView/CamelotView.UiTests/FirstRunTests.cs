using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using CamelotView.UiTests.Fakes;
using Xunit.Abstractions;

namespace CamelotView.UiTests;

/// <summary>La configurazione iniziale: il file di configurazione non esiste ancora.</summary>
public sealed class FirstRunTests(ITestOutputHelper output)
{
    private const string WizardTitle = "Benvenuto in Camelot View 101";

    private static void WaitForWizard(AppSession app)
    {
        Wait.For(() => app.TopWindows().Any(w => w.Current.Name == WizardTitle), TimeSpan.FromSeconds(20), () => "la configurazione iniziale non è comparsa");
        app.Find("IpBox");
    }

    [UiFact]
    public void Configura_piu_tardi_porta_all_invito_senza_aprire_connessioni()
    {
        using var app = AppSession.Start(output, recorder: null, config: null);
        WaitForWizard(app);
        Assert.Equal("", app.Text("IpBox"));
        Assert.Equal("admin", app.Text("UserBox"));
        Assert.Equal("4", app.Text("CameraCountBox"));

        app.Find("SkipButton").Invoke();
        app.WaitForMainWindow();
        Wait.For(() => app.IsShown("OpenSettingsButton"), TimeSpan.FromSeconds(10), () => "l'invito «Nessun registratore configurato» non è comparso");
        Assert.Equal("Nessun dispositivo configurato", app.Text("ConnectionInfo"));
        Assert.Empty(app.TileNames());

        // Qualche secondo dopo: ancora nessun flusso aperto
        Thread.Sleep(3000);
        Assert.Empty(app.Log.Matching(new Regex(@"StartStream CH\d+ \(")));
        Assert.Empty(app.Log.Matching(new Regex("sessione metadata attiva")));

        // «Apri Impostazioni» porta alle impostazioni, con l'indirizzo vuoto
        app.Find("OpenSettingsButton").Invoke();
        Wait.For(() => app.IsShown("NvrIpBox"), TimeSpan.FromSeconds(10), () => "«Apri Impostazioni» non ha aperto le impostazioni");
        Assert.Equal("", app.Text("NvrIpBox"));

        app.CloseAndVerify();
        Assert.True(File.Exists(app.ConfigPath));
        Assert.Equal("", TestConfig.Read(app.ConfigPath)["nvr"]?["ip"]?.GetValue<string>());
    }

    [UiFact]
    public void Indirizzo_vuoto_rifiutato_poi_prova_di_connessione_e_salvataggio()
    {
        using var recorder = new FakeRecorder(new FakeRecorderModel(
        [
            new FakeChannel(1, "Ingresso", FakeRecorderModel.DocumentationAddress(11)),
            new FakeChannel(2, "Cortile", FakeRecorderModel.DocumentationAddress(12)),
            new FakeChannel(3, "", null),
            new FakeChannel(4, "Garage", FakeRecorderModel.DocumentationAddress(14)),
            new FakeChannel(5, "", null),
        ]));
        using var app = AppSession.Start(output, recorder, config: null);
        WaitForWizard(app);

        // Senza indirizzo non si salva
        app.Find("StartButton").Invoke();
        var message = app.AnswerMessageBox("2", "1");
        app.Note($"messaggio: {message}");
        Assert.Contains("Inserire l'indirizzo IP", message, StringComparison.Ordinal);
        Assert.NotNull(app.TryFind("IpBox"));

        // Prova senza indirizzo: lo dice e non si collega a nessuno
        app.Find("TestButton").Invoke();
        Wait.For(() => app.Text("TestResultText") == "Inserire un indirizzo IP", TimeSpan.FromSeconds(5), () => $"esito: «{app.Text("TestResultText")}»");

        app.Note("prova senza indirizzo rifiutata");
        app.Find("IpBox").SetValue("127.0.0.1");
        app.Find("RtspPortBox").SetValue(recorder.Rtsp.Port.ToString(CultureInfo.InvariantCulture));
        app.Find("HttpPortBox").SetValue(recorder.Web.Port.ToString(CultureInfo.InvariantCulture));
        app.Find("UserBox").SetValue(recorder.UserName);
        app.Note("campi scritti");
        app.Find("PasswordBox").SetValue(recorder.Password);
        app.Note("password scritta");

        app.Find("TestButton").Invoke();
        Wait.For(() => app.Text("TestResultText").Contains("Video del canale", StringComparison.Ordinal), TimeSpan.FromSeconds(30),
            () => $"esito: «{app.Text("TestResultText")}»");
        var result = app.Text("TestResultText");
        app.Note($"prova di connessione: {result}");
        Assert.StartsWith("Connesso", result, StringComparison.Ordinal);
        Assert.Contains("verranno configurati 3 canali (su 5)", result, StringComparison.Ordinal);
        Assert.Contains("il flusso principale risponde (H264) e anche il secondario", result, StringComparison.Ordinal);
        Assert.Equal("3", app.Text("CameraCountBox"));

        app.Find("StartButton").Invoke();
        app.WaitForMainWindow();
        app.WaitForStreams(3);
        Assert.Equal(["Cortile", "Garage", "Ingresso"], app.TileNames());

        var saved = TestConfig.Read(app.ConfigPath);
        Assert.Equal("127.0.0.1", saved["nvr"]?["ip"]?.GetValue<string>());
        Assert.Equal(recorder.Rtsp.Port, saved["nvr"]?["port"]?.GetValue<int>());
        Assert.Equal(recorder.Web.Port, saved["nvr"]?["httpPort"]?.GetValue<int>());
        Assert.Equal("", saved["nvr"]?["password"]?.GetValue<string>());
        Assert.False(string.IsNullOrEmpty(saved["nvr"]?["passwordProtected"]?.GetValue<string>()));
        Assert.Equal([1, 2, 4], saved["cameras"]!.AsArray().Select(c => c!["channel"]!.GetValue<int>()));
        Assert.Equal(1, recorder.Web.Logins);

        app.CloseAndVerify();
    }
}
