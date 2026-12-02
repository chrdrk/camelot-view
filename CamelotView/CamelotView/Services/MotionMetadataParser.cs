using System.Text;
using System.Text.RegularExpressions;

namespace CamelotView.Services;

/// <summary>
/// Lettura degli eventi di movimento dal flusso di una sessione RTSP sulla traccia metadata
/// ONVIF: sullo stesso socket si alternano pacchetti RTP (prefisso «$», trasporto interleaved) e
/// risposte RTSP; dentro i pacchetti RTP viaggiano documenti XML <c>tt:MetadataStream</c>, che
/// possono essere spezzati su più pacchetti. Formato in docs/PROTOCOLLO.md §4.
///
/// Solo interpretazione dei byte, niente rete: la sessione la tiene <see cref="MetadataMotionSource"/>.
/// </summary>
public static class MotionMetadataParser
{
    /// <summary>Oltre questa dimensione un accumulo senza un messaggio completo viene scartato.</summary>
    public const int MaxBuffer = 64 * 1024;

    /// <summary>
    /// Consuma dal buffer i messaggi completi (pacchetti interleaved o risposte RTSP) e aggiunge a
    /// <paramref name="states"/> gli stati di movimento trovati, nell'ordine di arrivo. Ciò che
    /// è incompleto resta nel buffer per la prossima chiamata.
    /// </summary>
    /// <param name="buffer">I byte letti dal socket e non ancora interpretati.</param>
    /// <param name="xml">Il testo XML accumulato fra un pacchetto e l'altro.</param>
    /// <param name="states">Vero = movimento, falso = fine movimento dichiarata dal dispositivo.</param>
    public static void Drain(List<byte> buffer, StringBuilder xml, List<bool> states)
    {
        while (buffer.Count > 0)
        {
            if (buffer[0] == (byte)'$')
            {
                // Pacchetto interleaved: '$' + canale(1) + lunghezza(2 big-endian) + contenuto
                if (buffer.Count < 4) return;
                int interleavedChannel = buffer[1];
                int len = (buffer[2] << 8) | buffer[3];
                if (buffer.Count < 4 + len) return;

                var payload = buffer.GetRange(4, len).ToArray();
                buffer.RemoveRange(0, 4 + len);

                // Canale 0 = dati RTP della traccia metadata
                if (interleavedChannel == 0)
                    AppendRtpPacket(payload, xml, states);
            }
            else
            {
                // Risposta RTSP (es. alla richiesta che tiene viva la sessione): intestazioni + corpo
                int headerEnd = IndexOfCrlfCrlf(buffer);
                if (headerEnd < 0)
                {
                    // Intestazione incompleta; protezione contro byte estranei senza «$»
                    if (buffer.Count > MaxBuffer) buffer.Clear();
                    return;
                }
                var header = Encoding.ASCII.GetString(buffer.GetRange(0, headerEnd).ToArray());
                int contentLength = ParseContentLength(header);
                long total = (long)headerEnd + 4 + contentLength;
                if (buffer.Count < total) return; // corpo non ancora completo
                buffer.RemoveRange(0, (int)total);
            }
        }
    }

    /// <summary>
    /// Aggiunge il contenuto XML di un pacchetto RTP a quello accumulato ed estrae gli eventi dei
    /// documenti <c>tt:MetadataStream</c> diventati completi.
    /// </summary>
    public static void AppendRtpPacket(byte[] packet, StringBuilder xml, List<bool> states)
    {
        if (packet.Length < 12) return;

        // Lunghezza dell'intestazione RTP: 12 di base + 4*CSRC + (estensione ? 4 + 4*parole : 0)
        int csrc = packet[0] & 0x0F;
        bool hasExt = (packet[0] & 0x10) != 0;
        int headerLen = 12 + 4 * csrc;
        if (hasExt)
        {
            if (packet.Length < headerLen + 4) return;
            int extWords = (packet[headerLen + 2] << 8) | packet[headerLen + 3];
            headerLen += 4 + 4 * extWords;
        }
        if (packet.Length <= headerLen) return;

        xml.Append(Encoding.UTF8.GetString(packet, headerLen, packet.Length - headerLen));

        // Tutti i blocchi <tt:MetadataStream>...</tt:MetadataStream> completi
        while (true)
        {
            var s = xml.ToString();
            int start = s.IndexOf("<tt:MetadataStream", StringComparison.Ordinal);
            if (start < 0)
            {
                if (xml.Length > MaxBuffer) xml.Clear();
                break;
            }
            int endTag = s.IndexOf("</tt:MetadataStream>", start, StringComparison.Ordinal);
            if (endTag < 0)
            {
                // Documento non ancora completo; via ciò che precede il suo inizio
                if (start > 0) xml.Remove(0, start);
                if (xml.Length > MaxBuffer) xml.Clear();
                break;
            }
            int endPos = endTag + "</tt:MetadataStream>".Length;
            var doc = s.Substring(start, endPos - start);
            xml.Remove(0, endPos);

            if (ReadMotionState(doc) is bool isMotion) states.Add(isMotion);
        }
    }

    /// <summary>
    /// Lo stato di movimento dichiarato da un documento metadata, o null se il documento non è
    /// un evento di movimento. Riconosce le due forme previste da ONVIF:
    /// <list type="bullet">
    /// <item><c>tns1:VideoSource/MotionAlarm</c> con il campo <c>State</c>: quella dei dispositivi
    /// provati;</item>
    /// <item><c>tns1:RuleEngine/CellMotionDetector/Motion</c> con il campo <c>IsMotion</c>: letta
    /// come la descrive lo standard, mai vista su un apparecchio.</item>
    /// </list>
    /// Gli attributi del campo possono stare in un ordine o nell'altro.
    /// </summary>
    public static bool? ReadMotionState(string document)
    {
        string? value =
            document.Contains("MotionAlarm", StringComparison.Ordinal) ? ReadItem(document, "State")
            : document.Contains("CellMotionDetector", StringComparison.Ordinal) ? ReadItem(document, "IsMotion")
            : null;

        return value?.Equals("true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Il valore del campo con quel nome (<c>SimpleItem Name="…" Value="…"</c>), o null.</summary>
    private static string? ReadItem(string document, string name)
    {
        var item = Regex.Match(document, $@"Name=""{name}""\s+Value=""([^""]+)""");
        if (!item.Success)
            item = Regex.Match(document, $@"Value=""(true|false)""\s+Name=""{name}""");
        return item.Success ? item.Groups[1].Value : null;
    }

    /// <summary>
    /// La lunghezza del corpo dichiarata da un'intestazione RTSP. Un valore assurdo o non
    /// numerico (flusso fuori sincronia) vale 0 invece di far saltare la lettura.
    /// </summary>
    public static int ParseContentLength(string header)
    {
        var cl = Regex.Match(header, @"Content-Length:\s*(\d+)", RegexOptions.IgnoreCase);
        if (cl.Success && int.TryParse(cl.Groups[1].Value, out var len) && len >= 0 && len <= MaxBuffer)
            return len;
        return 0;
    }

    /// <summary>Posizione della riga vuota che chiude le intestazioni, o -1.</summary>
    public static int IndexOfCrlfCrlf(List<byte> b)
    {
        for (int i = 0; i + 3 < b.Count; i++)
            if (b[i] == 13 && b[i + 1] == 10 && b[i + 2] == 13 && b[i + 3] == 10)
                return i;
        return -1;
    }
}
