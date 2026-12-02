using System.Net;
using System.Net.Http;
using System.Text;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// Perché l'accesso all'interfaccia web del registratore fallisce, e cosa ne viene detto
/// all'utente. Al posto del registratore risponde un finto gestore HTTP: nessuna rete.
/// </summary>
public sealed class NvrApiLoginFailureTests
{
    /// <summary>Risponde alle richieste con una funzione e ricorda gli indirizzi chiesti.</summary>
    private sealed class FakeRecorder(Func<HttpRequestMessage, int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Paths.Add(request.RequestUri!.AbsolutePath);
            return Task.FromResult(respond(request, Paths.Count));
        }
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Challenge()
    {
        var response = new HttpResponseMessage(HttpStatusCode.Unauthorized);
        response.Headers.TryAddWithoutValidation("WWW-Authenticate", "Digest realm=\"prova\", nonce=\"abc123\", qop=\"auth\"");
        return response;
    }

    private static NvrApiService NewApi(FakeRecorder recorder)
    {
        var api = new NvrApiService();
        api.Initialize("192.0.2.10", 80, "admin", "prova", recorder);
        return api;
    }

    [Fact]
    public async Task Un_registratore_senza_questa_interfaccia_viene_riconosciuto()
    {
        // Come i registratori della linea 2015-2016: l'indirizzo /digest/... non esiste
        var recorder = new FakeRecorder((_, _) => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var api = NewApi(recorder);

        var (success, message) = await api.TestConnectionAsync();

        Assert.False(success);
        Assert.Equal(NvrLoginFailure.NotSupported, api.LastLoginFailure);
        Assert.Contains("non ha l'interfaccia web", message, StringComparison.Ordinal);
        Assert.Contains("dal vivo funziona", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Una_pagina_al_posto_dei_dati_non_e_la_nostra_interfaccia()
    {
        var recorder = new FakeRecorder((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html><body>Benvenuto</body></html>", Encoding.UTF8, "text/html")
        });
        using var api = NewApi(recorder);

        Assert.False((await api.TestConnectionAsync()).Success);
        Assert.Equal(NvrLoginFailure.NotSupported, api.LastLoginFailure);
    }

    [Theory]
    [InlineData("{\"Result\":\"0\"}")]
    [InlineData("{\"Result\":0.5}")]
    [InlineData("{\"Result\":99999999999}")]
    [InlineData("{\"Result\":null}")]
    [InlineData("[0]")]
    [InlineData("0")]
    public async Task Una_risposta_di_accesso_di_forma_inattesa_e_un_accesso_fallito_non_un_errore(string body)
    {
        var recorder = new FakeRecorder((_, _) => Json(body));
        using var api = NewApi(recorder);

        Assert.False(await api.LoginAsync());
        Assert.False(api.IsLoggedIn);
    }

    [Fact]
    public async Task Un_registratore_che_non_risponde_viene_distinto()
    {
        var recorder = new FakeRecorder((_, _) => throw new HttpRequestException("connessione rifiutata"));
        using var api = NewApi(recorder);

        var (success, message) = await api.TestConnectionAsync();

        Assert.False(success);
        Assert.Equal(NvrLoginFailure.Unreachable, api.LastLoginFailure);
        Assert.Contains("192.0.2.10", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Le_credenziali_rifiutate_vengono_distinte()
    {
        // Sfida, poi ancora 401 con le credenziali
        var refused = new FakeRecorder((_, n) => n == 1 ? Challenge() : new HttpResponseMessage(HttpStatusCode.Unauthorized));
        using var api = NewApi(refused);
        Assert.False((await api.TestConnectionAsync()).Success);
        Assert.Equal(NvrLoginFailure.WrongCredentials, api.LastLoginFailure);

        // Sfida, poi risposta regolare che però dice di no
        var denied = new FakeRecorder((_, n) => n == 1 ? Challenge() : Json("{\"Result\":-1,\"ErrorString\":\"password error\"}"));
        using var api2 = NewApi(denied);
        var (success, message) = await api2.TestConnectionAsync();
        Assert.False(success);
        Assert.Equal(NvrLoginFailure.WrongCredentials, api2.LastLoginFailure);
        Assert.Contains("nome utente o password", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task La_ricerca_non_scambia_un_accesso_fallito_per_nessuna_registrazione()
    {
        var recorder = new FakeRecorder((_, _) => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var api = NewApi(recorder);

        // Nove canali = tre gruppi di richieste: l'accesso va tentato una volta sola
        var ex = await Assert.ThrowsAsync<NvrUnavailableException>(() =>
            api.SearchRecordingsAsync(new DateOnly(2026, 11, 30), Enumerable.Range(1, 9)));

        Assert.Equal(NvrLoginFailure.NotSupported, ex.Reason);
        Assert.Single(recorder.Paths);
        Assert.Equal("/digest/frmUserLogin", recorder.Paths[0]);
    }

    [Fact]
    public async Task Con_l_accesso_riuscito_un_giorno_senza_registrazioni_resta_un_elenco_vuoto()
    {
        var recorder = new FakeRecorder((request, n) => n switch
        {
            1 => Challenge(),
            _ when request.RequestUri!.AbsolutePath.EndsWith("frmUserLogin", StringComparison.Ordinal) =>
                Json("{\"Result\":0,\"Data\":{\"ChanNum\":4}}"),
            _ => Json("{\"result\":0,\"data\":{\"search_result\":[]}}")
        });
        using var api = NewApi(recorder);

        var segments = await api.SearchRecordingsAsync(new DateOnly(2026, 11, 30), [1, 2]);

        Assert.Empty(segments);
        Assert.Equal(NvrLoginFailure.None, api.LastLoginFailure);
    }
}
