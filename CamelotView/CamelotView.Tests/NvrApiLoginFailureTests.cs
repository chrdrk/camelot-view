using System.Net;
using System.Net.Http;
using System.Text;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// Why the login to the recorder's web interface fails, and what the user is told about it. A
/// fake HTTP handler answers in place of the recorder: no network.
/// </summary>
public sealed class NvrApiLoginFailureTests
{
    /// <summary>Answers the requests with a function and remembers the requested paths.</summary>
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
    public async Task A_recorder_without_this_interface_is_recognized()
    {
        // Like the recorders of the 2015-2016 line: the /digest/... path does not exist
        var recorder = new FakeRecorder((_, _) => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var api = NewApi(recorder);

        var (success, message) = await api.TestConnectionAsync();

        Assert.False(success);
        Assert.Equal(NvrLoginFailure.NotSupported, api.LastLoginFailure);
        Assert.Contains("does not have the web interface", message, StringComparison.Ordinal);
        Assert.Contains("Live video works", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_page_instead_of_data_is_not_our_interface()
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
    public async Task A_login_response_of_unexpected_shape_is_a_failed_login_not_an_error(string body)
    {
        var recorder = new FakeRecorder((_, _) => Json(body));
        using var api = NewApi(recorder);

        Assert.False(await api.LoginAsync());
        Assert.False(api.IsLoggedIn);
    }

    [Fact]
    public async Task A_recorder_that_does_not_answer_is_told_apart()
    {
        var recorder = new FakeRecorder((_, _) => throw new HttpRequestException("connection refused"));
        using var api = NewApi(recorder);

        var (success, message) = await api.TestConnectionAsync();

        Assert.False(success);
        Assert.Equal(NvrLoginFailure.Unreachable, api.LastLoginFailure);
        Assert.Contains("192.0.2.10", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refused_credentials_are_told_apart()
    {
        // Challenge, then 401 again with the credentials
        var refused = new FakeRecorder((_, n) => n == 1 ? Challenge() : new HttpResponseMessage(HttpStatusCode.Unauthorized));
        using var api = NewApi(refused);
        Assert.False((await api.TestConnectionAsync()).Success);
        Assert.Equal(NvrLoginFailure.WrongCredentials, api.LastLoginFailure);

        // Challenge, then a regular response that says no
        var denied = new FakeRecorder((_, n) => n == 1 ? Challenge() : Json("{\"Result\":-1,\"ErrorString\":\"password error\"}"));
        using var api2 = NewApi(denied);
        var (success, message) = await api2.TestConnectionAsync();
        Assert.False(success);
        Assert.Equal(NvrLoginFailure.WrongCredentials, api2.LastLoginFailure);
        Assert.Contains("user name or password", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_search_does_not_mistake_a_failed_login_for_no_recordings()
    {
        var recorder = new FakeRecorder((_, _) => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var api = NewApi(recorder);

        // Nine channels = three groups of requests: the login must be tried only once
        var ex = await Assert.ThrowsAsync<NvrUnavailableException>(() =>
            api.SearchRecordingsAsync(new DateOnly(2026, 11, 30), Enumerable.Range(1, 9)));

        Assert.Equal(NvrLoginFailure.NotSupported, ex.Reason);
        Assert.Single(recorder.Paths);
        Assert.Equal("/digest/frmUserLogin", recorder.Paths[0]);
    }

    [Fact]
    public async Task With_a_successful_login_a_day_without_recordings_stays_an_empty_list()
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
