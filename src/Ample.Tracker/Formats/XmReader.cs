// After OpenMPT soundlib/Load_xm.cpp and XMTools.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
using Ample.Speech;

namespace Ample.Tracker.Formats;

/// <summary>Where the data of a sample is and how it is stored, for the old XM files that put all data at the end.</summary>
internal sealed class XmSampleHead
{
    /// <summary>Makes it.</summary>
    internal XmSampleHead(long at)
    {
        At = at;
    }

    /// <summary>The place of its header.</summary>
    internal long At { get; }
}

/// <summary>What the instruments of an XM tell about the program that wrote it.</summary>
internal sealed class XmTraits
{
    /// <summary>The size of the first instrument header.</summary>
    internal long First { get; set; }

    /// <summary>The type byte of the first instrument, -1 before it.</summary>
    internal int Type { get; set; } = -1;

    /// <summary>True when the type byte changes: FastTracker 2 writes the same one everywhere.</summary>
    internal bool Differs { get; set; }

    /// <summary>True when an empty instrument has the size that ModPlug gives it.</summary>
    internal bool ModPlugEmpty { get; set; }

    /// <summary>True when an empty instrument has a size that FastTracker 2 never writes.</summary>
    internal bool OtherEmpty { get; set; }

    /// <summary>True when an instrument has values for MIDI, which ModPlug did not write.</summary>
    internal bool Midi { get; set; }

    /// <summary>The reserved bytes of all samples together: FastTracker 2 leaves the length of the name there.</summary>
    internal int Reserved { get; set; }

    /// <summary>True when such a byte is no length of its name.</summary>
    internal bool OddName { get; set; }

    /// <summary>True when such a byte is neither 0 nor the mark of packed data.</summary>
    internal bool Lengths { get; set; }

    /// <summary>True when a sample has both marks for its loop, which the first versions of ModPlug wrote.</summary>
    internal bool BothLoops { get; set; }

    /// <summary>True when an instrument has loop points as PlayerPRO writes them for no loop.</summary>
    internal bool PlayerPro { get; set; }

    /// <summary>Looks at an instrument.</summary>
    internal void Add(Bytes b, long at, long size, int samples)
    {
        int type = b.U8(at + 26);
        if (Type < 0)
        {
            Type = type;
            First = size;
        }

        if (type != Type) Differs = true;
        if (samples > 0)
        {
            if (size >= 248 && (!b.All(at + 241, 4, 0) || b.U8(at + 247) != 0)) Midi = true;
            if (size == 263 && type == 0 && (NoLoop(b, at + 228, at + 233) || NoLoop(b, at + 231, at + 234))) PlayerPro = true;
            return;
        }

        if (size == 263 && b.U32(at + 29) == 0) ModPlugEmpty = true;
        else if (size != 33) OtherEmpty = true;
    }

    private static bool NoLoop(Bytes b, long points, long flags) => (b.U8(flags) & 4) == 0 && b.U8(points) == 255 && b.U8(points + 1) == 255;

    /// <summary>Looks at the header of a sample.</summary>
    internal void AddSample(Bytes b, long at)
    {
        int reserved = b.U8(at + 17);
        Reserved |= reserved;
        if ((b.U8(at + 14) & 3) == 3) BothLoops = true;
        if (reserved != 0 && reserved != 0xAD) Lengths = true;
        if (reserved > 22 || !b.All(at + 18 + reserved, 22 - reserved, 32)) OddName = true;
    }
}

/// <summary>Reads XM files, versions 1.02 to 1.04.</summary>
internal static class XmReader
{
    private const int InstrumentSize = 263;

