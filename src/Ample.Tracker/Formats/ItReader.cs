// After OpenMPT soundlib/Load_it.cpp and ITTools.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Formats;

/// <summary>Reads IT and MPTM files.</summary>
internal static class ItReader
{
    /// <summary>The module, or null with the reason in the issues.</summary>
    internal static TrackerModule? Read(ReadContext r)
    {
        Bytes b = r.File;
        bool mptm = r.Sniff.Format == TrackerFormat.Mptm;
        int orders = b.U16(0x20), instruments = b.U16(0x22), samples = b.U16(0x24), patterns = b.U16(0x26), made = b.U16(0x28), needs = b.U16(0x2A), flags = b.U16(0x2C);
        int special = b.U16(0x2E);
        int version = r.Sniff.Dialect == "AMPLE" ? 0 : OldOpenMpt.OfIt(b);

        // Impulse Tracker leaves the length of a sample that was taken out; others forget the bit that says there is one
        bool strict = !OldOpenMpt.IsOwnIt(b, version) && made >= 0x0100 && made <= 0x0217 && (made < 0x0207 || !b.All(0x3C, 4, 0));
        long tables = 0xC0 + orders, end = tables + (instruments + (long)samples + patterns) * 4;
        if (b.Length < end) return r.Refuse("AMP7041", "The head of this file is cut off: it names more parts than there are bytes.");
        long sampleBytes = 0, sampleTable = tables + instruments * 4L, patternTable = sampleTable + samples * 4L;
        for (int i = 0; i < samples; i++)
        {
            long at = b.U32(sampleTable + i * 4L);
            int form = b.U8(at + 0x12), unit = ((form & 2) != 0 ? 2 : 1) * ((form & 4) != 0 ? 2 : 1);
            if ((form & 1) == 0 && strict) continue;
            long claim = b.U32(at + 0x30) * unit, there = b.Left(b.U32(at + 0x48), long.MaxValue) * ((form & 8) != 0 ? 8L * unit : 1);
            sampleBytes += Math.Min(claim, there) * 2;
        }

        if (!r.Within(patterns, orders, 1, samples, instruments, 0, sampleBytes)) return null;
        CodePage page = mptm || version != 0 || WriterMark.ItProfile(b) == "it-openmpt" ? CodePage.Windows : CodePage.Dos;

        // before 1.17.03.02 the rows of a beat were written but never set
        bool beats = (special & 4) != 0 && (version == 0 || version >= 0x01170302 || made == 0x0217);
        TrackerProfile profile = Profiles.Of(r.Sniff.Profile)! with
        {
            Pitch = (flags & 8) != 0 ? PitchLaw.ItLinear : PitchLaw.ItPeriods,
            Stereo = (flags & 1) != 0,
            InstrumentMode = (flags & 4) != 0,
            OldEffects = (flags & 16) != 0,
            CompatibleGxx = (flags & 32) != 0,
            ExtendedFilterRange = (flags & 0x1000) != 0,
            GlobalVolume = Math.Min(b.U8(0x30), 128) * 2,
            SamplePreAmp = Math.Min(b.U8(0x31), 128),
            PanSeparation = Math.Min(b.U8(0x34), 128),
            PitchWheelDepth = b.U8(0x35),
            RowsPerBeat = beats ? b.U8(0x1E) : 4,
            RowsPerMeasure = beats ? b.U8(0x1F) : 16,
        };
        int speed = b.U8(0x32), tempo = b.U8(0x33);
        if (b.Is(0x3C, "CHBI")) profile = Profiles.With(profile, Quirk.ItRetrigShort, false) with { SamplePreAmp = profile.SamplePreAmp / 2 };
        if (r.Sniff.Dialect == "Schism Tracker") profile = Schism(profile, made == 0x1FFF ? b.S32(0x3C) : made - 0x1050);
        ModuleDraft d = new ModuleDraft(profile)
        {
            Title = r.Sniff.Title,
            MadeWith = r.MadeWith,
            Version = version,
            Speed = speed == 0 ? 6 : speed,
            Tempo = Math.Max(tempo, 31) * 10000,
        };
        for (int i = 0; i < orders; i++)
        {
            int order = b.U8(0xC0 + i);
            d.Orders.Add(order == 254 ? TrackerSequence.Skip : order == 255 ? TrackerSequence.End : (ushort)order);
        }

        while (d.Orders.Count > 0 && d.Orders[d.Orders.Count - 1] == TrackerSequence.End) d.Orders.RemoveAt(d.Orders.Count - 1);
        if (!r.FitOrders(d.Orders, d.Extras, 0xC0, 1)) return null;
        // what stands there for the version of the program is no data of the song
        bool number = made >> 12 is 1 or 5 || b.Is(0x3C, "CHBI");
        if (!b.All(0x3C, 4, 0) && !number && WriterMark.ItProfile(b).Length == 0) d.Extras.Add(new TrackerExtra("IT reserved", ExtraPlace.Reserved, 0, b.Take(0x3C, 4)));
        r.Reach(end);
        Head(r, d, flags, special, tables, instruments + samples + patterns);
        long chunks = r.End;
        OpenMptChunks.Read(r, d, page);
        if (b.Is(r.End, "MODU")) d.Version = 0;
        else if (made == 0x0217 && version != 0 && (r.End > chunks || (orders > 0 && b.U8(tables - 1) == 255) || HasUnusedPan(b))) d.Version = 0x01160000;
        if ((special & 1) != 0 && b.U16(0x36) > 0)
        {
            d.Message = TextCodec.Message(b.Take(b.U32(0x38), b.U16(0x36)), page);
            r.Reach(b.U32(0x38) + b.U16(0x36));
        }

        for (int i = 0; i < instruments; i++) d.Instruments.Add(needs >= 0x200 ? Instrument(r, d, i, b.U32(tables + i * 4L), page) : OldInstrument(b, r, b.U32(tables + i * 4L), page));
        if (!Patterns(r, d, patterns, patternTable, mptm, mptm || version != 0 || WriterMark.ItProfile(b) == "it-openmpt" ? 127 : 63)) return null;
        if (made < 0x0200 || (made >= 0x1000 && made <= 0x1050)) OldCommands(d, made < 0x0200);
        for (int i = 0; i < samples; i++)
        {
            r.Token.ThrowIfCancellationRequested();
            d.Samples.Add(Sample(r, i + 1, b.U32(sampleTable + i * 4L), strict, made >= 0x0214, page));
            if (r.PackedBytes > r.PackedLimit) return r.Refuse("AMP7047", $"The packed samples read the same data again and again: more than {r.PackedLimit} bytes.");
        }

        // The settings of channels that no pattern uses are all alike in most files: only the ones before them count as channels.
        int strips = 64;
        while (strips > 1 && b.U8(0x40 + strips - 1) == b.U8(0x40 + 63) && b.U8(0x80 + strips - 1) == b.U8(0x80 + 63)) strips--;
        if (strips > 1) d.NeedChannels(strips);
        d.NeedChannels(1);
        for (int i = 0; i < 64 && i < d.Channels.Count; i++) d.Channels[i] = OpenMptExtensions.Strip(d.Channels[i], b.U8(0x40 + i), b.U8(0x80 + i));
        int before = d.Channels.Count;
        OpenMptChunks.NamePatterns(d, page);
        if (OldOpenMpt.IsOwnIt(b, d.Version)) d.Profile = d.Profile with { Mix = MixLaw.Original, Quirks = Profiles.FromBits([]) };
        OpenMptExtensions.Read(r, d);
        for (int i = 0; i < d.Instruments.Count; i++) d.Instruments[i] = OpenMptExtensions.Checked(d.Instruments[i]);
        for (int i = before; i < 64 && i < d.Channels.Count; i++) d.Channels[i] = OpenMptExtensions.Strip(d.Channels[i], b.U8(0x40 + i), b.U8(0x80 + i));
        if (!d.Fits(r)) return null;   // the extensions can ask for more channels than the patterns have, and every pattern gets them
        if (mptm) MptmContainer.Read(r, d);
        if (r.Issues.Errors > 0) return null;
        OldOpenMpt.Upgrade(r, d);
        r.CheckOrders(d.Orders, d.Patterns.Count, "it plays as 64 empty rows");
        if (!r.Sniff.Certain) r.Issues.Note("AMP7049", $"It is not certain which program wrote this file; it is played as {r.Dialect}.", TrackerPlace.None);
        // before version 2.14 Impulse Tracker had no filters, and neither had the first versions of ModPlug
        if ((made < 0x0214 && needs < 0x0214) || (d.Version != 0 && d.Version <= 0x010000A6)) d.Macros = ModuleDraft.Quiet(d.Macros, d.Patterns);
        return d.Build(r);
    }

