// After OpenMPT soundlib/Load_s3m.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Formats;

/// <summary>Writes an S3M file of a module that was made to fit one.</summary>
internal static class S3mWriter
{
    /// <summary>The file, or nothing when it cannot be made: the reason is in the list then.</summary>
    internal static byte[] Write(TrackerModule m, LossList losses, CancellationToken token)
    {
        ByteWriter w = new ByteWriter();
        TrackerSequence song = m.Sequences[0];
        int orders = Math.Max(2, song.Orders.Length + song.Orders.Length % 2);
        Head(w, m, song, orders);
        foreach (ushort o in song.Orders) w.U8(o == TrackerSequence.Skip ? 254 : o == TrackerSequence.End ? 255 : o);
        w.Fill(orders - song.Orders.Length, 255);
        int samplesAt = w.Length, patternsAt = samplesAt + m.Samples.Length * 2;
        w.Fill((m.Samples.Length + m.Patterns.Length) * 2, 0);
        for (int c = 0; c < 32; c++) w.U8(c < m.Channels.Length ? Pan(m.Channels[c], m.Profile.Stereo) : 0);
        w.Align(16);
        int[] heads = new int[m.Samples.Length];
        for (int i = 0; i < heads.Length; i++)
        {
            heads[i] = w.Length;
            w.U16At(samplesAt + i * 2, w.Length / 16);
            Sample(w, m.Samples[i], m.Samples[i].Frames > 0 ? CardAddress(m.Profile.Name, i) : 0);
        }

        for (int p = 0; p < m.Patterns.Length; p++)
        {
            token.ThrowIfCancellationRequested();
            w.Align(16);
            if (w.Length >= 1 << 20)
            {
                losses.Refuse("The heads and the patterns take more than the 1,048,576 bytes that an S3M can point at.", new TrackerPlace(Pattern: p));
                return [];
            }

            w.U16At(patternsAt + p * 2, w.Length / 16);
            Pattern(w, m.Patterns[p]);
        }

        for (int i = 0; i < heads.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            TrackerSample s = m.Samples[i];
            if (s.Frames == 0) continue;
            w.Align(16);
            int place = w.Length / 16;
            if (place >= 1 << 24)
            {
                losses.Refuse("The samples take more than the 268,435,456 bytes that an S3M can point at.", new TrackerPlace(Field: $"sample {i + 1}"));
                return [];
            }

            w.U8At(heads[i] + 0x0D, place >> 16);
            w.U16At(heads[i] + 0x0E, place & 0xFFFF);
            w.Put(SampleCoding.Write(s.Data.Span, s.Frames, s.Channels, s.Encoding == SampleEncoding.Pcm16, new SampleSource(SampleStorage.Raw, true)));
        }

        ExtensionWriter.Tail(w, m);
        return w.ToArray();
    }

    private static void Head(ByteWriter w, TrackerModule m, TrackerSequence song, int orders)
    {
        TrackerProfile p = m.Profile;
        w.Field(m.Title, CodePage.Dos, 28);
        w.U8(0x1A);
        w.U8(16);
        w.U16(0);
        w.U16(orders);
        w.U16(m.Samples.Length);
        w.U16(m.Patterns.Length);
        w.U16((p.Quirks.Has(Quirk.St2Vibrato) ? 1 : 0) | (p.AmigaLimits ? 0x10 : 0) | (p.FastVolumeSlides ? 0x40 : 0));
        w.U16(0x1320);
        w.U16(2);
        w.Ascii("SCRM");
        w.U8(p.GlobalVolume / 4);
        w.U8(song.Speed);
        w.U8(song.Tempo / 10000);
        w.U8(Math.Clamp(p.SamplePreAmp, 16, 127) | (p.Stereo ? 128 : 0));
        w.U8(16);
        w.U8(0xFC);
        TrackerExtra? kept = WriterMark.Kept(m);
        if (kept is null)
        {
            w.Ascii(WriterMark.S3m);
            w.U8(WriterMark.Digit(p.Name));
            w.U16(0);
        }
        else
        {
            w.Put(kept.Data.ToArray());
        }

        w.U16(0);
        for (int c = 0; c < 32; c++) w.U8(c < m.Channels.Length ? m.Channels[c].S3mType : 255);
    }

    // A channel that is where its type puts it needs no place of its own.
    private static int Pan(TrackerChannel c, bool stereo) => c.Pan == S3mPan.Default(c.S3mType, stereo) ? 0 : 32 | S3mPan.Number(c.Pan);

    // Scream Tracker leaves the place of a sample in the memory of a Gravis card, and 1 with a Sound Blaster. Other players look at it to
    // know which of the two they must sound like (Load_s3m.cpp, gusAddresses); 0 says that another program wrote the file.
    private static int CardAddress(string profile, int sample) => profile switch
    {
        "scream-tracker-3-gus" => sample + 2,
        "scream-tracker-3-sb" => 1,
        _ => 0,
    };

    private static void Sample(ByteWriter w, TrackerSample s, int address)
    {
        bool fm = s.Opl is not null, sound = s.Frames > 0;
        w.U8(fm ? 2 : sound ? 1 : 0);
        w.Field(s.FileName, CodePage.Dos, 12);
        w.Fill(3, 0);
        if (s.Opl is not null)
        {
            foreach (byte v in s.Opl.Bytes) w.U8(v);
        }
        else
        {
            w.U32(s.Frames);
            w.U32(s.Loop is null ? 0 : s.Loop.Value.Start);
            w.U32(s.Loop is null ? 0 : s.Loop.Value.End);
        }

        w.U8(s.Volume);
        w.U16(0);
        w.U8(fm ? 0 : (s.Loop is null ? 0 : 1) | (s.Channels == 2 ? 2 : 0) | (s.Encoding == SampleEncoding.Pcm16 ? 4 : 0));
        w.U32(s.C5Rate);
        w.Fill(4, 0);
        w.U16(address);
        w.Fill(6, 0);
        w.Field(s.Name, CodePage.Dos, 28);
        w.Ascii(fm ? "SCRI" : "SCRS");
    }

    private static void Pattern(ByteWriter w, TrackerPattern p)
    {
        int start = w.Length;
        w.U16(0);
        for (int row = 0; row < p.Rows; row++)
        {
            for (int c = 0; c < p.Channels; c++)
            {
                RawCell cell = CellBytes.Of(TrackerFormat.S3m, p.Cells[row * p.Channels + c]);
                bool note = cell.Note != 255 || cell.Instrument != 0, volume = cell.Volume != 255, command = cell.Command != 0 || cell.Param != 0;
                if (!note && !volume && !command) continue;
                w.U8(c | (note ? 32 : 0) | (volume ? 64 : 0) | (command ? 128 : 0));
                if (note)
                {
                    w.U8(cell.Note);
                    w.U8(cell.Instrument);
                }

                if (volume) w.U8(cell.Volume);
                if (!command) continue;
                w.U8(cell.Command);
                w.U8(cell.Param);
            }

            w.U8(0);
        }

        w.U16At(start, w.Length - start);
    }
}
