namespace CamelotView.UiTests.Fakes;

/// <summary>
/// Codificatore H.264 minimo, scritto a mano: profilo Baseline, fotogrammi IDR fatti solo di
/// macroblocchi I_PCM (i campioni viaggiano così come sono, senza compressione) e fotogrammi P
/// in cui tutti i macroblocchi sono «saltati» (copia del precedente). Nessun file di dati,
/// nessuna libreria: l'uscita dipende solo da canale, numero di fotogramma e dimensioni, quindi
/// è sempre la stessa e un decodificatore deve restituire esattamente i campioni scritti.
///
/// Il disegno: sfondo del colore del canale; riga di macroblocchi 0 = numero del fotogramma
/// in 16 bit (bianco = 1, nero = 0), riga 1 = tanti macroblocchi bianchi quanto il canale;
/// sotto, una barra verticale chiara che si sposta di 8 pixel a fotogramma.
/// </summary>
public sealed class H264Synth
{
    public int Width { get; }
    public int Height { get; }
    public int Fps { get; }
    public int Channel { get; }
    public int MbWidth { get; }
    public int MbHeight { get; }

    public byte[] Sps { get; }
    public byte[] Pps { get; }

    public H264Synth(int width, int height, int fps, int channel)
    {
        if (width < 256 || width % 2 != 0 || height < 64 || height % 2 != 0)
            throw new ArgumentException("larghezza >= 256 e altezza >= 64, entrambe pari");
        Width = width; Height = height; Fps = fps; Channel = channel;
        MbWidth = (width + 15) / 16;
        MbHeight = (height + 15) / 16;
        Sps = Nal(3, 7, BuildSps());
        Pps = Nal(3, 8, BuildPps());
    }

    // ---------------------------------------------------------------- disegno

    public const int BarWidth = 16;

    /// <summary>Piani Y, U, V (4:2:0) del fotogramma, alla dimensione in macroblocchi.</summary>
    public (byte[] Y, byte[] U, byte[] V) Draw(int frameIndex)
    {
        // I fotogrammi predetti ridisegnano l'ultimo fotogramma chiave: l'ultimo disegno si tiene
        // (la riproduzione veloce ne produce centinaia al secondo)
        var cached = _lastDraw;
        if (cached != null && cached.Value.Index == frameIndex) return cached.Value.Planes;
        var planes = DrawPlanes(frameIndex);
        _lastDraw = (frameIndex, planes);
        return planes;
    }

    private (int Index, (byte[] Y, byte[] U, byte[] V) Planes)? _lastDraw;

    private (byte[] Y, byte[] U, byte[] V) DrawPlanes(int frameIndex)
    {
        int pw = MbWidth * 16, ph = MbHeight * 16;
        var y = new byte[pw * ph];
        var u = new byte[pw / 2 * ph / 2];
        var v = new byte[pw / 2 * ph / 2];
        var (bgY, bgU, bgV) = Background(Channel);
        int barX = frameIndex * 8 % Math.Max(16, Width - BarWidth);
        int bits = frameIndex & 0xFFFF;

        for (int row = 0; row < ph; row++)
            for (int col = 0; col < pw; col++)
                y[row * pw + col] = Luma(row, col, bits, barX, bgY);

        for (int row = 0; row < ph / 2; row++)
            for (int col = 0; col < pw / 2; col++)
            {
                int lumaRow = row * 2, lumaCol = col * 2;
                bool neutral = lumaRow < 32 || (lumaCol >= barX && lumaCol < barX + BarWidth);
                u[row * (pw / 2) + col] = neutral ? (byte)128 : bgU;
                v[row * (pw / 2) + col] = neutral ? (byte)128 : bgV;
            }
        return (y, u, v);
    }

    /// <summary>Luminanza di un pixel: riga 0 = numero del fotogramma, riga 1 = canale, sotto la barra mobile.</summary>
    private byte Luma(int row, int col, int bits, int barX, byte background)
    {
        int mbx = col / 16, mby = row / 16;
        if (mby == 0) return mbx < 16 && ((bits >> (15 - mbx)) & 1) == 1 ? (byte)235 : (byte)16;
        if (mby == 1) return mbx < Channel ? (byte)235 : background;
        return col >= barX && col < barX + BarWidth ? (byte)210 : background;
    }

    /// <summary>Colore di sfondo del canale (Y, U, V), sempre fra 16 e 235.</summary>
    public static (byte Y, byte U, byte V) Background(int channel) => (channel % 6) switch
    {
        1 => (82, 90, 240),    // rosso
        2 => (145, 54, 34),    // verde
        3 => (41, 240, 110),   // blu
        4 => (170, 166, 16),   // ciano
        5 => (106, 202, 222),  // magenta
        _ => (128, 100, 140),
    };

    // ---------------------------------------------------------------- fotogrammi