    private static bool HasUnusedPan(Bytes b)
    {
        for (int i = 0; i < 64; i++)
        {
            if (b.U8(0x40 + i) == 255) return true;
        }

        return false;
    }

    // Impulse Tracker 1 had no high offset; the first versions of Schism Tracker took a global volume that is too big as the biggest one.
    private static void OldCommands(ModuleDraft d, bool offset)
    {
        for (int n = 0; n < d.Patterns.Count; n++)
        {
            TrackerCell[] cells = [.. d.Patterns[n].Cells];
            bool changed = false;
            for (int i = 0; i < cells.Length; i++)
            {
                TrackerCell c = cells[i];
                if (offset && c.Effect == TrackerEffect.S3mExtended && c.Param >> 4 == 10) cells[i] = c with { Effect = TrackerEffect.None, Param = 0 };
                else if (!offset && c.Effect == TrackerEffect.GlobalVolume && c.Param > 128) cells[i] = c with { Param = 128 };
                changed |= cells[i] != c;
            }

            if (changed) d.Patterns[n] = d.Patterns[n] with { Cells = [.. cells] };
        }
    }

    // What Schism Tracker did not do yet, by the days between the end of October 2009 and the version.
    private static readonly int[] SchismSince =
    [
        1916, Quirk.PeriodsAreHertz, 2386, Quirk.ItRetrigShort, 4201, Quirk.ItDoNotOverrideChannelPan, 4201, Quirk.ItPanningReset, 4384, Quirk.ItPitchPan,
        4564, Quirk.ItEmptyMap, 4564, Quirk.ItPortamentoSwapResetsPos, 4877, Quirk.ItInitialNoteMemory, 5099, Quirk.ItDct, 5101, Quirk.ItSampleAndHoldPanbrello,
        5101, Quirk.ItPortaNoNote, 5104, Quirk.ItFirstTickHandling, 5104, Quirk.ItMultisampleNumber, 5243, Quirk.ItPanbrelloHold, 5307, Quirk.ItNoSustainOnPorta,
        5307, Quirk.ItEmptyMapIgnoresCell, 5322, Quirk.ItOffsetWithInstrNumber, 5461, Quirk.ItDoublePortamentoSlides, 5548, Quirk.ItCarryAfterOff, 6099, Quirk.ItCarryCompatGxx,
    ];

