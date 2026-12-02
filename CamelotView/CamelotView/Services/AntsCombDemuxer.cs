using System.Buffers.Binary;

namespace CamelotView.Services;

/// <summary>Un fotogramma video estratto dal contenitore AntsComb.</summary>
/// <param name="IsKeyFrame">Fotogramma chiave (porta anche SPS e PPS).</param>
/// <param name="Number">Numero progressivo del fotogramma sul registratore.</param>
/// <param name="Time">Istante di registrazione, nell'ora locale del registratore.</param>
/// <param name="Timestamp90k">Orologio a 90 kHz del flusso (come il timestamp RTP).</param>
/// <param name="Width">Larghezza in pixel.</param>
/// <param name="Height">Altezza in pixel.</param>
/// <param name="Data">H.264 in formato Annex B (NAL preceduti da start code).</param>
public readonly record struct AntsCombFrame(
    bool IsKeyFrame, uint Number, DateTime Time, uint Timestamp90k, int Width, int Height, byte[] Data);

/// <summary>
/// Demuxer del contenitore «AntsComb» (payload RTP 110), con cui i registratori
/// antsvision inviano le registrazioni sul path <c>recording_comb</c>: a differenza
/// del path <c>recording</c>, qui il flusso arriva senza limite di velocità, ed è
/// ciò che permette la riproduzione a x2/x4/x8.
///
/// Formato ricavato osservando il flusso di un IPNVR116D (firmware 1.2.2) e
/// verificato decodificando l'H.264 estratto:
///
/// Pacchetto RTP: header standard con bit di estensione; l'estensione ha profilo
/// <c>0xC4DB</c> e 4 parole di dati (il primo byte vale 0x40 sul primo pacchetto di
/// un fotogramma, 0x80 sull'ultimo). Dopo l'estensione, i payload messi in fila
/// formano una sequenza di record, tutti con intestazione di 36 byte little-endian:
///
/// <code>
///  +0  magic        00 00 01 AB  (un record con magic 0 è un riempitivo di 36 byte)
///  +4  tipo         flusso principale: 1 = fotogramma chiave, 9 = predetto;
///                   flusso secondario (stream=1): 18 = chiave, 19 = predetto
///  +8  numero       progressivo del fotogramma
/// +12  secondi      ora locale del registratore, come secondi dal 1970
/// +16  microsecondi dentro il secondo
/// +20  lunghezza    byte di H.264 che seguono l'intestazione
/// +24  larghezza (16 bit), +26 altezza (16 bit)
/// +28  (non interpretato, osservato 8)
/// +32  timestamp a 90 kHz
/// </code>
///
/// La classe non fa I/O: riceve i pacchetti RTP e restituisce i fotogrammi.
/// </summary>
public sealed class AntsCombDemuxer
{
    public const int PayloadType = 110;

    private const int RecordHeaderSize = 36;
    private const uint FrameMagic = 0xAB010000;       // 00 00 01 AB letto little-endian
    private const uint KeyFrameType = 1;
    private const uint DeltaFrameType = 9;
    private const uint SubKeyFrameType = 18;
    private const uint SubDeltaFrameType = 19;
    private const int MaxFrameSize = 16 * 1024 * 1024;   // oltre è un flusso desincronizzato

    private byte[] _buffer = new byte[512 * 1024];
    private int _start;
    private int _end;

    /// <summary>Byte scartati per riallinearsi dopo dati non riconosciuti (0 in un flusso sano).</summary>
    public long SkippedBytes { get; private set; }

    /// <summary>Accoda il payload di un pacchetto RTP (header ed estensione vengono tolti qui).</summary>
    public void PushRtpPacket(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 12 || (packet[0] >> 6) != 2) return;
        if ((packet[1] & 0x7F) != PayloadType) return;

        int offset = 12 + (packet[0] & 0x0F) * 4;
        if ((packet[0] & 0x10) != 0)
        {
            if (packet.Length < offset + 4) return;
            offset += 4 + BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset + 2, 2)) * 4;
        }
        int end = packet.Length;
        if ((packet[0] & 0x20) != 0 && end > offset) end -= packet[end - 1];
        if (end <= offset) return;

        Append(packet[offset..end]);
    }

    /// <summary>
    /// Estrae il prossimo fotogramma completo, se c'è. I record che non sono video
    /// (riempitivi, tipi sconosciuti) vengono saltati.
    /// </summary>
    public bool TryReadFrame(out AntsCombFrame frame)
    {
        while (_end - _start >= RecordHeaderSize)
        {
            var header = _buffer.AsSpan(_start, RecordHeaderSize);
            uint magic = BinaryPrimitives.ReadUInt32LittleEndian(header);

            if (magic == 0)
            {
                _start += RecordHeaderSize;      // riempitivo
                continue;
            }
            if (magic != FrameMagic)
            {
                Resync();
                continue;
            }

            uint type = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(header[20..]);
            if (length > MaxFrameSize)
            {
                _start += 4;                      // intestazione non credibile: cerca la prossima
                SkippedBytes += 4;
                Resync();
                continue;
            }
            if (_end - _start < RecordHeaderSize + (int)length)
                break;                            // fotogramma non ancora arrivato per intero

            int dataStart = _start + RecordHeaderSize;
            _start = dataStart + (int)length;
            bool isKey = type is KeyFrameType or SubKeyFrameType;
            if (!isKey && type is not (DeltaFrameType or SubDeltaFrameType))
                continue;                         // record non video: saltato con la sua lunghezza

            uint seconds = BinaryPrimitives.ReadUInt32LittleEndian(header[12..]);
            uint micros = BinaryPrimitives.ReadUInt32LittleEndian(header[16..]);
            var time = DateTime.UnixEpoch.AddSeconds(seconds).AddTicks(Math.Min(micros, 999_999u) * 10L);
            frame = new AntsCombFrame(
                isKey,
                BinaryPrimitives.ReadUInt32LittleEndian(header[8..]),
                DateTime.SpecifyKind(time, DateTimeKind.Unspecified),
                BinaryPrimitives.ReadUInt32LittleEndian(header[32..]),
                BinaryPrimitives.ReadUInt16LittleEndian(header[24..]),
                BinaryPrimitives.ReadUInt16LittleEndian(header[26..]),
                _buffer.AsSpan(dataStart, (int)length).ToArray());
            return true;
        }

        frame = default;
        return false;
    }

    private void Append(ReadOnlySpan<byte> data)
    {
        if (_end + data.Length > _buffer.Length)
        {
            int pending = _end - _start;
            if (pending + data.Length > _buffer.Length)
            {
                var bigger = new byte[Math.Max(_buffer.Length * 2, pending + data.Length)];
                Buffer.BlockCopy(_buffer, _start, bigger, 0, pending);
                _buffer = bigger;
            }
            else
            {
                Buffer.BlockCopy(_buffer, _start, _buffer, 0, pending);
            }
            _start = 0;
            _end = pending;
        }
        data.CopyTo(_buffer.AsSpan(_end));
        _end += data.Length;
    }

    /// <summary>Avanza fino alla prossima sequenza 00 00 01 AB (o tiene gli ultimi 3 byte).</summary>
    private void Resync()
    {
        ReadOnlySpan<byte> magic = [0x00, 0x00, 0x01, 0xAB];
        int found = _buffer.AsSpan(_start, _end - _start).IndexOf(magic);
        int skip = found >= 0 ? found : Math.Max(0, _end - _start - 3);
        if (skip == 0 && found != 0) skip = 1;
        SkippedBytes += skip;
        _start += skip;
    }
}
