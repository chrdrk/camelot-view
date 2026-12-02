using System.Globalization;

namespace CamelotView.UiTests.Fakes;

/// <summary>Un canale del finto registratore: nome e, se c'è una telecamera associata, il suo indirizzo.</summary>
public sealed record FakeChannel(int Number, string Name, string? CameraAddress);

/// <summary>Come risponde l'interfaccia web del finto registratore.</summary>
public enum FakeWebMode
{
    /// <summary>L'interfaccia dei registratori serie 100 dal 2017: accesso Digest e risposte JSON.</summary>
    Normal,

    /// <summary>Come i registratori 2015-2016: l'indirizzo /digest/... non esiste (404).</summary>
    NotSupported
}

/// <summary>
/// Ciò che il finto registratore dichiara di sé: canali, nomi, telecamere associate, firmware.
/// Solo dati inventati: gli indirizzi delle telecamere sono quelli riservati alla documentazione
/// (192.0.2.x) e gli indirizzi fisici si compongono a partire da numeri.
/// </summary>
public sealed class FakeRecorderModel
{
    private readonly object _lock = new();
    private List<FakeChannel> _channels = [];

    public FakeRecorderModel(IEnumerable<FakeChannel> channels) => SetChannels(channels);

    /// <summary>Quattro canali, tutti con una telecamera: «Finta 1» … «Finta 4».</summary>
    public static FakeRecorderModel FourCameras() =>
        new(Enumerable.Range(1, 4).Select(n => new FakeChannel(n, $"Finta {n}", DocumentationAddress(10 + n))));

    public IReadOnlyList<FakeChannel> Channels
    {
        get
        {
            lock (_lock) return [.. _channels];
        }
    }

    /// <summary>Cambia l'elenco dei canali, come se qualcuno l'avesse modificato sul registratore.</summary>
    public void SetChannels(IEnumerable<FakeChannel> channels)
    {
        lock (_lock) _channels = [.. channels.OrderBy(c => c.Number)];
    }

    /// <summary>Le registrazioni che la ricerca restituisce, giorno per giorno.</summary>
    public FakeRecordingCatalog Recordings { get; } = new();

    public string FirmwareVersion { get; set; } = "1.2.2 2017-09-27";

    public string UserName { get; set; } = "prova";

    public string Password { get; set; } = "finta";

    /// <summary>Un indirizzo della rete riservata alla documentazione (RFC 5737).</summary>
    public static string DocumentationAddress(int last) => string.Create(CultureInfo.InvariantCulture, $"192.0.2.{last}");

    /// <summary>
    /// Un indirizzo fisico inventato: prefisso «amministrato localmente» (02) e il numero in fondo.
    /// Composto qui perché nei file del repository non deve comparire scritto per intero.
    /// </summary>
    public static string MadeUpHardwareAddress(int n)
    {
        byte[] bytes = [0x02, 0x00, 0x00, 0x00, 0x00, (byte)n];
        return string.Join(":", bytes.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
    }
}
