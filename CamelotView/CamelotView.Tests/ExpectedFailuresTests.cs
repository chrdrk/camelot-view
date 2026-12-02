using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>The expected errors by kind of operation, used in the catch filters.</summary>
public class ExpectedFailuresTests
{
    [Fact]
    public void A_programming_error_does_not_pass_as_expected()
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
    public void Network_errors_are_recognized_even_when_grouped()
    {
        Assert.True(ExpectedFailures.IsNetwork(new SocketException()));
        Assert.True(ExpectedFailures.IsNetwork(new TimeoutException()));
        Assert.True(ExpectedFailures.IsNetwork(new TaskCanceledException()));
        Assert.True(ExpectedFailures.IsNetwork(new AggregateException(new IOException(), new SocketException())));

        // a group that hides a programming error is not "network only"
        Assert.False(ExpectedFailures.IsNetwork(new AggregateException(new IOException(), new ArgumentNullException("x"))));
        Assert.False(ExpectedFailures.IsNetwork(new AggregateException()));
    }

    [Fact]
    public void Files_encryption_and_device_answers()
    {
        Assert.True(ExpectedFailures.IsFileSystem(new FileNotFoundException()));
        Assert.True(ExpectedFailures.IsFileSystem(new UnauthorizedAccessException()));
        Assert.True(ExpectedFailures.IsCrypto(new System.Security.Cryptography.CryptographicException()));
        Assert.True(ExpectedFailures.IsCrypto(new FormatException()));          // damaged encrypted text
        Assert.True(ExpectedFailures.IsJson(new JsonException()));
        Assert.True(ExpectedFailures.IsDeviceRequest(new JsonException()));
        Assert.True(ExpectedFailures.IsDeviceRequest(new SocketException()));
        Assert.False(ExpectedFailures.IsFileSystem(new InvalidCastException()));
    }
}