    private static TrackerProfile Schism(TrackerProfile p, int day)
    {
        for (int i = 0; i < SchismSince.Length; i += 2)
        {
            if (day < SchismSince[i]) p = Profiles.With(p, SchismSince[i + 1], false);
        }

        if (day < 4201 && p.Pitch == PitchLaw.ItPeriods) p = Profiles.With(p, Quirk.PeriodsAreHertz, false);
        return day < 4384 ? Profiles.With(p, Quirk.ImprecisePingPongLoops, true) : p;
    }

    // The history of the file and the macros stand right behind the tables.
    private static void Head(ReadContext r, ModuleDraft d, int flags, int special, long tables, int parts)
    {
        Bytes b = r.File;
        long first = b.Length;
        for (int i = 0; i < parts; i++)
        {
            long at = b.U32(tables + i * 4L);
            if (at > 0) first = Math.Min(first, at);
        }

        if ((special & 1) != 0 && b.U16(0x36) > 0) first = Math.Min(first, b.U32(0x38));
        if ((special & 2) != 0)
        {
            long at = r.End;
            int count = b.U16(at);
            if (at + 2 + count * 8L <= first)
            {
                for (int i = 0; i < count; i++) d.EditHistory.Add(Session(b.U16(at + 2 + i * 8L), b.U16(at + 4 + i * 8L), b.U32(at + 6 + i * 8L)));
                r.Reach(at + 2 + count * 8L);
            }
        }

        if (((flags & 0x80) != 0 || (special & 8) != 0) && r.End + OpenMptChunks.MacroBytes <= first)
        {
            d.Macros = OpenMptChunks.Macros(b, r.End, OpenMptChunks.MacroBytes);
            r.Reach(r.End + OpenMptChunks.MacroBytes);
        }
    }

