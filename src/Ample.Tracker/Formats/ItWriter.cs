// After OpenMPT soundlib/Load_it.cpp and ITTools.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Formats;

/// <summary>Writes an IT or MPTM file of a module that was made to fit one.</summary>
internal static class ItWriter
{
    /// <summary>The most orders in the head of the file; an MPTM has the longer lists in its container.</summary>
    private const int MostOrders = 256;

    /// <summary>The file, or nothing when it cannot be made: the reason is in the list then.</summary>
    internal static byte[] Write(TrackerModule m, FlavourRules rules, LossList losses, CancellationToken token)
    {
        ByteWriter w = new ByteWriter();
        bool mptm = rules.Format == TrackerFormat.Mptm, macros = ExtensionWriter.HasMacros(m), high = NeedsHigh(m);
        int orders = Math.Min(m.Sequences[0].Orders.Length, MostOrders - 1) + 1;
        CodePage page = FitText.PageOf(rules, m.Profile);
        byte[] message = m.Message.Length == 0 ? [] : TextCodec.EncodeMessage(m.Message, page).Data;
        Head(w, m, rules, orders, message.Length, macros);
        Strips(w, m);
        for (int i = 0; i < orders - 1; i++) w.U8(OrderOf(m.Sequences[0].Orders[i]));
        w.U8(255);
        int instrumentsAt = w.Length, samplesAt = instrumentsAt + m.Instruments.Length * 4, patternsAt = samplesAt + m.Samples.Length * 4;
        w.Fill((m.Instruments.Length + m.Samples.Length + m.Patterns.Length) * 4, 0);
        if (m.EditHistory.Length > 0) History(w, m);
        if (macros) ExtensionWriter.Macros(w, m.Macros);
        if (rules.Extended) ExtensionWriter.Chunks(w, m, page);
        for (int i = 0; i < m.Instruments.Length; i++)
        {
            w.U32At(instrumentsAt + i * 4, w.Length);
            Instrument(w, m.Instruments[i], page, high);
        }

        int heads = w.Length;
        for (int i = 0; i < m.Samples.Length; i++)
        {
            w.U32At(samplesAt + i * 4, w.Length);
            Sample(w, m.Samples[i], page);
        }

        if (message.Length > 0)
        {
            w.U32At(0x38, w.Length);
            w.Put(message);
        }

        for (int p = 0; p < m.Patterns.Length; p++)
        {
            token.ThrowIfCancellationRequested();
            if (!m.Patterns[p].Exists) continue;
            int start = w.Length;
            w.U32At(patternsAt + p * 4, start);
            Pattern(w, m.Patterns[p], rules.Format);
            if (w.Length - start - 8 <= 65535)
            {
                w.U16At(start, w.Length - start - 8);
                continue;
            }

            losses.Refuse($"Pattern {p} takes {w.Length - start - 8} bytes; this format has at most 65,535 for one.", new TrackerPlace(Pattern: p));
            return [];
        }

        for (int i = 0; i < m.Samples.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            if (!HasData(m.Samples[i])) continue;
            w.U32At(heads + i * 80 + 0x48, w.Length);
            Data(w, m.Samples[i], token);
        }

        if (rules.Extended)
        {
            ExtensionWriter.Instruments(w, m);
            ExtensionWriter.Song(w, m);
        }

        if (mptm) ContainerWriter.Write(w, m);
        else ExtensionWriter.Tail(w, m);
        return w.ToArray();
    }

    private static int OrderOf(ushort order) => order == TrackerSequence.Skip ? 254 : order == TrackerSequence.End ? 255 : Math.Min((int)order, 253);

    // A map of keys to samples with a number over 255 has a second byte for each key.
    private static bool NeedsHigh(TrackerModule m)
    {
        foreach (TrackerInstrument i in m.Instruments)
        {
            foreach (NoteMapEntry e in i.Map)
            {
                if (e.Sample > 255) return true;
            }
        }

        return false;
    }

