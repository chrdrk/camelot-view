using System.Diagnostics;
using System.Globalization;
using System.Text;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>
/// Il rapporto di diagnostica del registratore: una serie di letture (dispositivo, canali, dischi,
/// sessioni, rilevamento del movimento) messe in un testo da allegare a una segnalazione. Solo
/// letture: non modifica niente sul dispositivo.
/// </summary>
public static class NvrDiagnostics
{
    // Cultura invariante: il rapporto finisce in un file che si allega alle segnalazioni,
    // deve avere lo stesso formato su qualunque Windows
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static async Task<string> RunAsync(NvrApiService api)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Inv, $"=== Diagnostica NVR {api.BaseUrl} — {DateTime.Now:yyyy-MM-dd HH:mm:ss} ===");
        sb.AppendLine("(sole letture, nessuna modifica al dispositivo)");
        sb.AppendLine();

        var sw = Stopwatch.StartNew();
        var reused = api.IsLoggedIn;
        var loggedIn = reused || await api.LoginAsync();
        sb.AppendLine(Inv, $"Login: {(loggedIn ? "OK" : "FALLITO")} {(reused ? "(sessione riusata)" : $"({sw.ElapsedMilliseconds} ms)")}");
        if (!loggedIn)
        {
            sb.AppendLine(Inv, $"Impossibile proseguire ({api.LastLoginFailure}): {api.DescribeLoginFailure()}");
            return sb.ToString();
        }

        await AppendDeviceAsync(sb, api);
        var channels = await api.GetChannelsAsync();
        AppendChannels(sb, channels);
        AppendDisks(sb, await api.GetDisksAsync());
        AppendSessions(sb, await api.GetOnlineUsersAsync());
        await AppendMotionAsync(sb, api, channels);

        sb.AppendLine();
        sb.AppendLine(Inv, $"Durata totale: {sw.ElapsedMilliseconds} ms");
        return sb.ToString();
    }

    private static async Task AppendDeviceAsync(StringBuilder sb, NvrApiService api)
    {
        var info = api.DeviceInfo!;
        var system = await new NvrDeviceReader(api).GetSystemInfoAsync();
        var verdict = FirmwareCompatibility.ForRecorder(system?.SoftwareVersion);

        sb.AppendLine();
        sb.AppendLine("--- Dispositivo ---");
        sb.AppendLine(Inv, $"Tipo:            {info.DeviceType} (DVRType={info.DvrType})");
        sb.AppendLine(Inv, $"Firmware:        {system?.SoftwareVersion} {system?.VersionDescription}");
        sb.AppendLine(Inv, $"Compatibilità:   {verdict.Level}: {verdict.Message}");
        sb.AppendLine(Inv, $"Seriale:         {info.SerialNumber}");
        sb.AppendLine(Inv, $"Canali:          {info.ChannelCount}");
        sb.AppendLine(Inv, $"Porte:           HTTP {info.HttpPort}, RTSP {info.RtspPort}, RTMP {info.RtmpPort}, DVR {info.DvrPort}");
        sb.AppendLine(Inv, $"Allarmi:         {info.AlarmInCount} ingressi, {info.AlarmOutCount} uscite");
        sb.AppendLine(Inv, $"Smart/IA:        {(info.SupportSmart ? "supportato" : "no")}");
        sb.AppendLine(Inv, $"IP dichiarati:   {string.Join(", ", info.NvrIps)}");
    }

    private static void AppendChannels(StringBuilder sb, List<ChannelInfo> channels)
    {
        sb.AppendLine();
        sb.AppendLine("--- Canali ---");
        foreach (var c in channels)
        {
            var ipc = c.HasIpc ? $"{c.IpcIp}:{c.IpcPort} proto={c.IpcProtocol}{(string.IsNullOrEmpty(c.IpcMac) ? "" : " mac=" + c.IpcMac)}" : "(nessuna telecamera)";
            sb.AppendLine(Inv, $"CH{c.Channel:D2}  {c.Name,-32} {ipc}");
        }
        sb.AppendLine(Inv, $"Totale: {channels.Count} canali, {channels.Count(c => c.HasIpc)} con telecamera associata");
    }

    private static void AppendDisks(StringBuilder sb, List<DiskInfo> disks)
    {
        sb.AppendLine();
        sb.AppendLine("--- Dischi (frmGetHDInfo) ---");
        foreach (var d in disks.Where(d => d.Present))
            sb.AppendLine(Inv, $"HD{d.Index}  {d.CapacityMb / 1024.0:F0} GB, liberi {d.FreeMb / 1024.0:F0} GB, stato={d.Status}, {(d.Recording ? "in registrazione" : "non in registrazione")}");
        if (!disks.Any(d => d.Present)) sb.AppendLine("Nessun disco presente");
    }

    private static void AppendSessions(StringBuilder sb, List<OnlineUserInfo> users)
    {
        sb.AppendLine();
        sb.AppendLine("--- Sessioni registrate sull'NVR (frmUserOnline) ---");
        foreach (var g in users.GroupBy(u => (u.LoginIp, u.UserName, u.IsLocal)).OrderBy(g => g.Key.LoginIp))
        {
            var last = g.Max(u => u.LoginTime);
            sb.AppendLine(Inv, $"{g.Key.LoginIp,-16} {g.Key.UserName,-12} x{g.Count(),-3} {(g.Key.IsLocal ? "locale" : "remoto")}  ultimo login {last}");
        }
        sb.AppendLine(Inv, $"Totale: {users.Count} voci. Nota: ogni login HTTP aggiunge una voce e l'NVR non espone un logout; l'app fa un solo login per operazione.");
    }

    private static async Task AppendMotionAsync(StringBuilder sb, NvrApiService api, List<ChannelInfo> channels)
    {
        sb.AppendLine();
        sb.AppendLine("--- Motion detection per canale (frmMotionDetPara) ---");
        foreach (var c in channels.Where(c => c.HasIpc))
        {
            var mp = await api.GetMotionParamsAsync(c.Channel);
            if (mp == null)
            {
                sb.AppendLine(Inv, $"CH{c.Channel:D2}  lettura fallita");
                continue;
            }
            var rows = mp.Grid.Length;
            var cols = rows > 0 ? mp.Grid[0].Length : 0;
            var active = mp.Grid.Sum(r => r.Count(x => x));
            sb.AppendLine(Inv, $"CH{c.Channel:D2}  {(mp.Enabled ? "attivo " : "spento ")} sensibilità={mp.Sensitivity} griglia={cols}x{rows} celle attive={active}");
        }
    }
}
