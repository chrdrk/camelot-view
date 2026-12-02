using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>Gli errori attesi per tipo di operazione, usati nei filtri dei catch.</summary>
public class ExpectedFailuresTests
{
    [Fact]
    public void Un_errore_di_programmazione_non_passa_per_atteso()
    {
        Exception[] bugs = [new ArgumentNullException("x"), new IndexOutOfRangeException(), new DivideByZeroException(), new OutOfMemoryException()];

        foreach (var bug in bugs)
        {
            Assert.False(ExpectedFailures.IsNetwork(bug), bug.GetType().Name);
            Assert.False(ExpectedFailures.IsVlc(bug), bug.GetType().Name);
            Assert.False(ExpectedFailures.IsProcessStart(bug), bug.GetType().Name);
            Assert.False(ExpectedFailures.IsCrypto(bug), bug.GetType().Name);
        }
    }

    [Fact]
    public void Gli_errori_di_rete_si_riconoscono_anche_raggruppati()
    {
        Assert.True(ExpectedFailures.IsNetwork(new SocketException()));
        Assert.True(ExpectedFailures.IsNetwork(new TimeoutException()));
        Assert.True(ExpectedFailures.IsNetwork(new TaskCanceledException()));
        Assert.True(ExpectedFailures.IsNetwork(new AggregateException(new IOException(), new SocketException())));

        // un gruppo che nasconde un errore di programmazione non è «solo rete»
        Assert.False(ExpectedFailures.IsNetwork(new AggregateException(new IOException(), new ArgumentNullException("x"))));
        Assert.False(ExpectedFailures.IsNetwork(new AggregateException()));
    }

    [Fact]
    public void File_cifratura_e_risposte_dei_dispositivi()
    {
        Assert.True(ExpectedFailures.IsFileSystem(new FileNotFoundException()));
        Assert.True(ExpectedFailures.IsFileSystem(new UnauthorizedAccessException()));
        Assert.True(ExpectedFailures.IsCrypto(new System.Security.Cryptography.CryptographicException()));
        Assert.True(ExpectedFailures.IsCrypto(new FormatException()));          // testo cifrato rovinato
        Assert.True(ExpectedFailures.IsJson(new JsonException()));
        Assert.True(ExpectedFailures.IsDeviceRequest(new JsonException()));
        Assert.True(ExpectedFailures.IsDeviceRequest(new SocketException()));
        Assert.False(ExpectedFailures.IsFileSystem(new InvalidCastException()));
    }
}