    /// <summary>The module, or null with the reason in the issues.</summary>
    internal static TrackerModule? Read(ReadContext r)
    {
        Bytes b = r.File;
        int version = b.U16(58), length = b.U16(64), restart = b.U16(66), channels = b.U16(68), patterns = b.U16(70), instruments = b.U16(72);
        int flags = b.U16(74), speed = b.U16(76), tempo = b.U16(78);
        if (b.Length < 80 || version < 0x0102 || version > 0x0104) return r.Refuse("AMP7041", $"The head of this XM file is damaged (version {Foundations.Num.ToHex(version, 4)}).");
        if (channels == 0) return r.Refuse("AMP7041", "This XM file says that it has no channels.");
        long at = 60 + b.U32(60);
        if (at > b.Length || at < 80) return r.Refuse("AMP7041", "The head of this XM file is cut off.");
        if (!r.Within(patterns, length, channels, 0, instruments, 0, 0)) return null;
        if (channels > 32) r.Issues.Note("AMP7046", $"{channels} channels are more than the 32 of FastTracker 2; OpenMPT writes such files.", TrackerPlace.None);
        TrackerProfile profile = Profiles.Of(r.Sniff.Profile)! with
        {
            Pitch = (flags & 1) != 0 ? PitchLaw.Ft2Linear : PitchLaw.Ft2Amiga,
            ExtendedFilterRange = (flags & 0x1000) != 0,
        };
        ModuleDraft d = new ModuleDraft(profile)
        {
            Title = r.Sniff.Title,
            MadeWith = r.MadeWith,
            Speed = speed == 0 ? 6 : Math.Min(speed, 255),
            Tempo = Math.Clamp(tempo == 0 ? 125 : tempo, 32, 1000) * 10000,
            Restart = restart < length ? restart : 0,
        };
        d.NeedChannels(channels);
        for (int i = 0; i < Math.Min(length, 256); i++) d.Orders.Add((ushort)b.U8(80 + i));
        if (d.Orders.Count == 0) d.Orders.Add(0);
        r.Reach(at);
        List<XmSampleHead> heads = [];
        XmTraits traits = new XmTraits();
        if (version == 0x0104)
        {
            if (!Patterns(r, d, patterns, channels, version)) return null;
            if (!Instruments(r, d, instruments, version, heads, traits)) return null;
        }
        else
        {
            if (!Instruments(r, d, instruments, version, heads, traits)) return null;
            if (!Patterns(r, d, patterns, channels, version)) return null;
            for (int i = 0; i < heads.Count; i++) d.Samples[i] = Data(r, d.Samples[i], heads[i].At, i + 1);
        }

        if (!r.Within(patterns, length, channels, d.Samples.Count, instruments, 0, SizeOf(d))) return null;
        d.Profile = Behaviours(r, d, version, restart, traits);
        if (r.Sniff.Dialect == "FastTracker 2" && d.Profile.Ramp == RampLaw.Ft2) d.Macros = ModuleDraft.Quiet(d.Macros, d.Patterns);
        OpenMptChunks.Read(r, d, CodePage.Windows);
        OpenMptExtensions.Read(r, d);
        if (d.Version != 0 && d.Version < 0x01220202) OldOrders(d, patterns);
        r.CheckOrders(d.Orders, patterns, "it plays as 64 empty rows");
        OldOpenMpt.Upgrade(r, d);
        if (!r.Sniff.Certain) r.Issues.Note("AMP7049", $"It is not certain which program wrote this file; it is played as {r.Dialect}.", TrackerPlace.None);
        return d.Build(r);
    }

    // The profile with the behaviours of the program that really wrote the file: many write the name of FastTracker 2.
    private static TrackerProfile Behaviours(ReadContext r, ModuleDraft d, int version, int restart, XmTraits t)
    {
        Bytes b = r.File;
        TrackerProfile p = d.Profile;
        string maker = TextCodec.Field(b, 38, 20, CodePage.Windows), dialect = r.Sniff.Dialect;
        if (dialect is "AMPLE" or "FastTracker 2 clone") return p;
        if (dialect == "OpenMPT")
        {
            d.Version = OldOpenMpt.Parse(maker.Substring(8));
            return d.Version < 0x01220719 ? p with { Mix = MixLaw.Compatible } : p;
        }

        if (dialect == "MilkyTracker") return maker.Length > 12 ? p : p with { Mix = MixLaw.Compatible };
        TrackerProfile plain = Profiles.With(p, Quirk.Ft2Ramping, false) with { Mix = MixLaw.Compatible, Ramp = RampLaw.Standard };
        TrackerProfile modPlug = plain with { Mix = MixLaw.Original, Quirks = Profiles.FromBits([]) };
        if (dialect == "MadTracker 2") return Profiles.With(Profiles.With(plain, Quirk.Ft2PortaNoNote, false), Quirk.Ft2Arpeggio, false);
        if (dialect == "Skale Tracker") return Profiles.With(Profiles.With(plain, Quirk.Ft2St3OffsetOutOfRange, false), Quirk.Ft2Arpeggio, false);
        if (maker == "FastTracker v 2.00")
        {
            d.Version = t.First == 245 ? 0x010000A5 : t.First == 263 ? 0x010000B3 : 0;
            return d.Version != 0 ? modPlug : plain;
        }

        if (dialect != "FastTracker 2" || b.U32(60) != 276) return plain;
        if (version < 0x0104) return Profiles.With(p, Quirk.Ft2Ramping, false) with { Ramp = RampLaw.Standard };
        int end = 0;
        while (end < 20 && b.U8(17 + end) != 0) end++;
        bool cut = end < 20, player = cut && end < 19 && restart == 0 && b.All(18 + end, 19 - end, 32);
        if (player || t.OtherEmpty) return plain;
        bool wide = p.ExtendedFilterRange, own = !cut && !t.Differs && !t.OddName && !wide;
        if (t.PlayerPro && restart == 0 && !wide && !t.ModPlugEmpty && !t.Midi) return own ? p : plain;
        bool sure = t.ModPlugEmpty || t.OddName || wide || HasParts(b, r.End) || (cut && t.Reserved == 0);
        if (!sure || t.Midi || t.Lengths) return own ? p : plain;
        d.Version = t.BothLoops ? 0x01110000 : 0x01160000;

        // a song that both programs had: the pan and the ramp of FastTracker 2, and none of its other rules
        return own ? Profiles.With(p with { Quirks = Profiles.FromBits([]) }, Quirk.Ft2Ramping, true) : modPlug;
    }

