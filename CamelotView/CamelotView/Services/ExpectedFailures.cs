using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Text.Json;
using LibVLCSharp.Shared;

namespace CamelotView.Services;

/// <summary>
/// Gli errori che ci si aspetta da ciascun tipo di operazione, per i filtri dei <c>catch</c>:
/// <c>catch (Exception ex) when (ExpectedFailures.IsNetwork(ex))</c>. Chi cattura dice così cosa
/// sa gestire; tutto il resto è un difetto del programma e deve arrivare al gestore generale
/// invece di sparire. Gli elenchi stanno in un posto solo perché le stesse operazioni si
/// ripetono in molti punti.
/// </summary>
public static class ExpectedFailures
{
    /// <summary>File e cartelle: assenti, occupati, senza permesso, percorso non valido.</summary>
    public static bool IsFileSystem(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or NotSupportedException or SecurityException or ArgumentException;

    /// <summary>
    /// Rete: dispositivo che non risponde, collegamento caduto, attesa scaduta o annullata.
    /// Guarda anche dentro le eccezioni raggruppate delle attese sincrone.
    /// </summary>
    public static bool IsNetwork(Exception ex) => ex switch
    {
        AggregateException aggregate => aggregate.InnerExceptions.Count > 0 && aggregate.InnerExceptions.All(IsNetwork),
        _ => ex is SocketException or IOException or HttpRequestException or TimeoutException
                 or OperationCanceledException or ObjectDisposedException or InvalidOperationException
    };

    /// <summary>LibVLC: player già rilasciato o in uno stato che non accetta il comando.</summary>
    public static bool IsVlc(Exception ex) =>
        ex is VLCException or ObjectDisposedException or InvalidOperationException;

    /// <summary>Avvio di un altro programma o apertura di un file con il programma associato.</summary>
    public static bool IsProcessStart(Exception ex) =>
        ex is Win32Exception or InvalidOperationException or FileNotFoundException or PlatformNotSupportedException;

    /// <summary>Cifratura della password con DPAPI, e lettura di ciò che era stato cifrato.</summary>
    public static bool IsCrypto(Exception ex) =>
        ex is CryptographicException or FormatException or PlatformNotSupportedException;

    /// <summary>Risposta di un dispositivo che non ha la forma attesa.</summary>
    public static bool IsJson(Exception ex) =>
        ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException;

    /// <summary>Domanda a un dispositivo: la rete può cadere e la risposta può non avere la forma attesa.</summary>
    public static bool IsDeviceRequest(Exception ex) => IsNetwork(ex) || IsJson(ex);

    /// <summary>Componenti di Windows usati da fuori: COM, appunti, chiamate per nome.</summary>
    public static bool IsInterop(Exception ex) =>
        ex is ExternalException or InvalidComObjectException or TargetInvocationException
            or MissingMemberException or InvalidCastException or NullReferenceException;
}