    /// <summary>Le unità NAL di un fotogramma IDR, con SPS e PPS davanti.</summary>
    public List<byte[]> IdrFrame(int frameIndex, int idrPicId)
    {
        var (py, pu, pv) = Draw(frameIndex);
        int pw = MbWidth * 16;
        var w = new BitWriter(MbWidth * MbHeight * 390 + 64);
        w.Ue(0);            // first_mb_in_slice
        w.Ue(7);            // slice_type: I (tutte le slice del fotogramma)
        w.Ue(0);            // pic_parameter_set_id
        w.Bits(0, 4);       // frame_num
        w.Ue(idrPicId & 1); // idr_pic_id: due IDR consecutivi devono differire
        w.Bit(0);           // no_output_of_prior_pics_flag
        w.Bit(0);           // long_term_reference_flag
        w.Se(0);            // slice_qp_delta
        w.Ue(1);            // disable_deblocking_filter_idc: filtro spento
        for (int mby = 0; mby < MbHeight; mby++)
            for (int mbx = 0; mbx < MbWidth; mbx++)
            {
                w.Ue(25);   // mb_type = I_PCM
                w.AlignZero();
                for (int r = 0; r < 16; r++)
                    w.Bytes(py, (mby * 16 + r) * pw + mbx * 16, 16);
                for (int r = 0; r < 8; r++)
                    w.Bytes(pu, (mby * 8 + r) * (pw / 2) + mbx * 8, 8);
                for (int r = 0; r < 8; r++)
                    w.Bytes(pv, (mby * 8 + r) * (pw / 2) + mbx * 8, 8);
            }
        w.Trailing();
        return [Sps, Pps, Nal(3, 5, w.ToArray())];
    }

    /// <summary>Un fotogramma P con tutti i macroblocchi saltati: ripete il precedente.</summary>
    public List<byte[]> SkipFrame(int frameNum)
    {
        var w = new BitWriter(32);
        w.Ue(0);                 // first_mb_in_slice
        w.Ue(5);                 // slice_type: P
        w.Ue(0);                 // pic_parameter_set_id
        w.Bits(frameNum & 15, 4);
        w.Bit(0);                // num_ref_idx_active_override_flag
        w.Bit(0);                // ref_pic_list_modification_flag_l0
        w.Bit(0);                // adaptive_ref_pic_marking_mode_flag
        w.Se(0);                 // slice_qp_delta
        w.Ue(1);                 // disable_deblocking_filter_idc
        w.Ue(MbWidth * MbHeight); // mb_skip_run: tutti
        w.Trailing();
        return [Nal(2, 1, w.ToArray())];
    }

    /// <summary>
    /// Un fotogramma P che ritrasmette in I_PCM una riga di macroblocchi con lo stesso contenuto
    /// dell'ultimo IDR (<paramref name="contentIndex"/>) e salta tutti gli altri: l'immagine non
    /// cambia, ma i byte si distribuiscono su tutti i fotogrammi come in un flusso vero, invece di
    /// stare tutti nell'IDR (i contatori al secondo della «Prova prestazioni» altrimenti vedono
    /// secondi quasi vuoti).
    /// </summary>
    public List<byte[]> RefreshFrame(int frameNum, int contentIndex, int row)
    {
        row %= MbHeight;
        var (py, pu, pv) = Draw(contentIndex);
        int pw = MbWidth * 16;
        var w = new BitWriter(MbWidth * 390 + 64);
        w.Ue(0); w.Ue(5); w.Ue(0);
        w.Bits(frameNum & 15, 4);
        w.Bit(0); w.Bit(0); w.Bit(0);
        w.Se(0);
        w.Ue(1);
        w.Ue(row * MbWidth);                 // mb_skip_run fino alla riga
        for (int mbx = 0; mbx < MbWidth; mbx++)
        {
            if (mbx > 0) w.Ue(0);            // mb_skip_run fra due macroblocchi codificati
            w.Ue(30);                        // mb_type in una slice P: 5 + 25 = I_PCM
            w.AlignZero();
            for (int r = 0; r < 16; r++) w.Bytes(py, (row * 16 + r) * pw + mbx * 16, 16);
            for (int r = 0; r < 8; r++) w.Bytes(pu, (row * 8 + r) * (pw / 2) + mbx * 8, 8);
            for (int r = 0; r < 8; r++) w.Bytes(pv, (row * 8 + r) * (pw / 2) + mbx * 8, 8);
        }
        int rest = (MbHeight - row - 1) * MbWidth;
        if (rest > 0) w.Ue(rest);
        w.Trailing();
        return [Nal(2, 1, w.ToArray())];
    }

    // ---------------------------------------------------------------- parametri