    // The parts behind the instruments that ModPlug adds, and FastTracker 2 does not know.
    private static bool HasParts(Bytes b, long at) =>
        b.Is(at, "text") || b.Is(at, "MIDI") || b.Is(at, "PNAM") || b.Is(at, "CNAM") || b.Is(at, "CHFX") || OpenMptChunks.SlotOf(b, at) > 0;

    // Before 1.22.02.02 an order list could have marks for "skip" and "end", with the numbers 254 and 255.
    private static void OldOrders(ModuleDraft d, int patterns)
    {
        List<ushort> orders = [];
        foreach (ushort order in d.Orders)
        {
            if (order == 254 && patterns <= 254) continue;
            orders.Add(order == 255 && patterns <= 255 ? TrackerSequence.End : order);
        }

        d.Orders.Clear();
        d.Orders.AddRange(orders);
        if (d.Orders.Count == 0) d.Orders.Add(0);
        if (d.Restart >= d.Orders.Count) d.Restart = 0;
    }

    /// <summary>The bytes that the samples of a draft take.</summary>
    internal static long SizeOf(ModuleDraft d)
    {
        long total = 0;
        foreach (TrackerSample s in d.Samples) total += (long)s.Frames * s.Channels * 2;
        return total;
    }

    private static bool Patterns(ReadContext r, ModuleDraft d, int count, int channels, int version)
    {
        Bytes b = r.File;
        long cells = 0;
        bool strange = false;
        for (int p = 0; p < count; p++)
        {
            r.Token.ThrowIfCancellationRequested();
            long at = r.End, head = b.U32(at);
            if (b.Left(at, 8) < 8 || head < 8 || head > b.Length)
            {
                r.Issues.Warn("AMP7042", $"The file ends before pattern {p}: it and the ones after it are empty.", new TrackerPlace(ByteOffset: at, Pattern: p));
                while (d.Patterns.Count < count) d.Patterns.Add(new TrackerPattern(64, channels, [.. new TrackerCell[64 * channels]]));
                return true;
            }

            int rows = version == 0x0102 ? b.U8(at + 5) + 1 : b.U16(at + 5), size = version == 0x0102 ? b.U16(at + 6) : b.U16(at + 7);
            if (rows == 0) rows = 64;
            if (rows > ModelLimits.Rows)
            {
                r.Issues.Warn("AMP7046", $"Pattern {p} says it has {rows} rows; {ModelLimits.Rows} are read.", new TrackerPlace(ByteOffset: at, Pattern: p));
                rows = ModelLimits.Rows;
            }

            cells += (long)rows * channels;
            if (!r.Within(count, 0, channels, 0, 0, cells, 0)) return false;
            TrackerCell[] grid = new TrackerCell[rows * channels];
            bool nitro = b.Is(38, "NitroTracker") && b.U8(50) == 0;
            long q = at + head, end = q + size;
            for (int i = 0; i < grid.Length && q < end; i++)
            {
                int mask = b.U8(q), note = 0, instrument = 0, volume = 0, command = 0, param = 0;
                if (mask >= 128) q++;
                else mask = 31;
                if ((mask & 1) != 0) note = b.U8(q++);
                if ((mask & 2) != 0) instrument = b.U8(q++);
                if ((mask & 4) != 0) volume = b.U8(q++);
                if ((mask & 8) != 0) command = b.U8(q++);
                if ((mask & 16) != 0) param = b.U8(q++);

                // NitroTracker plays an instrument only with a note next to it
                if (nitro && (note < 1 || note > 96)) instrument = 0;
                grid[i] = Cell(note, instrument, volume, command, param);
                strange |= grid[i].Effect == TrackerEffect.Raw || grid[i].VolumeCommand == VolumeCommand.Raw;
            }

            if (end > b.Length) r.Issues.Warn("AMP7042", $"Pattern {p} is cut off: the rest of it is empty.", new TrackerPlace(ByteOffset: at, Pattern: p));
            r.Reach(Math.Min(end, b.Length));
            d.Patterns.Add(new TrackerPattern(rows, channels, [.. grid]));
        }

        if (strange) r.Issues.Note("AMP7054", "Some patterns have commands that XM does not define: they are kept and do nothing.", TrackerPlace.None);
        return true;
    }

