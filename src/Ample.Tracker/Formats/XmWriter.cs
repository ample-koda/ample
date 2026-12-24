// After OpenMPT soundlib/Load_xm.cpp and XMTools.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Formats;

/// <summary>Writes an XM file, version 1.04, of a module that was made to fit one.</summary>
internal static class XmWriter
{
    /// <summary>The file, or nothing when it cannot be made: the reason is in the list then.</summary>
    internal static byte[] Write(TrackerModule m, int[] owned, FlavourRules rules, LossList losses, CancellationToken token)
    {
        ByteWriter w = new ByteWriter();
        TrackerSequence song = m.Sequences[0];
        w.Ascii("Extended Module: ");
        w.Spaced(m.Title, CodePage.Windows, 20);
        w.U8(0x1A);
        w.Ascii(WriterMark.XmMaker(m.Profile, rules.Extended).PadRight(20));
        w.U16(0x0104);
        w.U32(276);
        w.U16(song.Orders.Length);
        w.U16(song.Restart);
        w.U16(m.Channels.Length);
        w.U16(m.Patterns.Length);
        w.U16(m.Instruments.Length);
        w.U16((m.Profile.Pitch == PitchLaw.Ft2Linear ? 1 : 0) | (m.Profile.ExtendedFilterRange ? 0x1000 : 0));
        w.U16(song.Speed);
        w.U16(song.Tempo / 10000);
        foreach (ushort o in song.Orders) w.U8(o);
        w.Fill(256 - song.Orders.Length, 0);
        for (int p = 0; p < m.Patterns.Length; p++)
        {
            token.ThrowIfCancellationRequested();
            int start = w.Length;
            Pattern(w, m.Patterns[p]);
            if (w.Length - start - 9 <= 65535) continue;
            losses.Refuse($"Pattern {p} takes {w.Length - start - 9} bytes; an XM has at most 65,535 for one.", new TrackerPlace(Pattern: p));
            return [];
        }

        int first = 0;
        for (int i = 0; i < m.Instruments.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            Instrument(w, m, m.Instruments[i], first, owned[i]);
            first += owned[i];
        }

        if (rules.Extended)
        {
            if (m.Message.Length > 0)
            {
                byte[] message = TextCodec.EncodeMessage(m.Message, CodePage.Windows).Data;
                w.Ascii("text");
                w.U32(message.Length);
                w.Put(message);
            }

            // a file that says FastTracker 2 and has no macros gets silent ones when it is read (Load_xm.cpp 1058-1063 of OpenMPT), so they are written when they are used
            if (ExtensionWriter.HasMacros(m) || ProfileFit.HasMacroEffects(m))
            {
                w.Ascii("MIDI");
                w.U32(OpenMptChunks.MacroBytes);
                ExtensionWriter.Macros(w, m.Macros);
            }

            ExtensionWriter.Chunks(w, m, CodePage.Windows);
            ExtensionWriter.Instruments(w, m);
            ExtensionWriter.Song(w, m);
        }

        ExtensionWriter.Tail(w, m);
        return w.ToArray();
    }

    private static void Pattern(ByteWriter w, TrackerPattern p)
    {
        w.U32(9);
        w.U8(0);
        w.U16(p.Rows);
        int sizeAt = w.Length;
        w.U16(0);
        bool any = false;
        foreach (TrackerCell c in p.Cells) any |= c.Note != 0 || c.Instrument != 0 || c.VolumeCommand != VolumeCommand.None || c.Effect != TrackerEffect.None || c.Param != 0;
        if (!any) return;
        int start = w.Length;
        foreach (TrackerCell c in p.Cells) Cell(w, CellBytes.Of(TrackerFormat.Xm, c));
        w.U16At(sizeAt, (w.Length - start) & 0xFFFF);
    }

    private static void Cell(ByteWriter w, RawCell c)
    {
        int mask = (c.Note != 0 ? 1 : 0) | (c.Instrument != 0 ? 2 : 0) | (c.Volume != 0 ? 4 : 0) | (c.Command != 0 ? 8 : 0) | (c.Param != 0 ? 16 : 0);
        if (mask != 31) w.U8(mask | 128);
        if ((mask & 1) != 0) w.U8(c.Note);
        if ((mask & 2) != 0) w.U8(c.Instrument);
        if ((mask & 4) != 0) w.U8(c.Volume);
        if ((mask & 8) != 0) w.U8(c.Command);
        if ((mask & 16) != 0) w.U8(c.Param);
    }

