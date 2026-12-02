using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using CamelotView.UiTests.Fakes;

namespace CamelotView.UiTests;

/// <summary>
/// The test configuration, written from scratch with invented data: it points to the fake recorder,
/// puts the window, not maximized, in a rectangle of the primary screen and enables nothing
/// that touches the PC (shutdown, start with Windows, sounds). The password is in clear text, as in
/// the configurations from before encryption: the program encrypts it at the first save.
/// </summary>
public static class TestConfig
{
    /// <summary>
    /// One camera per channel of the fake recorder that has a camera, with the recorder's
    /// name, "Main" quality (no stream changes that depend on the screen) and the
    /// resolutions already detected (no probes after 20 s).
    /// </summary>
    public static JsonObject For(FakeRecorder recorder, string layout = "grid", int focusCamera = 1)
    {
        var cameras = recorder.Model.Channels.Where(c => c.CameraAddress != null)
            .Select((c, i) => Camera(c.Number, c.Name, i));
        return Build(recorder.Rtsp.Port, recorder.Web.Port, recorder.UserName, recorder.Password, cameras, layout, focusCamera);
    }

    public static JsonObject Build(int rtspPort, int httpPort, string user, string password, IEnumerable<JsonObject> cameras, string layout = "grid", int focusCamera = 1) => new()
    {
        ["nvr"] = new JsonObject
        {
            ["ip"] = "127.0.0.1",
            ["port"] = rtspPort,
            ["username"] = user,
            ["password"] = password,
            ["httpPort"] = httpPort,
        },
        ["cameras"] = new JsonArray([.. cameras]),
        ["layout"] = new JsonObject { ["current"] = layout, ["focusCamera"] = focusCamera, ["locked"] = true },
        ["layoutPresets"] = new JsonArray(),
        ["motionDetectionMode"] = "metadata",
        ["motionSound"] = new JsonObject { ["enabled"] = false, ["file"] = "", ["volume"] = 100, ["minIntervalSeconds"] = 10 },
        ["startFullscreen"] = false,
        ["hardwareDecoding"] = true,
        ["titleBarAtBottom"] = false,
        ["autostartDelaySeconds"] = 30,
        ["scheduledExit"] = new JsonObject { ["enabled"] = false, ["time"] = "23:00", ["shutdownPc"] = false },
        // Physical pixels, on the primary screen: the window does not cover the whole screen of whoever is working
        ["window"] = new JsonObject { ["left"] = 40, ["top"] = 40, ["width"] = 1280, ["height"] = 800, ["maximized"] = false },
    };

    public static JsonObject Camera(int channel, string name, int position, string quality = "Main") => new()
    {
        ["channel"] = channel,
        ["name"] = name,
        ["enabled"] = true,
        ["position"] = position,
        ["motionDetectionEnabled"] = true,
        ["quality"] = quality,
        ["detectedStreams"] = new JsonArray(
            new JsonObject { ["quality"] = "main", ["width"] = 640, ["height"] = 360 },
            new JsonObject { ["quality"] = "sub", ["width"] = 320, ["height"] = 180 }),
    };

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static void Write(string path, JsonObject config) => File.WriteAllText(path, config.ToJsonString(Indented));

    /// <summary>The configuration as the program left it.</summary>
    public static JsonObject Read(string path) =>
        JsonNode.Parse(File.ReadAllText(path))?.AsObject() ?? throw new InvalidDataException($"{path}: not a JSON object");

    /// <summary>
    /// The differences between two configurations, as paths "section.field: before → after". The
    /// keys in <paramref name="ignore"/> (full paths) do not count.
    /// </summary>
    public static List<string> Differences(JsonNode? before, JsonNode? after, params string[] ignore)
    {
        var found = new List<string>();
        Compare(before, after, "", found, ignore);
        return found;
    }

    private static void Compare(JsonNode? a, JsonNode? b, string path, List<string> found, string[] ignore)
    {
        if (ignore.Contains(path)) return;
        if (a is JsonObject oa && b is JsonObject ob)
        {
            foreach (var key in oa.Select(p => p.Key).Union(ob.Select(p => p.Key)))
                Compare(oa[key], ob[key], path.Length == 0 ? key : $"{path}.{key}", found, ignore);
            return;
        }
        if (a is JsonArray aa && b is JsonArray ab && aa.Count == ab.Count)
        {
            for (int i = 0; i < aa.Count; i++) Compare(aa[i], ab[i], $"{path}[{i}]", found, ignore);
            return;
        }
        if (!JsonNode.DeepEquals(a, b))
            found.Add($"{path}: {a?.ToJsonString() ?? "(missing)"} → {b?.ToJsonString() ?? "(missing)"}");
    }
}