    /// <summary>A cell from its bytes in the file.</summary>
    internal static TrackerCell Cell(int note, int instrument, int volume, int command, int param)
    {
        int key = note is >= 1 and <= 96 ? note + 12 : note == 97 ? TrackerNote.Off : 0;
        if (instrument == 255) instrument = 0;
        VolumeCommand volumeCommand = VolumeCommand.None;
        int value = 0;
        if (volume >= 0x10 && volume <= 0x50)
        {
            volumeCommand = VolumeCommand.Volume;
            value = volume - 0x10;
        }
        else if (volume >= 0x60)
        {
            volumeCommand = VolumeOf(volume >> 4);
            value = volume & 15;
            if (volumeCommand == VolumeCommand.Panning) value *= 4;
        }
        else if (volume > 0)
        {
            volumeCommand = VolumeCommand.Raw;
            value = volume;
        }

        TrackerEffect effect = EffectLetters.OfXm(command, param);
        if (effect == TrackerEffect.Raw) param |= command << 8;
        return new TrackerCell((byte)key, (byte)instrument, volumeCommand, (ushort)value, effect, (ushort)param);
    }

    /// <summary>The command of the high half of a volume byte, 6 to 15.</summary>
    internal static VolumeCommand VolumeOf(int high) => high switch
    {
        6 => VolumeCommand.SlideDown,
        7 => VolumeCommand.SlideUp,
        8 => VolumeCommand.FineDown,
        9 => VolumeCommand.FineUp,
        10 => VolumeCommand.VibratoSpeed,
        11 => VolumeCommand.VibratoDepth,
        12 => VolumeCommand.Panning,
        13 => VolumeCommand.PanLeft,
        14 => VolumeCommand.PanRight,
        _ => VolumeCommand.TonePortamento,
    };

    private static bool Instruments(ReadContext r, ModuleDraft d, int count, int version, List<XmSampleHead> heads, XmTraits traits)
    {
        Bytes b = r.File;
        for (int i = 0; i < count; i++)
        {
            r.Token.ThrowIfCancellationRequested();
            long at = r.End, size = b.U32(at);
            if (b.Left(at, 29) < 29)
            {
                r.Issues.Warn("AMP7041", $"The file ends before instrument {i + 1}.", new TrackerPlace(ByteOffset: at));
                while (d.Instruments.Count < count) d.Instruments.Add(TrackerInstrument.Empty);
                return true;
            }

            if (size < 29 || size > b.Length) size = InstrumentSize;
            int samples = b.U16(at + 27), first = d.Samples.Count;
            TrackerInstrument made = Instrument(b, at, (int)Math.Min(size, InstrumentSize), samples, first);
            traits.Add(b, at, size, samples);
            r.Reach(at + size);
            if (samples > 0)
            {
                if (samples > 32 || !r.Within(0, 0, 1, (long)d.Samples.Count + samples, count, 0, 0))
                {
                    r.Issues.Warn("AMP7046", $"Instrument {i + 1} says it has {samples} samples; at most 32 are read.", new TrackerPlace(ByteOffset: at));
                    samples = Math.Min(samples, 32);
                }

                long table = r.End;
                r.Reach(table + samples * 40L);
                for (int s = 0; s < samples; s++)
                {
                    d.Samples.Add(Header(b, table + s * 40L, Vibrato(b, at, (int)size)));
                    traits.AddSample(b, table + s * 40L);
                    heads.Add(new XmSampleHead(table + s * 40L));
                }

                if (version == 0x0104)
                {
                    for (int s = 0; s < samples; s++) d.Samples[first + s] = Data(r, d.Samples[first + s], table + s * 40L, first + s + 1);
                }
            }

            d.Instruments.Add(made);
        }

        return true;
    }

