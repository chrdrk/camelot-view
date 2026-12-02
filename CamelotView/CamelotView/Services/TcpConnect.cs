using System.Net.Sockets;

namespace CamelotView.Services;

/// <summary>
/// Apertura di un collegamento TCP con un tempo massimo, per le sessioni che parlano con i
/// dispositivi su un thread tutto loro (riproduzione veloce, eventi di movimento, controllo dei
/// flussi): lì il codice è sincrono di proposito, perché deve dare il ritmo alla lettura dal
/// collegamento, e questa è l'unica attesa bloccante su un'operazione asincrona che gli serve.
/// </summary>
public static class TcpConnect
{
    /// <summary>
    /// Falso se il dispositivo non risponde entro <paramref name="timeoutMs"/>. Un rifiuto arriva
    /// come <see cref="AggregateException"/> con dentro la <see cref="SocketException"/>,
    /// l'annullamento come <see cref="OperationCanceledException"/>.
    /// </summary>
    public static bool TryOpen(TcpClient client, string host, int port, int timeoutMs, CancellationToken token) =>
        client.ConnectAsync(host, port).Wait(timeoutMs, token);
}
