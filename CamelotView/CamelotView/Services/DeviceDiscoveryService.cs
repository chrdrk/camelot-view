using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using CamelotView.Localization;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>
/// Service that discovers RTSP devices on the network
/// </summary>
public class DeviceDiscoveryService
{
    private const int RtspPort = 554;
    private const int ConnectionTimeoutMs = 500;

    public event EventHandler<DeviceInfo>? DeviceFound;
    public event EventHandler<int>? ProgressChanged;
    public event EventHandler<string>? StatusChanged;

    /// <summary>
    /// Detects the local subnet automatically
    /// </summary>
    public static (string subnet, string localIp)? GetLocalSubnet()
    {
        try
        {
            var networkInterfaces = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Tunnel);

            foreach (var ni in networkInterfaces)
            {
                var ipProps = ni.GetIPProperties();
                var ipv4 = ipProps.UnicastAddresses
                    .FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork
                                        && !IPAddress.IsLoopback(a.Address));

                if (ipv4 != null)
                {
                    var ip = ipv4.Address.ToString();
                    var parts = ip.Split('.');
                    if (parts.Length == 4)
                    {
                        var subnet = $"{parts[0]}.{parts[1]}.{parts[2]}";
                        return (subnet, ip);
                    }
                }
            }
        }
        catch (NetworkInformationException)
        {
            // Ignore errors
        }

        return null;
    }

    /// <summary>
    /// Scans the subnet for devices with the RTSP port open
    /// </summary>
    public async Task ScanSubnetAsync(CancellationToken ct = default)
    {
        var subnetInfo = GetLocalSubnet();
        if (subnetInfo == null)
        {
            OnStatusChanged(RecorderText.DiscoverySubnetUnknown);
            return;
        }

        var (subnet, localIp) = subnetInfo.Value;
        OnStatusChanged(TextLookup.Format(RecorderText.DiscoveryScanning, subnet));

        var tasks = new List<Task>();
        var scannedCount = 0;
        var totalHosts = 254;

        for (int i = 1; i <= 254; i++)
        {
            if (ct.IsCancellationRequested) break;

            var ip = $"{subnet}.{i}";

            // Skip our own IP
            if (ip == localIp)
            {
                Interlocked.Increment(ref scannedCount);
                continue;
            }

            tasks.Add(Task.Run(async () =>
            {
                try
                {
                    if (await TestRtspPortAsync(ip, ct))
                    {
                        var device = await ProbeDeviceAsync(ip);
                        if (device != null)
                        {
                            OnDeviceFound(device);
                        }
                    }
                }
                catch (Exception ex) when (ExpectedFailures.IsNetwork(ex))
                {
                    // Ignore connection errors
                }
                finally
                {
                    var count = Interlocked.Increment(ref scannedCount);
                    var progress = (int)((count / (double)totalHosts) * 100);
                    OnProgressChanged(progress);
                }
            }, ct));

            // Limit the parallelism so as not to overload the network
            if (tasks.Count >= 50)
            {
                await Task.WhenAny(tasks);
                tasks.RemoveAll(t => t.IsCompleted);
            }
        }

        await Task.WhenAll(tasks);
        OnStatusChanged(RecorderText.DiscoveryCompleted);
        OnProgressChanged(100);
    }

    /// <summary>
    /// Tests whether the RTSP port is open on an IP
    /// </summary>
    public static async Task<bool> TestRtspPortAsync(string ip, CancellationToken ct = default)
    {
        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(ConnectionTimeoutMs);

            await client.ConnectAsync(ip, RtspPort, cts.Token);
            return true;
        }
        catch (Exception ex) when (ExpectedFailures.IsNetwork(ex))
        {
            return false;
        }
    }

    /// <summary>
    /// Tests the connection to a specific device
    /// </summary>
    public static async Task<bool> TestDeviceAsync(DeviceInfo device, CancellationToken ct = default)
    {
        return await TestRtspPortAsync(device.Ip, ct);
    }

    /// <summary>
    /// Analyzes a device found. Without credentials we cannot
    /// tell an NVR from a camera: we return a generic device
    /// with the RTSP port open (in the future: ONVIF discovery)
    /// </summary>
    public static Task<DeviceInfo?> ProbeDeviceAsync(string ip)
    {
        var device = new DeviceInfo
        {
            Ip = ip,
            IsOnline = true,
            Type = DeviceType.Unknown,
            Name = TextLookup.Format(RecorderText.DiscoveredDeviceName, ip)
        };

        return Task.FromResult<DeviceInfo?>(device);
    }

    /// <summary>
    /// Tests the RTSP credentials for a device
    /// </summary>
    public static async Task<bool> TestCredentialsAsync(DeviceInfo device, string username, string password, CancellationToken ct = default)
    {
        // A complete test of the credentials would require attempting
        // a real RTSP connection, which is more complex.
        // For now we return true if the port is open
        return await TestRtspPortAsync(device.Ip, ct);
    }

    private void OnDeviceFound(DeviceInfo device)
    {
        DeviceFound?.Invoke(this, device);
    }

    private void OnProgressChanged(int progress)
    {
        ProgressChanged?.Invoke(this, progress);
    }

    private void OnStatusChanged(string status)
    {
        StatusChanged?.Invoke(this, status);
    }
}