    private byte[] BuildSps()
    {
        var w = new BitWriter(64);
        w.Bits(66, 8);      // profile_idc: Baseline
        w.Bits(0xC0, 8);    // constraint_set0 e set1 (Constrained Baseline)
        w.Bits(40, 8);      // level_idc 4.0: basta fino a 1920x1088
        w.Ue(0);            // seq_parameter_set_id
        w.Ue(0);            // log2_max_frame_num_minus4: frame_num su 4 bit
        w.Ue(2);            // pic_order_cnt_type 2: ordine = ordine di decodifica
        w.Ue(1);            // max_num_ref_frames
        w.Bit(0);           // gaps_in_frame_num_value_allowed_flag
        w.Ue(MbWidth - 1);
        w.Ue(MbHeight - 1);
        w.Bit(1);           // frame_mbs_only_flag
        w.Bit(1);           // direct_8x8_inference_flag
        int cropRight = (MbWidth * 16 - Width) / 2, cropBottom = (MbHeight * 16 - Height) / 2;
        if (cropRight > 0 || cropBottom > 0)
        {
            w.Bit(1); w.Ue(0); w.Ue(cropRight); w.Ue(0); w.Ue(cropBottom);
        }
        else w.Bit(0);
        w.Bit(1);           // vui_parameters_present_flag
        w.Bit(0); w.Bit(0); w.Bit(0); w.Bit(0); // aspect ratio, overscan, video signal, chroma loc
        w.Bit(1);           // timing_info_present_flag
        w.Bits(1, 32);      // num_units_in_tick
        w.Bits((uint)(2 * Fps), 32); // time_scale
        w.Bit(1);           // fixed_frame_rate_flag
        w.Bit(0); w.Bit(0); // nal/vcl hrd
        w.Bit(0);           // pic_struct_present_flag
        w.Bit(1);           // bitstream_restriction_flag: niente riordino, uscita immediata
        w.Bit(1);           // motion_vectors_over_pic_boundaries_flag
        w.Ue(0); w.Ue(0);   // max_bytes_per_pic_denom, max_bits_per_mb_denom
        w.Ue(16); w.Ue(16); // log2_max_mv_length_horizontal/vertical
        w.Ue(0);            // max_num_reorder_frames
        w.Ue(1);            // max_dec_frame_buffering
        w.Trailing();
        return w.ToArray();
    }

    private static byte[] BuildPps()
    {
        var w = new BitWriter(16);
        w.Ue(0);    // pic_parameter_set_id
        w.Ue(0);    // seq_parameter_set_id
        w.Bit(0);   // entropy_coding_mode_flag: CAVLC
        w.Bit(0);   // bottom_field_pic_order_in_frame_present_flag
        w.Ue(0);    // num_slice_groups_minus1
        w.Ue(0);    // num_ref_idx_l0_default_active_minus1
        w.Ue(0);    // num_ref_idx_l1_default_active_minus1
        w.Bit(0);   // weighted_pred_flag
        w.Bits(0, 2); // weighted_bipred_idc
        w.Se(0);    // pic_init_qp_minus26
        w.Se(0);    // pic_init_qs_minus26
        w.Se(0);    // chroma_qp_index_offset
        w.Bit(1);   // deblocking_filter_control_present_flag
        w.Bit(0);   // constrained_intra_pred_flag
        w.Bit(0);   // redundant_pic_cnt_present_flag
        w.Trailing();
        return w.ToArray();
    }

    /// <summary>Intestazione NAL e byte di prevenzione dell'emulazione (00 00 0x -> 00 00 03 0x).</summary>
    private static byte[] Nal(int refIdc, int type, byte[] rbsp)
    {
        var o = new List<byte>(rbsp.Length + rbsp.Length / 64 + 8) { (byte)((refIdc << 5) | type) };
        int zeros = 0;
        foreach (var b in rbsp)
        {
            if (zeros >= 2 && b <= 3) { o.Add(3); zeros = 0; }
            o.Add(b);
            zeros = b == 0 ? zeros + 1 : 0;
        }
        return [.. o];
    }

    private sealed class BitWriter(int capacity)
    {
        private readonly List<byte> _bytes = new(capacity);
        private int _cur, _n;

        public void Bit(int b) { _cur = (_cur << 1) | (b & 1); if (++_n == 8) { _bytes.Add((byte)_cur); _cur = 0; _n = 0; } }
        public void Bits(uint v, int count) { for (int i = count - 1; i >= 0; i--) Bit((int)(v >> i) & 1); }
        public void Bits(int v, int count) => Bits((uint)v, count);
        public void Ue(int v)
        {
            uint x = (uint)v + 1;
            int len = 32 - System.Numerics.BitOperations.LeadingZeroCount(x);
            Bits(0, len - 1);
            Bits(x, len);
        }
        public void Se(int v) => Ue(v > 0 ? 2 * v - 1 : -2 * v);
        public void AlignZero() { while (_n != 0) Bit(0); }
        public void Bytes(byte[] src, int offset, int count)
        {
            if (_n != 0) throw new InvalidOperationException("non allineato");
            for (int i = 0; i < count; i++) _bytes.Add(src[offset + i]);
        }
        public void Trailing() { Bit(1); AlignZero(); }
        public byte[] ToArray() => [.. _bytes];
    }
}