    private static AutoVibrato Vibrato(Bytes b, long at, int size)
    {
        if (size < 239) return new AutoVibrato();
        int wave = b.U8(at + 235);
        VibratoWave shape = wave switch
        {
            1 => VibratoWave.Square,
            2 => VibratoWave.RampUp,
            3 => VibratoWave.RampDown,
            4 => VibratoWave.Random,
            _ => VibratoWave.Sine,
        };
        return new AutoVibrato((byte)b.U8(at + 238), (byte)b.U8(at + 237), (byte)b.U8(at + 236), shape);
    }

    private static TrackerInstrument Instrument(Bytes b, long at, int size, int samples, int first)
    {
        NoteMapEntry[] map = new NoteMapEntry[TrackerInstrument.Keys];
        for (int k = 0; k < map.Length; k++)
        {
            int sample = k >= 12 && k < 108 && 33 + k - 12 < size ? b.U8(at + 33 + k - 12) : 0;

            // a key without a sample of its own plays the first one
            map[k] = new NoteMapEntry((byte)(k + 1), (ushort)(k < 12 || k >= 108 || samples == 0 ? 0 : first + 1 + (sample < samples ? sample : 0)));
        }

        TrackerInstrument made = new TrackerInstrument { Name = TextCodec.Field(b, at + 4, 22, CodePage.Windows), Map = [.. map], XmTypeByte = (byte)b.U8(at + 26) };
        if (samples == 0 || size < 241) return made;
        bool midi = b.U8(at + 241) == 1 && size >= 247;
        return made with
        {
            VolumeEnvelope = Envelope(b, at + 129, b.U8(at + 225), at + 227, b.U8(at + 233), 0),
            PanEnvelope = Envelope(b, at + 177, b.U8(at + 226), at + 230, b.U8(at + 234), 32),
            Fadeout = b.U16(at + 239),
            MidiChannel = (byte)(midi ? Math.Min(b.U8(at + 242), 15) + 1 : 0),
            MidiProgram = (byte)(midi ? Math.Min(b.U16(at + 243), 127) + 1 : 0),
            PitchWheelDepth = midi ? b.S8(at + 245) : 2,
        };
    }

    private static TrackerEnvelope Envelope(Bytes b, long points, int count, long marks, int type, int middle)
    {
        count = Math.Min(count, 12);
        int sustain = b.U8(marks), start = b.U8(marks + 1), end = b.U8(marks + 2), last = 0;
        List<EnvelopePoint> list = [];
        for (int i = 0; i < count; i++)
        {
            int tick = b.U16(points + i * 4);
            if (i > 0 && tick < last && tick < 256)
            {
                tick |= last & 0xFF00;
                if (tick < last) tick += 0x100;
            }

            last = tick;
            list.Add(new EnvelopePoint(tick, Math.Min(b.U16(points + i * 4 + 2), 64) - middle));
        }

        return new TrackerEnvelope
        {
            Points = [.. list],
            On = (type & 1) != 0 && count > 0,
            Sustain = (type & 2) != 0 && sustain < count ? new EnvelopeRange(sustain, sustain) : null,
            Loop = (type & 4) != 0 && end < count && end >= start ? new EnvelopeRange(start, end) : null,
        };
    }

    private static TrackerSample Header(Bytes b, long at, AutoVibrato vibrato)
    {
        int finetune = b.S8(at + 13), relative = b.S8(at + 16), type = b.U8(at + 14);
        return new TrackerSample
        {
            Name = TextCodec.Field(b, at + 18, 22, CodePage.Windows),
            Volume = Math.Min(b.U8(at + 12), 64),
            Finetune = (sbyte)finetune,
            RelativeNote = (sbyte)relative,
            C5Rate = RateOf(relative, finetune),
            Pan = b.U8(at + 15),
            Vibrato = vibrato,
            Encoding = (type & 16) != 0 ? SampleEncoding.Pcm16 : SampleEncoding.Pcm8,
        };
    }