    /// <summary>A session of the history as a line: when it began, and how long it was in seconds.</summary>
    internal static string Session(int date, int time, long run)
    {
        string day = $"{Num.Text(1980 + (date >> 9))}-{Two((date >> 5) & 15)}-{Two(date & 31)}";
        return $"{day} {Two(time >> 11)}:{Two((time >> 5) & 63)}:{Two((time & 31) * 2)} {Num.Fixed(run / 18.2, 2)}";
    }

    private static string Two(int n) => Num.Text(n).PadLeft(2, '0');

    private static TrackerInstrument Instrument(ReadContext r, ModuleDraft d, int index, long at, CodePage page)
    {
        Bytes b = r.File;
        if (at == 0) return TrackerInstrument.Empty;
        if (b.Left(at, 554) < 554)
        {
            r.Issues.Warn("AMP7041", $"Instrument {index + 1} is cut off.", new TrackerPlace(ByteOffset: at));
            return TrackerInstrument.Empty;
        }

        bool more = b.Is(at + 550, "XTPM") || b.Is(at + 550, "MPTX");
        r.Reach(at + (more ? 674 : 554));
        NoteMapEntry[] map = new NoteMapEntry[TrackerInstrument.Keys];
        for (int k = 0; k < map.Length; k++)
        {
            int note = b.U8(at + 0x40 + k * 2), sample = b.U8(at + 0x41 + k * 2) | (more ? b.U8(at + 554 + k) << 8 : 0);
            map[k] = new NoteMapEntry((byte)(note < 120 ? note + 1 : k + 1), (ushort)sample);
        }

        int pan = b.U8(at + 0x19), cutoff = b.U8(at + 0x3A), resonance = b.U8(at + 0x3B), midi = b.U8(at + 0x3C), program = b.U8(at + 0x3D), version = b.U16(at + 0x1C);
        int low = b.U8(at + 0x3E), high = b.U8(at + 0x3F);
        bool stored = program != 255 && (version is 0x0202 or 0x0211 or 0x0220 or 0x0214);
        int bank = stored ? low | (high << 8) : (low < 128 ? low + 1 : 0) + (high < 128 ? high << 7 : 0);
        if (stored && bank > 128) bank = 0;
        if (stored && program > 128) program = 0;
        return new TrackerInstrument
        {
            Name = TextCodec.Field(b, at + 0x20, 26, page),
            FileName = TextCodec.Stop(b, at + 4, 12, page),
            Map = [.. map],
            Nna = (NewNoteAction)(b.U8(at + 0x11) & 3),
            Dct = (DuplicateCheck)Math.Min(b.U8(at + 0x12), 4),
            Dca = (DuplicateAction)Math.Min(b.U8(at + 0x13), 2),
            Fadeout = b.U16(at + 0x14) * 32,
            PitchPanSeparation = Math.Clamp(b.S8(at + 0x16), -32, 32),
            PitchPanCenter = Math.Min(b.U8(at + 0x17), 119) + 1,
            GlobalVolume = Math.Min(b.U8(at + 0x18), 128),
            Pan = pan >= 128 ? null : (pan > 64 ? 32 : pan) * 4,
            RandomVolume = Math.Min(b.U8(at + 0x1A), 100),
            RandomPan = Math.Min(b.U8(at + 0x1B), 64),
            Cutoff = cutoff >= 128 ? (byte)(cutoff - 128) : null,
            Resonance = resonance >= 128 ? (byte)(resonance - 128) : null,
            MidiChannel = (byte)(midi >= 128 ? 0 : Math.Min(midi, 17)),
            Plugin = midi >= 128 ? midi - 128 : 0,
            MidiProgram = (byte)(stored ? program : program < 128 ? program + 1 : 0),
            MidiBank = (ushort)bank,
            VolumeEnvelope = Envelope(b, at + 0x130, 0),
            PanEnvelope = Envelope(b, at + 0x182, 32),
            PitchEnvelope = Envelope(b, at + 0x1D4, 32),
            PitchWheelDepth = d.Profile.PitchWheelDepth,
        };
    }

