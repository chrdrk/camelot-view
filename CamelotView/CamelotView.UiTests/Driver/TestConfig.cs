using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using CamelotView.UiTests.Fakes;

namespace CamelotView.UiTests;

/// <summary>
/// La configurazione di prova, scritta da zero con dati inventati: punta al finto registratore,
/// mette la finestra non ingrandita in un rettangolo dello schermo principale e non attiva nulla
/// che tocchi il PC (spegnimento, avvio automatico, suoni). La password è in chiaro, come nelle
/// configurazioni di prima della cifratura: il programma la cifra al primo salvataggio.
/// </summary>
public static class TestConfig
{
    /// <summary>
    /// Una telecamera per canale del finto registratore che ha una telecamera, con il nome del
    /// registratore, qualità «Main» (niente cambi di flusso che dipendono dallo schermo) e le
    /// risoluzioni già rilevate (niente sonde dopo 20 s).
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
        // Pixel reali, sullo schermo principale: la finestra non copre tutto lo schermo di chi lavora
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

    /// <summary>La configurazione come l'ha lasciata il programma.</summary>
    public static JsonObject Read(string path) =>
        JsonNode.Parse(File.ReadAllText(path))?.AsObject() ?? throw new InvalidDataException($"{path}: non è un oggetto JSON");

    /// <summary>
    /// Le differenze fra due configurazioni, come percorsi «sezione.campo: prima → dopo». Le
    /// chiavi in <paramref name="ignore"/> (percorsi completi) non contano.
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
            found.Add($"{path}: {a?.ToJsonString() ?? "(assente)"} → {b?.ToJsonString() ?? "(assente)"}");
    }
}