    private static void Head(ByteWriter w, TrackerModule m, FlavourRules rules, int orders, int message, bool macros)
    {
        TrackerProfile p = m.Profile;
        TrackerSequence song = m.Sequences[0];
        bool mptm = rules.Format == TrackerFormat.Mptm;
        w.Ascii(mptm ? "tpm." : "IMPM");
        w.Field(m.Title, FitText.PageOf(rules, m.Profile), 26);
        w.U8(Math.Min(p.RowsPerBeat, 255));
        w.U8(Math.Min(p.RowsPerMeasure, 255));
        w.U16(orders);
        w.U16(m.Instruments.Length);
        w.U16(m.Samples.Length);
        w.U16(m.Patterns.Length);
        w.U16(mptm ? 0x0891 : rules.Flavour == "it215" ? 0x0215 : 0x0214);
        w.U16(mptm ? 0x0888 : rules.Flavour == "it215" ? 0x0215 : 0x0214);
        int flags = (p.Stereo ? 1 : 0) | (p.InstrumentMode ? 4 : 0) | (p.Pitch == PitchLaw.ItLinear ? 8 : 0) | (p.OldEffects ? 16 : 0) | (p.CompatibleGxx ? 32 : 0);
        w.U16(flags | (macros ? 0x80 : 0) | (p.ExtendedFilterRange ? 0x1000 : 0));
        w.U16((message > 0 ? 1 : 0) | (m.EditHistory.Length > 0 ? 2 : 0) | 4 | (macros ? 8 : 0));
        w.U8(p.GlobalVolume / 2);
        w.U8(Math.Clamp(p.SamplePreAmp, 0, 128));
        w.U8(song.Speed);
        w.U8(Math.Clamp(song.Tempo / 10000, 31, 255));
        w.U8(Math.Clamp(p.PanSeparation, 0, 128));
        w.U8(p.PitchWheelDepth & 255);
        w.U16(message);
        w.U32(0);
        TrackerExtra? kept = WriterMark.Kept(m);
        if (kept is null)
        {
            w.Ascii(WriterMark.It);
            w.U8(WriterMark.Digit(p.Name));
        }
        else
        {
            w.Put(kept.Data.ToArray());
        }
    }

    /// <summary>The pan byte of a channel.</summary>
    internal static int PanOf(TrackerChannel c) => (c.Muted ? 128 : 0) | (c.Surround ? 100 : c.Pan / 4);

    // The channels that the song does not have are off, and unlike the last one that it has: that is how a reader counts them.
    private static void Strips(ByteWriter w, TrackerModule m)
    {
        int count = Math.Min(m.Channels.Length, 64);
        int spare = PanOf(m.Channels[count - 1]) == 0xA0 && m.Channels[count - 1].Volume == 64 ? 0 : 64;
        for (int c = 0; c < 64; c++) w.U8(c < count ? PanOf(m.Channels[c]) : 0xA0);
        for (int c = 0; c < 64; c++) w.U8(c < count ? m.Channels[c].Volume : spare);
    }

    private static void History(ByteWriter w, TrackerModule m)
    {
        w.U16(m.EditHistory.Length);
        foreach (string line in m.EditHistory)
        {
            List<long> n = ItHistory.Numbers(line);
            w.U16((int)n[0]);
            w.U16((int)n[1]);
            w.U32(n[2]);
        }
    }