    private static void Instrument(ByteWriter w, TrackerModule m, TrackerInstrument i, int first, int count)
    {
        w.U32(count == 0 ? 33 : 263);
        w.Field(i.Name, CodePage.Windows, 22);
        w.U8(i.XmTypeByte);
        w.U16(count);
        w.U32(40);
        if (count == 0) return;
        for (int k = 12; k < 108; k++)
        {
            int sample = i.Map[k].Sample - first - 1;
            w.U8(sample >= 0 && sample < count ? sample : count);
        }

        Points(w, i.VolumeEnvelope, 0);
        Points(w, i.PanEnvelope, 32);
        w.U8(i.VolumeEnvelope.Points.Length);
        w.U8(i.PanEnvelope.Points.Length);
        Marks(w, i.VolumeEnvelope);
        Marks(w, i.PanEnvelope);
        w.U8(Type(i.VolumeEnvelope));
        w.U8(Type(i.PanEnvelope));
        AutoVibrato v = m.Samples[first].Vibrato;
        w.U8(WaveOf(v.Wave));
        w.U8(v.Sweep);
        w.U8(v.Depth);
        w.U8(v.Speed);
        w.U16(i.Fadeout);
        w.U8(i.MidiChannel != 0 ? 1 : 0);
        w.U8(i.MidiChannel != 0 ? Math.Min((int)i.MidiChannel, 16) - 1 : 0);
        w.U16(Math.Max(i.MidiProgram - 1, 0));
        w.U16(i.PitchWheelDepth & 0xFFFF);
        w.Fill(16, 0);
        for (int s = first; s < first + count; s++) Head(w, m.Samples[s]);
        for (int s = first; s < first + count; s++)
        {
            TrackerSample one = m.Samples[s];
            if (one.Frames > 0) w.Put(SampleCoding.Write(one.Data.Span, one.Frames, one.Channels, one.Encoding == SampleEncoding.Pcm16, new SampleSource(SampleStorage.Delta)));
        }
    }

    private static void Points(ByteWriter w, TrackerEnvelope e, int middle)
    {
        for (int i = 0; i < 12; i++)
        {
            w.U16(i < e.Points.Length ? e.Points[i].Tick : 0);
            w.U16(i < e.Points.Length ? e.Points[i].Value + middle : 0);
        }
    }

    private static void Marks(ByteWriter w, TrackerEnvelope e)
    {
        w.U8(e.Sustain is null ? 0 : e.Sustain.Value.Start);
        w.U8(e.Loop is null ? 0 : e.Loop.Value.Start);
        w.U8(e.Loop is null ? 0 : e.Loop.Value.End);
    }

    private static int Type(TrackerEnvelope e) => (e.On ? 1 : 0) | (e.Sustain is null ? 0 : 2) | (e.Loop is null ? 0 : 4);

    private static int WaveOf(VibratoWave wave) => wave switch
    {
        VibratoWave.Square => 1,
        VibratoWave.RampUp => 2,
        VibratoWave.RampDown => 3,
        VibratoWave.Random => 4,
        _ => 0,
    };

    private static void Head(ByteWriter w, TrackerSample s)
    {
        int unit = s.Channels * (s.Encoding == SampleEncoding.Pcm16 ? 2 : 1), loop = s.Loop is null ? 0 : s.Loop.Value.Kind == LoopKind.PingPong ? 2 : 1;
        w.U32((long)s.Frames * unit);
        w.U32(s.Loop is null ? 0 : (long)s.Loop.Value.Start * unit);
        w.U32(s.Loop is null ? 0 : (long)(s.Loop.Value.End - s.Loop.Value.Start) * unit);
        w.U8(s.Volume);
        w.U8(s.Finetune & 255);
        w.U8(loop | (s.Encoding == SampleEncoding.Pcm16 ? 16 : 0) | (s.Channels == 2 ? 32 : 0));
        w.U8(s.Pan ?? 128);
        w.U8(s.RelativeNote & 255);
        // Spaces and the length of the name, as FastTracker 2 has them: with other bytes a reader takes the file for one of another program.
        int length = w.Length;
        w.U8(0);
        w.U8At(length, w.Spaced(s.Name, CodePage.Windows, 22));
    }
}
