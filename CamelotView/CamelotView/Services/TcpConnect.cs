using System.Net.Sockets;

namespace CamelotView.Services;

/// <summary>
/// Opening of a TCP connection with a maximum time, for the sessions that talk with the
/// devices on a thread of their own (fast playback, motion events, stream check): there the
/// code is synchronous on purpose, because it must set the pace of the reading from the
/// connection, and this is the only blocking wait on an asynchronous operation it needs.
/// </summary>
public static class TcpConnect
{
    /// <summary>
    /// False if the device does not answer within <paramref name="timeoutMs"/>. A refusal arrives
    /// as an <see cref="AggregateException"/> with the <see cref="SocketException"/> inside,
    /// the cancellation as <see cref="OperationCanceledException"/>.
    /// </summary>
    public static bool TryOpen(TcpClient client, string host, int port, int timeoutMs, CancellationToken token) =>
        client.ConnectAsync(host, port).Wait(timeoutMs, token);
}