    private static TrackerEnvelope Envelope(Bytes b, long at, int middle)
    {
        int flags = b.U8(at), count = Math.Min(b.U8(at + 1), 25), last = 0;
        List<EnvelopePoint> points = [];
        for (int i = 0; i < count; i++)
        {
            int value = middle == 0 ? Math.Clamp(b.U8(at + 6 + i * 3), 0, 64) : Math.Clamp(b.S8(at + 6 + i * 3), -32, 32), tick = b.U16(at + 7 + i * 3);
            if (i > 0 && tick < last && tick < 256)
            {
                tick |= last & 0xFF00;
                if (tick < last) tick += 0x100;
            }

            last = tick;
            points.Add(new EnvelopePoint(tick, value));
        }

        return new TrackerEnvelope
        {
            Points = [.. points],
            On = (flags & 1) != 0,
            Loop = (flags & 2) != 0 ? Range(b.U8(at + 2), b.U8(at + 3), count) : null,
            Sustain = (flags & 4) != 0 ? Range(b.U8(at + 4), b.U8(at + 5), count) : null,
            Carry = (flags & 8) != 0,
            IsFilter = (flags & 0x80) != 0,
        };
    }

    private static EnvelopeRange? Range(int start, int end, int count) => start > end || count == 0 ? null : new EnvelopeRange(start, end);

    // In the oldest files a range past the last point is no range.
    private static EnvelopeRange? OldRange(int start, int end, int count) => Math.Max(start, end) >= count ? null : Range(start, end, count);

    // The instruments of files before 2.00: another layout, volume envelope only.
    private static TrackerInstrument OldInstrument(Bytes b, ReadContext r, long at, CodePage page)
    {
        if (at == 0 || b.Left(at, 554) < 554) return TrackerInstrument.Empty;
        r.Reach(at + 554);
        NoteMapEntry[] map = new NoteMapEntry[TrackerInstrument.Keys];
        for (int k = 0; k < map.Length; k++)
        {
            int note = b.U8(at + 0x40 + k * 2);
            map[k] = new NoteMapEntry((byte)(note < 120 ? note + 1 : k + 1), (ushort)b.U8(at + 0x41 + k * 2));
        }

        List<EnvelopePoint> points = [];
        for (int i = 0; i < 25; i++)
        {
            int tick = b.U8(at + 0x1F8 + i * 2);
            if (tick == 255) break;
            points.Add(new EnvelopePoint(tick, Math.Min(b.U8(at + 0x1F9 + i * 2), 64)));
        }

        int flags = b.U8(at + 0x11);
        return new TrackerInstrument
        {
            Name = TextCodec.Field(b, at + 0x20, 26, page),
            FileName = TextCodec.Stop(b, at + 4, 12, page),
            Map = [.. map],
            Fadeout = b.U16(at + 0x18) * 64,
            Nna = (NewNoteAction)(b.U8(at + 0x1A) & 3),
            Dct = b.U8(at + 0x1B) != 0 ? DuplicateCheck.Note : DuplicateCheck.None,
            VolumeEnvelope = new TrackerEnvelope
            {
                Points = [.. points],
                On = (flags & 1) != 0,
                Loop = (flags & 2) != 0 ? OldRange(b.U8(at + 0x12), b.U8(at + 0x13), points.Count) : null,
                Sustain = (flags & 4) != 0 ? OldRange(b.U8(at + 0x14), b.U8(at + 0x15), points.Count) : null,
            },
        };
    }