    /// <summary>The rate at which a sample of an XM plays its middle C.</summary>
    internal static int RateOf(int relative, int finetune) => (int)Math.Floor(8363 * DeterministicMath.Exp2((relative * 128 + finetune) / 1536.0) + 0.5);

    private static TrackerSample Data(ReadContext r, TrackerSample sample, long head, int number)
    {
        Bytes b = r.File;
        long size = b.U32(head), start = b.U32(head + 4), length = b.U32(head + 8), at = r.End;
        int type = b.U8(head + 14), channels = (type & 32) != 0 ? 2 : 1;
        bool wide = (type & 16) != 0;
        long frames = size / channels / (wide ? 2 : 1);
        SampleSource source = new(SampleStorage.Delta);
        if (size == 0) return sample with { Channels = channels, Source = source };
        bool adpcm = b.U8(head + 17) == 0xAD && (type & 48) == 0, packed = !adpcm && size > 8 && b.Is(at + 4, "OggS");

        // one sample too many for the limit is silent, and the rest of the song plays; what the file does not hold is not counted
        long there = Math.Max(0, b.Length - at), claim = packed ? (long)b.U32(at) / (wide ? 2 : 1) * 2 : adpcm ? Math.Min(size, there * 2) * 2 : Math.Min(size, there) * (wide ? 1 : 2);
        if (r.SampleBytes + claim > r.Limits.MaxSampleBytes)
        {
            r.Reach(adpcm ? at + 16 + (size + 1) / 2 : Math.Min(at + size, b.Length));
            string much = $"Sample {number} has more sound than AMPLE reads: at most {r.Limits.MaxSampleBytes} bytes for all samples together. It is silent.";
            r.Issues.Warn("AMP7052", much, new TrackerPlace(ByteOffset: at, Field: $"sample {number}"));
            SampleStorage kept = packed ? SampleStorage.Vorbis : adpcm ? SampleStorage.Adpcm4 : SampleStorage.Delta;
            return sample with { Channels = channels, Source = new SampleSource(kept), Missing = true };
        }

        DecodedSample data;
        if (adpcm)
        {
            source = new SampleSource(SampleStorage.Adpcm4);
            data = SampleCoding.ReadAdpcm(b, at, frames, channels);
        }
        else if (packed)
        {
            source = new SampleSource(SampleStorage.Vorbis);
            VorbisSample? ogg = r.Vorbis(b.Take(at + 4, size - 4), b.U32(at) / (wide ? 2 : 1) / channels);
            r.Reach(at + size);
            if (ogg is null)
            {
                string why = $"Sample {number} is packed as Ogg Vorbis, and there is no decoder for that here: it is silent.";
                r.Issues.Warn("AMP7052", why, new TrackerPlace(ByteOffset: at, Field: $"sample {number}"));
                return sample with { Channels = channels, Source = source, Missing = true };
            }

            channels = ogg.Channels;
            wide = true;
            data = new DecodedSample(ogg.Data, ogg.Data.Length / channels, size, false);
        }
        else
        {
            data = SampleCoding.Read(b, at, frames, channels, wide, source);
        }

        r.Reach(source.Storage == SampleStorage.Adpcm4 ? at + data.Used : Math.Min(at + size, b.Length));
        if (data.Cut) r.CutSample(number, at);
        r.SampleBytes += (long)data.Frames * channels * 2;
        int unit = SampleUnit(type);
        return sample with
        {
            Encoding = wide ? SampleEncoding.Pcm16 : SampleEncoding.Pcm8,
            Channels = channels,
            Frames = data.Frames,
            Data = data.Data,
            Source = source,
            Loop = (type & 3) != 0 && length / unit > 0
                ? r.Loop(number, start / unit, (start + length) / unit, data.Frames, (type & 2) != 0 ? LoopKind.PingPong : LoopKind.Forward) : null,
            Sha256 = Hashing.OfSamples(data.Data),
        };
    }

    // The bytes of a frame, that the loop points of a file count in.
    private static int SampleUnit(int type) => ((type & 16) != 0 ? 2 : 1) * ((type & 32) != 0 ? 2 : 1);
}
