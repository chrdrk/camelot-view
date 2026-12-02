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
/// The errors expected from each kind of operation, for the filters of the <c>catch</c> clauses:
/// <c>catch (Exception ex) when (ExpectedFailures.IsNetwork(ex))</c>. This way whoever catches says
/// what it can handle; everything else is a defect of the program and must reach the general handler
/// instead of disappearing. The lists live in one place only because the same operations
/// recur in many places.
/// </summary>
public static class ExpectedFailures
{
    /// <summary>Files and folders: missing, in use, without permission, invalid path.</summary>
    public static bool IsFileSystem(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or NotSupportedException or SecurityException or ArgumentException;

    /// <summary>
    /// Network: device not responding, connection dropped, wait timed out or cancelled.
    /// It also looks inside the aggregated exceptions of synchronous waits.
    /// </summary>
    public static bool IsNetwork(Exception ex) => ex switch
    {
        AggregateException aggregate => aggregate.InnerExceptions.Count > 0 && aggregate.InnerExceptions.All(IsNetwork),
        _ => ex is SocketException or IOException or HttpRequestException or TimeoutException
                 or OperationCanceledException or ObjectDisposedException or InvalidOperationException
    };

    /// <summary>LibVLC: player already released or in a state that does not accept the command.</summary>
    public static bool IsVlc(Exception ex) =>
        ex is VLCException or ObjectDisposedException or InvalidOperationException;

    /// <summary>Starting another program or opening a file with the associated program.</summary>
    public static bool IsProcessStart(Exception ex) =>
        ex is Win32Exception or InvalidOperationException or FileNotFoundException or PlatformNotSupportedException;

    /// <summary>Encryption of the password with DPAPI, and reading of what had been encrypted.</summary>
    public static bool IsCrypto(Exception ex) =>
        ex is CryptographicException or FormatException or PlatformNotSupportedException;

    /// <summary>A device response that does not have the expected shape.</summary>
    public static bool IsJson(Exception ex) =>
        ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException;

    /// <summary>Request to a device: the network can drop and the response may not have the expected shape.</summary>
    public static bool IsDeviceRequest(Exception ex) => IsNetwork(ex) || IsJson(ex);

    /// <summary>Windows components used from outside: COM, clipboard, calls by name.</summary>
    public static bool IsInterop(Exception ex) =>
        ex is ExternalException or InvalidComObjectException or TargetInvocationException
            or MissingMemberException or InvalidCastException or NullReferenceException;
}