    private static bool Patterns(ReadContext r, ModuleDraft d, int count, long table, bool mptm, int mask)
    {
        Bytes b = r.File;
        int channels = 1;
        long rows = 0;
        for (int p = 0; p < count; p++)
        {
            long at = b.U32(table + p * 4L);
            if (at == 0) continue;
            channels = Math.Max(channels, Scan(b, at, mask));
            rows += Rows(b, at);
        }

        channels = Math.Min(channels, ModelLimits.Channels);
        if (!r.Within(count, 0, channels, 0, 0, rows * channels, 0)) return false;
        bool strange = false;
        for (int p = 0; p < count; p++)
        {
            r.Token.ThrowIfCancellationRequested();
            long at = b.U32(table + p * 4L);
            if (at == 0 || b.Left(at, 8) < 8)
            {
                if (at != 0) r.Issues.Warn("AMP7042", $"Pattern {p} lies outside the file: it is empty.", new TrackerPlace(ByteOffset: at, Pattern: p));
                d.Patterns.Add(new TrackerPattern(64, channels, [.. new TrackerCell[64 * channels]]) { Exists = false });
                continue;
            }

            TrackerCell[] cells = new TrackerCell[Rows(b, at) * channels];
            strange |= Grid(r, p, at, cells, channels, mptm, mask);
            d.Patterns.Add(new TrackerPattern(cells.Length / channels, channels, [.. cells]));
        }

        if (strange) r.Issues.Note("AMP7054", "Some patterns have commands that this format does not define: they are kept and do nothing.", TrackerPlace.None);
        return true;
    }

    private static int Rows(Bytes b, long at) => Math.Clamp(b.U16(at + 2), 1, ModelLimits.Rows);

    // The number of channels that a pattern names.
    private static int Scan(Bytes b, long at, int mask)
    {
        long p = at + 8, end = Math.Min(p + b.U16(at), b.Length);
        int row = 0, rows = Rows(b, at), most = 1;
        int[] masks = new int[128];
        while (row < rows && p < end)
        {
            int what = b.U8(p++);
            if (what == 0)
            {
                row++;
                continue;
            }

            int c = (what - 1) & mask;
            if (what >= 128) masks[c] = b.U8(p++);
            most = Math.Max(most, c + 1);
            int m = masks[c];
            p += (m & 1) + ((m >> 1) & 1) + ((m >> 2) & 1) + ((m >> 3) & 1) * 2;
        }

        return most;
    }

    private static bool Grid(ReadContext r, int number, long at, TrackerCell[] cells, int channels, bool mptm, int mask)
    {
        Bytes b = r.File;
        long p = at + 8, end = p + b.U16(at);
        int row = 0, rows = cells.Length / channels;
        int[] masks = new int[128], notes = new int[128], instruments = new int[128], volumes = new int[128], commands = new int[128], params_ = new int[128];
        bool strange = false;
        while (row < rows && p < end && p < b.Length)
        {
            int what = b.U8(p++);
            if (what == 0)
            {
                row++;
                continue;
            }

            int c = (what - 1) & mask;
            if (what >= 128) masks[c] = b.U8(p++);
            int m = masks[c];
            if ((m & 1) != 0) notes[c] = b.U8(p++);
            if ((m & 2) != 0) instruments[c] = b.U8(p++);
            if ((m & 4) != 0) volumes[c] = b.U8(p++);
            if ((m & 8) != 0)
            {
                commands[c] = b.U8(p++);
                params_[c] = b.U8(p++);
            }

            if (c >= channels) continue;
            int note = (m & 0x11) != 0 ? notes[c] : -1, instrument = (m & 0x22) != 0 ? instruments[c] : 0, volume = (m & 0x44) != 0 ? volumes[c] : 255;
            int command = (m & 0x88) != 0 ? commands[c] : 0, param = (m & 0x88) != 0 ? params_[c] : 0;
            TrackerCell cell = Cell(note, instrument, volume, command, param, mptm);
            strange |= cell.Effect == TrackerEffect.Raw || cell.VolumeCommand == VolumeCommand.Raw;
            cells[row * channels + c] = cell;
        }

        r.Reach(Math.Min(end, b.Length));
        if (row < rows) r.Issues.Warn("AMP7042", $"Pattern {number} is cut off in row {row}: the rest of it is empty.", new TrackerPlace(ByteOffset: at, Pattern: number, Row: row));
        return strange;
    }

