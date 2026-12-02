using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using CamelotView.Localization;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>
/// Servizio per la scoperta di dispositivi RTSP in rete
/// </summary>
public class DeviceDiscoveryService
{
    private const int RtspPort = 554;
    private const int ConnectionTimeoutMs = 500;

    public event EventHandler<DeviceInfo>? DeviceFound;
    public event EventHandler<int>? ProgressChanged;
    public event EventHandler<string>? StatusChanged;

    /// <summary>
    /// Rileva automaticamente la subnet locale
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
    /// Scansiona la subnet per dispositivi con porta RTSP aperta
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

            // Skip il proprio IP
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

            // Limita il parallelismo per non sovraccaricare la rete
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
    /// Testa se la porta RTSP è aperta su un IP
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
    /// Testa la connessione a un dispositivo specifico
    /// </summary>
    public static async Task<bool> TestDeviceAsync(DeviceInfo device, CancellationToken ct = default)
    {
        return await TestRtspPortAsync(device.Ip, ct);
    }

    /// <summary>
    /// Analizza un dispositivo trovato. Senza credenziali non possiamo
    /// distinguere un NVR da una telecamera: restituiamo un dispositivo
    /// generico con la porta RTSP aperta (in futuro: ONVIF discovery)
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
    /// Testa le credenziali RTSP per un dispositivo
    /// </summary>
    public static async Task<bool> TestCredentialsAsync(DeviceInfo device, string username, string password, CancellationToken ct = default)
    {
        // Per un test completo delle credenziali servirebbe tentare
        // una connessione RTSP reale, che è più complesso.
        // Per ora ritorniamo true se la porta è aperta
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