    private static void Instrument(ByteWriter w, TrackerInstrument i, CodePage page, bool high)
    {
        w.Ascii("IMPI");
        w.Field(i.FileName, page, 12);
        w.U8(0);
        w.U8((int)i.Nna);
        w.U8((int)i.Dct);
        w.U8((int)i.Dca);
        w.U16(i.Fadeout / 32);
        w.U8(i.PitchPanSeparation & 255);
        w.U8(i.PitchPanCenter - 1);
        w.U8(i.GlobalVolume);
        w.U8(i.Pan is null ? 0xA0 : i.Pan.Value / 4);
        w.U8(i.RandomVolume);
        w.U8(i.RandomPan);
        // not 0x0214: under that number a reader looks for the MIDI program and bank as ModPlug Tracker 1.09 wrote them
        w.U16(0x0215);
        w.U16(Samples(i));
        w.Field(i.Name, page, 26);
        w.U8(i.Cutoff is null ? 0 : 128 | i.Cutoff.Value);
        w.U8(i.Resonance is null ? 0 : 128 | i.Resonance.Value);
        w.U8(i.Plugin > 0 && i.Plugin < 128 ? 128 | i.Plugin : i.MidiChannel);
        // as OpenMPT writes them since 1.17: one less than the number, 7 bits a byte, 255 for none
        w.U8(i.MidiProgram > 0 ? i.MidiProgram - 1 : 255);
        w.U8(i.MidiBank > 0 ? (i.MidiBank - 1) & 127 : 255);
        w.U8(i.MidiBank > 0 ? Math.Min((i.MidiBank - 1) >> 7, 255) : 255);
        foreach (NoteMapEntry e in i.Map)
        {
            w.U8(e.Note - 1);
            w.U8(e.Sample & 255);
        }

        Envelope(w, i.VolumeEnvelope);
        Envelope(w, i.PanEnvelope);
        Envelope(w, i.PitchEnvelope);
        if (!high)
        {
            w.U32(0);
            return;
        }

        w.Ascii("XTPM");
        foreach (NoteMapEntry e in i.Map) w.U8(e.Sample >> 8);
    }

    // How many samples an instrument plays, which only other programs look at.
    private static int Samples(TrackerInstrument i)
    {
        List<int> found = [];
        foreach (NoteMapEntry e in i.Map)
        {
            if (e.Sample > 0 && found.IndexOf(e.Sample) < 0) found.Add(e.Sample);
        }

        return Math.Min(found.Count, 255);
    }

    private static void Envelope(ByteWriter w, TrackerEnvelope e)
    {
        w.U8((e.On ? 1 : 0) | (e.Loop is null ? 0 : 2) | (e.Sustain is null ? 0 : 4) | (e.Carry ? 8 : 0) | (e.IsFilter ? 0x80 : 0));
        w.U8(Math.Min(e.Points.Length, 25));
        w.U8(e.Loop is null ? 0 : e.Loop.Value.Start);
        w.U8(e.Loop is null ? 0 : e.Loop.Value.End);
        w.U8(e.Sustain is null ? 0 : e.Sustain.Value.Start);
        w.U8(e.Sustain is null ? 0 : e.Sustain.Value.End);
        for (int p = 0; p < 25; p++)
        {
            w.U8(p < e.Points.Length ? e.Points[p].Value & 255 : 0);
            w.U16(p < e.Points.Length ? e.Points[p].Tick : 0);
        }

        w.U8(0);
    }

    private static bool HasData(TrackerSample s) => s.Frames > 0 || s.Opl is not null || s.ExternalPath is not null;

    private static void Sample(ByteWriter w, TrackerSample s, CodePage page)
    {
        bool packed = s.Source.Storage is SampleStorage.It214 or SampleStorage.It215, wide = s.Encoding == SampleEncoding.Pcm16;
        int form = (HasData(s) ? 1 : 0) | (wide ? 2 : 0) | (s.Channels == 2 ? 4 : 0) | (packed && s.Frames > 0 ? 8 : 0);
        if (s.Loop is not null) form |= s.Loop.Value.Kind == LoopKind.PingPong ? 16 | 64 : 16;
        if (s.Sustain is not null) form |= s.Sustain.Value.Kind == LoopKind.PingPong ? 32 | 128 : 32;
        w.Ascii("IMPS");
        w.Field(s.FileName, page, 12);
        w.U8(0);
        w.U8(s.GlobalVolume);
        w.U8(form);
        w.U8(s.Volume);
        w.Field(s.Name, page, 26);
        w.U8(Conversion(s, packed));
        w.U8(s.Pan is null ? 32 : 128 | (s.Pan.Value / 4));
        w.U32(s.Opl is not null ? 12 : s.Frames);
        w.U32(s.Loop is null ? 0 : s.Loop.Value.Start);
        w.U32(s.Loop is null ? 0 : s.Loop.Value.End);
        w.U32(s.C5Rate);
        w.U32(s.Sustain is null ? 0 : s.Sustain.Value.Start);
        w.U32(s.Sustain is null ? 0 : s.Sustain.Value.End);
        w.U32(0);
        w.U8(s.Vibrato.Speed);
        w.U8(s.Vibrato.Depth);
        w.U8(s.Vibrato.Sweep);
        w.U8(WaveOf(s.Vibrato.Wave));
    }