    /// <summary>A cell from its bytes in the file: a note of -1 is none.</summary>
    internal static TrackerCell Cell(int note, int instrument, int volume, int command, int param, bool mptm)
    {
        VolumeCommand kind = VolumeOf(volume, mptm);
        TrackerEffect effect = EffectLetters.OfIt(command);
        if (!EffectLetters.Has(mptm ? TrackerFormat.Mptm : TrackerFormat.It, effect)) effect = TrackerEffect.Raw;
        int amount = kind == VolumeCommand.None ? 0 : volume - BaseOf(kind), all = effect == TrackerEffect.Raw ? param | (command << 8) : param;
        return new TrackerCell((byte)(note < 0 ? 0 : NoteOf(note, mptm)), (byte)instrument, kind, (ushort)amount, effect, (ushort)all);
    }

    private static int NoteOf(int note, bool mptm)
    {
        if (note < 120) return note + 1;
        if (note == 255) return TrackerNote.Off;
        if (note == 254) return TrackerNote.Cut;
        return note == 253 && !mptm ? TrackerNote.None : TrackerNote.Fade;
    }

    /// <summary>What a byte of the volume column says; 255 is empty.</summary>
    internal static VolumeCommand VolumeOf(int v, bool mptm)
    {
        if (v == 255) return VolumeCommand.None;
        if (v <= 64) return VolumeCommand.Volume;
        if (v <= 74) return VolumeCommand.FineUp;
        if (v <= 84) return VolumeCommand.FineDown;
        if (v <= 94) return VolumeCommand.SlideUp;
        if (v <= 104) return VolumeCommand.SlideDown;
        if (v <= 114) return VolumeCommand.PortamentoDown;
        if (v <= 124) return VolumeCommand.PortamentoUp;
        if (v >= 128 && v <= 192) return VolumeCommand.Panning;
        if (v >= 193 && v <= 202) return VolumeCommand.TonePortamento;
        if (v >= 203 && v <= 212) return VolumeCommand.VibratoDepth;
        return v >= 223 && v <= 232 && mptm ? VolumeCommand.Cue : VolumeCommand.Raw;
    }

    /// <summary>The first byte of a command of the volume column; -1 when IT does not have it.</summary>
    internal static int BaseOf(VolumeCommand command) => command switch
    {
        VolumeCommand.Volume or VolumeCommand.Raw => 0,
        VolumeCommand.FineUp => 65,
        VolumeCommand.FineDown => 75,
        VolumeCommand.SlideUp => 85,
        VolumeCommand.SlideDown => 95,
        VolumeCommand.PortamentoDown => 105,
        VolumeCommand.PortamentoUp => 115,
        VolumeCommand.Panning => 128,
        VolumeCommand.TonePortamento => 193,
        VolumeCommand.VibratoDepth => 203,
        VolumeCommand.Cue => 223,
        _ => -1,
    };

    private static TrackerSample Sample(ReadContext r, int number, long at, bool strict, bool stereo, CodePage page)
    {
        Bytes b = r.File;
        if (at == 0) return TrackerSample.Empty;
        r.Reach(Math.Min(at + 80, b.Length));
        int form = b.U8(at + 0x12), convert = b.U8(at + 0x2E), pan = b.U8(at + 0x2F), channels = (form & 4) != 0 && stereo ? 2 : 1, wave = b.U8(at + 0x4F) & 7;
        bool wide = (form & 2) != 0;
        long frames = b.U32(at + 0x30), from = b.U32(at + 0x48);
        VibratoWave shape = wave == 1 ? VibratoWave.RampDown : wave == 2 ? VibratoWave.Square : wave == 3 ? VibratoWave.Random : VibratoWave.Sine;
        long rate = b.U32(at + 0x3C);
        TrackerSample s = new TrackerSample
        {
            Name = TextCodec.Field(b, at + 0x14, 26, page),
            FileName = TextCodec.Stop(b, at + 4, 12, page),
            Encoding = wide ? SampleEncoding.Pcm16 : SampleEncoding.Pcm8,
            GlobalVolume = Math.Min(b.U8(at + 0x11), 64),
            Volume = Math.Min(b.U8(at + 0x13), 64),
            Pan = pan >= 128 ? Math.Min(pan - 128, 64) * 4 : null,
            C5Rate = rate == 0 ? 8363 : (int)Math.Clamp(rate, SampleFit.LowestRate(TrackerFormat.It), ModelLimits.Rate),
            Vibrato = new AutoVibrato((byte)b.U8(at + 0x4C), (byte)(b.U8(at + 0x4D) & 127), (byte)b.U8(at + 0x4E), shape),
        };
        if (convert == 0x40)
        {
            r.Reach(Math.Min(from + 12, b.Length));
            return s with { Encoding = SampleEncoding.Opl, Opl = r.Opl(number, from) };
        }

        if (convert == 0x80)
        {
            long p = from, length = 0;
            for (int i = 0; i < 5; i++)
            {
                int v = b.U8(p++);
                length = length * 128 + (v & 127);
                if (v < 128) break;
            }

            string path = TextCodec.Utf8(b.Take(p, Math.Min(length, 4096)));
            r.Reach(Math.Min(p + length, b.Length));
            r.Issues.Note("AMP7050", $"Sample {number} is another file: {path}. It is not opened.", new TrackerPlace(ByteOffset: from, Field: $"sample {number}"));
            return s with { ExternalPath = path, Missing = true };
        }

        if (((form & 1) == 0 && strict) || frames == 0) return s;
        bool packed = (form & 8) != 0, adpcm = convert == 0xFF && !wide;
        SampleStorage storage = packed ? (convert & 4) != 0 ? SampleStorage.It215 : SampleStorage.It214
            : adpcm ? SampleStorage.Adpcm4 : (convert & 4) != 0 ? SampleStorage.Delta : SampleStorage.Raw;
        SampleSource source = new(storage, !packed && !adpcm && (convert & 1) == 0, !packed && !adpcm && (convert & 2) != 0);
        DecodedSample data = packed ? ItCompression.Unpack(r, from, frames, channels, wide, storage == SampleStorage.It215)
            : adpcm ? SampleCoding.ReadAdpcm(b, from, frames, channels) : SampleCoding.Read(b, from, frames, channels, wide, source, wide && (convert & 8) != 0);
        if (!packed && !adpcm && wide && (convert & 8) != 0) source = new SampleSource(SampleStorage.Raw);
        r.Reach(Math.Min(from + data.Used, b.Length));
        if (data.Cut) r.CutSample(number, from);
        return s with
        {
            Channels = channels,
            Frames = data.Frames,
            Data = data.Data,
            Source = source,
            Loop = (form & 16) != 0 ? r.Loop(number, b.U32(at + 0x34), b.U32(at + 0x38), data.Frames, (form & 64) != 0 ? LoopKind.PingPong : LoopKind.Forward) : null,
            Sustain = (form & 32) != 0 ? r.Loop(number, b.U32(at + 0x40), b.U32(at + 0x44), data.Frames, (form & 128) != 0 ? LoopKind.PingPong : LoopKind.Forward) : null,
            Sha256 = Hashing.OfSamples(data.Data),
        };
    }
}