    // How the numbers of a sample are stored: 1 with a sign, 2 the high byte first, 4 as differences, or a kind of its own.
    private static int Conversion(TrackerSample s, bool packed)
    {
        if (s.Opl is not null) return 0x40;
        if (s.ExternalPath is not null) return 0x80;
        if (packed) return s.Source.Storage == SampleStorage.It215 ? 5 : 1;
        return (s.Source.Unsigned ? 0 : 1) | (s.Source.BigEndian ? 2 : 0) | (s.Source.Storage == SampleStorage.Delta ? 4 : 0);
    }

    private static int WaveOf(VibratoWave wave) => wave switch
    {
        VibratoWave.RampDown => 1,
        VibratoWave.Square => 2,
        VibratoWave.Random => 3,
        _ => 0,
    };

    private static void Data(ByteWriter w, TrackerSample s, CancellationToken token)
    {
        if (s.Opl is not null)
        {
            foreach (byte v in s.Opl.Bytes) w.U8(v);
            return;
        }

        if (s.ExternalPath is not null)
        {
            byte[] path = TextCodec.Utf8Bytes(s.ExternalPath);
            for (int shift = 28; shift > 0; shift -= 7)
            {
                if (path.Length >> shift != 0) w.U8(((path.Length >> shift) & 127) | 128);
            }

            w.U8(path.Length & 127);
            w.Put(path);
            return;
        }

        bool wide = s.Encoding == SampleEncoding.Pcm16;
        if (s.Source.Storage is not (SampleStorage.It214 or SampleStorage.It215))
        {
            w.Put(SampleCoding.Write(s.Data.Span, s.Frames, s.Channels, wide, s.Source));
            return;
        }

        for (int c = 0; c < s.Channels; c++) w.Put(ItCompression.Pack(s.Data.Span, c, s.Channels, s.Frames, wide, s.Source.Storage == SampleStorage.It215, token));
    }

    // A cell says which of its four parts are new and which are the ones of the last time in that channel.
    private static void Pattern(ByteWriter w, TrackerPattern p, TrackerFormat format)
    {
        w.U16(0);
        w.U16(p.Rows);
        w.U32(0);
        int[] masks = new int[128], notes = new int[128], instruments = new int[128], volumes = new int[128], commands = new int[128];
        Array.Fill(notes, -1);
        Array.Fill(instruments, -1);
        Array.Fill(volumes, -1);
        Array.Fill(commands, -1);
        for (int row = 0; row < p.Rows; row++)
        {
            for (int c = 0; c < p.Channels; c++)
            {
                RawCell cell = CellBytes.Of(format, p.Cells[row * p.Channels + c]);
                int mask = 0, command = cell.Command * 256 + cell.Param;
                if (cell.Note >= 0) mask |= cell.Note == notes[c] ? 0x10 : 1;
                if (cell.Instrument != 0) mask |= cell.Instrument == instruments[c] ? 0x20 : 2;
                if (cell.Volume != 255) mask |= cell.Volume == volumes[c] ? 0x40 : 4;
                if (command != 0) mask |= command == commands[c] ? 0x80 : 8;
                if (mask == 0) continue;
                bool fresh = mask != masks[c] || c == 127;
                w.U8(fresh ? (c + 1) | 128 : c + 1);
                if (fresh) w.U8(mask);
                masks[c] = mask;
                if ((mask & 1) != 0) w.U8(cell.Note);
                if ((mask & 2) != 0) w.U8(cell.Instrument);
                if ((mask & 4) != 0) w.U8(cell.Volume);
                if ((mask & 8) != 0) w.U16(command / 256 + cell.Param * 256);
                if (cell.Note >= 0) notes[c] = cell.Note;
                if (cell.Instrument != 0) instruments[c] = cell.Instrument;
                if (cell.Volume != 255) volumes[c] = cell.Volume;
                if (command != 0) commands[c] = command;
            }

            w.U8(0);
        }
    }
}
