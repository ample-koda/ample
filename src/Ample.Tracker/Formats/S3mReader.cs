// After OpenMPT soundlib/Load_s3m.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Formats;

/// <summary>Reads S3M files.</summary>
internal static class S3mReader
{
    private static readonly int[] ScreamOnly =
    [
        Quirk.St3NoMutedChannels, Quirk.St3EffectMemory, Quirk.St3PortaSample, Quirk.St3VibratoMemory, Quirk.St3PortaAfterArpeggio,
        Quirk.St3OffsetNoInstr, Quirk.ApplyUpperPeriodLimit,
    ];

    private static readonly int[] ImpulseAlso =
    [
        Quirk.PeriodsAreHertz, Quirk.ItRetrigger, Quirk.ItRetrigShort, Quirk.St3SampleSwap, Quirk.ItPortaNoNote, Quirk.ItPortamentoSwapResetsPos,
    ];

    /// <summary>The module, or null with the reason in the issues.</summary>
    internal static TrackerModule? Read(ReadContext r)
    {
        Bytes b = r.File;
        int version = r.Sniff.Dialect == "AMPLE" ? 0 : OldOpenMpt.OfS3m(b);
        CodePage page = version != 0 ? CodePage.Windows : CodePage.Dos;
        int orderCount = b.U16(0x20), instrumentCount = b.U16(0x22), patternCount = b.U16(0x24), flags = b.U16(0x26), made = b.U16(0x28);
        if (b.Length < 0x60 + orderCount + (instrumentCount + patternCount) * 2L) return r.Refuse("AMP7041", "The head of this S3M file is cut off.");
        long instrumentsAt = 0x60 + orderCount, patternsAt = instrumentsAt + instrumentCount * 2L, pansAt = patternsAt + patternCount * 2L;
        long sampleBytes = 0;
        for (int i = 0; i < instrumentCount; i++)
        {
            long at = b.U16(instrumentsAt + i * 2) * 16L;
            if (at > 0 && b.U8(at) == 1) sampleBytes += b.Left(0, b.U32(at + 0x10) * ((b.U8(at + 0x1F) & 2) != 0 ? 2 : 1) * ((b.U8(at + 0x1F) & 4) != 0 ? 2 : 1)) * 2L;
        }

        if (!r.Within(patternCount, orderCount, 32, instrumentCount, 0, patternCount * 2048L, sampleBytes)) return null;
        r.Reach(pansAt);
        List<TrackerCell[]> grids = [];
        int channels = 1;
        bool scream = r.Sniff.Dialect.StartsWith("ScreamTracker", StringComparison.Ordinal), gus = r.Sniff.Profile == "scream-tracker-3-gus", own = r.Sniff.Dialect == "AMPLE";
        for (int p = 0; p < patternCount; p++)
        {
            r.Token.ThrowIfCancellationRequested();
            TrackerCell[] cells = new TrackerCell[2048];
            channels = Math.Max(channels, Grid(r, p, b.U16(patternsAt + p * 2) * 16L, cells));
            grids.Add(cells);
        }

        for (int c = 0; c < 32; c++)
        {
            if (b.U8(0x40 + c) != 255) channels = Math.Max(channels, c + 1);
        }

        if (made < 0x1320 && !own) OldCells(r, grids, made, scream, gus);
        List<TrackerPattern> patterns = [];
        foreach (TrackerCell[] grid in grids)
        {
            TrackerCell[] cells = new TrackerCell[64 * channels];
            for (int row = 0; row < 64; row++)
            {
                for (int c = 0; c < channels; c++) cells[row * channels + c] = grid[row * 32 + c];
            }

            patterns.Add(new TrackerPattern(64, channels, [.. cells]));
        }

        List<TrackerSample> samples = [];
        for (int i = 0; i < instrumentCount; i++)
        {
            r.Token.ThrowIfCancellationRequested();
            samples.Add(Sample(r, i + 1, b.U16(instrumentsAt + i * 2) * 16L, page));
        }

        List<ushort> orders = [];
        for (int i = 0; i < orderCount; i++)
        {
            int order = b.U8(0x60 + i);
            orders.Add(order == 254 ? TrackerSequence.Skip : order == 255 ? TrackerSequence.End : (ushort)order);
        }

        while (orders.Count > 0 && orders[orders.Count - 1] == TrackerSequence.End) orders.RemoveAt(orders.Count - 1);
        List<TrackerExtra> extras = [];
        if (!r.FitOrders(orders, extras, 0x60, 1)) return null;
        r.CheckOrders(orders, patternCount, "it is skipped");
        int master = b.U8(0x33), gain = master & 127, speed = b.U8(0x31), tempo = b.U8(0x32), volume = b.U8(0x30);
        bool stereo = (master & 128) != 0;
        List<TrackerChannel> strips = [];
        for (int c = 0; c < channels; c++) strips.Add(Channel(b, c, stereo || version != 0, scream, pansAt));
        if (b.U8(0x35) == 0xFC) r.Reach(pansAt + 32);
        if (speed == 0 || (speed == 255 && (scream || own))) speed = 6;
        if (tempo < 33) tempo = scream || own ? 125 : 32;
        int loud = master is 2 or 18 ? 32 : gain == 0 ? 48 : Math.Max(gain, 16);
        if (b.U16(0x2A) == 1 && master < 8) loud = Math.Min((master + 1) * 16, 127);
        // the Gravis driver does not look at this volume
        if (gus && !own) loud = 48;
        TrackerProfile rules = Behaviours(r, made);
        TrackerProfile profile = ((flags & 1) != 0 ? Profiles.With(rules, Quirk.St2Vibrato, true) : rules) with
        {
            GlobalVolume = volume == 0 && made < 0x1320 ? 256 : Math.Min(volume, 64) * 4,
            SamplePreAmp = loud,
            Stereo = stereo || version != 0,
            AmigaLimits = (flags & 0x10) != 0,
            FastVolumeSlides = (flags & 0x40) != 0 || made == 0x1300,
        };

        // Scream Tracker has no filters: only later programs mean one with Zxx
        bool filters = own || IsModPlug(r, made) || (made >= 0x2000 && (made >> 12 != 3 || made >= 0x3214));
        if (!r.Sniff.Certain) r.Issues.Note("AMP7049", $"It is not certain which program wrote this file; it is played as {r.Dialect}.", TrackerPlace.None);
        // the version of OpenMPT and the day of Schism Tracker stand there, which is no data of the song
        bool number = version != 0 || made == 0x4FFF;
        if (!b.All(0x36, 8, 0) && !number && !b.Is(0x36, WriterMark.S3m)) extras.Add(new TrackerExtra("S3M reserved", ExtraPlace.Reserved, 0, b.Take(0x36, 8)));
        ModuleDraft d = new ModuleDraft(profile)
        {
            Title = r.Sniff.Title,
            MadeWith = r.MadeWith,
            Macros = filters ? ModuleFacts.Macros : ModuleDraft.Quiet(ModuleFacts.Macros, patterns),
            Tempo = tempo * 10000,
            Speed = speed,
            Version = version,
        };
        d.Channels.AddRange(strips);
        d.Samples.AddRange(samples);
        d.Patterns.AddRange(patterns);
        d.Orders.AddRange(orders);
        d.Extras.AddRange(extras);
        OldOpenMpt.Upgrade(r, d);
        return d.Build();
    }

    // The profile with the behaviours of the program that wrote the file: others than Scream Tracker do not have all its faults.
    private static TrackerProfile Behaviours(ReadContext r, int made)
    {
        TrackerProfile p = Profiles.Of(r.Sniff.Profile)!;
        int kind = made >> 12;
        if (r.Sniff.Dialect == "AMPLE") return p;
        bool schism = kind == 4 && made != 0x4100;
        bool like = IsModPlug(r, made);
        if (kind is 2 or 3 or 4 || like)
        {
            foreach (int quirk in ScreamOnly) p = Profiles.With(p, quirk, false);
        }

        // Schism Tracker writes the day; 0x4FFF says that the days stand elsewhere
        int day = made == 0x4FFF ? r.File.U16(0x36) : made - 0x4050;
        if (kind == 3)
        {
            foreach (int quirk in ImpulseAlso) p = Profiles.With(p, quirk, true);
        }

        if (schism || kind == 3) p = Profiles.With(p, Quirk.S3mLowPeriods, true);
        if (schism && day >= 4201) p = Profiles.With(p, Quirk.PeriodsAreHertz, true);
        if (schism && day >= 2386) p = Profiles.With(p, Quirk.ItRetrigShort, true);
        if (schism || made <= 0x1301) p = Profiles.With(p, Quirk.St3TonePortaWithAdlibNote, false);
        if (kind == 6 || made == 0x4100 || like) p = Profiles.With(p, Quirk.St3LimitPeriod, true);
        return schism && day < 3299 ? p with { SynthPreAmp = 64 } : p;
    }

    // ModPlug and early Schism Trackers call themselves ScreamTracker 3.20.
    private static bool IsModPlug(ReadContext r, int made) => made >> 12 == 1 && r.Sniff.Dialect is "ModPlug Tracker" or "Schism Tracker";

    // Three commands had another meaning before ScreamTracker 3.20: SAx put a channel left or right on a SoundBlaster, O00 had no memory up to
    // 3.01, and PixPlay took Z00 to Z0F for a place between left and right.
    private static void OldCells(ReadContext r, List<TrackerCell[]> grids, int made, bool scream, bool gus)
    {
        int channels = 4, left = 0, right = 0;
        for (int c = 4; c < 32; c++)
        {
            if (r.File.U8(0x40 + c) != 255) channels = c + 1;
        }

        bool pans = true, changed = false;
        foreach (TrackerCell[] grid in grids)
        {
            for (int i = 0; i < grid.Length; i++)
            {
                TrackerCell cell = grid[i];
                if (cell.Effect == TrackerEffect.S3mExtended && (cell.Param & 0xF0) == 0xA0) grid[i] = Side(cell, r.File.U8(0x40 + i % 32) & 127, gus);
                else if (cell.Effect == TrackerEffect.Offset && cell.Param == 0 && scream && made <= 0x1301) grid[i] = cell with { Effect = TrackerEffect.None };
                else if (cell.Effect == TrackerEffect.Macro)
                {
                    if (cell.Param > 15) pans = false;
                    else if (cell.Param < 8) left++;
                    else if (cell.Param > 8) right++;
                }

                changed |= grid[i] != cell;
            }
        }

        if (pans && left + right >= channels && right - left < channels)
        {
            changed = true;
            foreach (TrackerCell[] grid in grids)
            {
                for (int i = 0; i < grid.Length; i++)
                {
                    if (grid[i].Effect == TrackerEffect.Macro) grid[i] = grid[i] with { Effect = TrackerEffect.S3mExtended, Param = (ushort)(grid[i].Param | 0x80) };
                }
            }
        }

        if (changed) r.Issues.Note("AMP7049", "Commands that meant something else in this old version (SAx, O00 or Zxx) stand as what they did then.", TrackerPlace.None);
    }

    private static TrackerCell Side(TrackerCell cell, int type, bool gus)
    {
        int how = cell.Param & 15;
        if (gus || type >= 16 || how > 7) return cell with { Effect = TrackerEffect.None, Param = 0 };
        bool right = (type & 8) != 0, swapped = how is 1 or 3;
        return cell with { Param = (ushort)(how > 3 ? 0x88 : right != swapped ? 0x8C : 0x83) };
    }

    private static TrackerChannel Channel(Bytes b, int index, bool stereo, bool scream, long pansAt)
    {
        int type = b.U8(0x40 + index), kind = type & 127;
        int pan = !stereo || kind >= 16 ? 128 : kind >= 8 ? 204 : 51;
        if (b.U8(0x35) == 0xFC)
        {
            int given = b.U8(pansAt + index);
            if ((given & 32) != 0 && (!scream || kind is < 16 or > 29)) pan = ((given & 15) * 256 + 8) / 15;
        }

        return new TrackerChannel("", pan, 64, false, type >= 128, 0, null, (byte)type);
    }

    // Fills 64 rows of 32 channels; gives the number of channels that hold something.
    private static int Grid(ReadContext r, int number, long at, TrackerCell[] cells)
    {
        Bytes b = r.File;
        if (at == 0) return 1;
        long p = at + 2, end = b.Length;
        int row = 0, channels = 1;
        bool strange = false;
        while (row < 64 && p < end)
        {
            int what = b.U8(p++);
            if (what == 0)
            {
                row++;
                continue;
            }

            int note = 255, instrument = 0, volume = 255, command = 0, param = 0;
            if ((what & 32) != 0)
            {
                note = b.U8(p++);
                instrument = b.U8(p++);
            }

            if ((what & 64) != 0) volume = b.U8(p++);
            if ((what & 128) != 0)
            {
                command = b.U8(p++);
                param = b.U8(p++);
            }

            TrackerCell cell = Cell(note, instrument, volume, command, param);
            strange |= cell.Effect == TrackerEffect.Raw || cell.VolumeCommand == VolumeCommand.Raw;
            channels = Math.Max(channels, (what & 31) + 1);
            cells[row * 32 + (what & 31)] = cell;
        }

        r.Reach(p);
        if (row < 64) r.Issues.Warn("AMP7042", $"Pattern {number} is cut off in row {row}: the rest of it is empty.", new TrackerPlace(ByteOffset: at, Pattern: number, Row: row));
        if (strange) r.Issues.Note("AMP7054", $"Pattern {number} has commands that S3M does not define: they are kept and do nothing.", new TrackerPlace(ByteOffset: at, Pattern: number));
        return channels;
    }

    /// <summary>A cell from its bytes in the file.</summary>
    internal static TrackerCell Cell(int note, int instrument, int volume, int command, int param)
    {
        int key = note == 254 ? TrackerNote.Cut : note < 0xF0 ? Math.Min((note >> 4) * 12 + (note & 15) + 13, 120) : 0;
        VolumeCommand kind = volume is >= 128 and <= 192 ? VolumeCommand.Panning : volume == 255 ? VolumeCommand.None : VolumeCommand.Volume;
        int amount = kind == VolumeCommand.Panning ? volume - 128 : kind == VolumeCommand.None ? 0 : Math.Min(volume, 64);
        TrackerEffect effect = EffectLetters.OfIt(command == 255 ? 0 : command == 28 ? 26 : command);
        if (!EffectLetters.Has(TrackerFormat.S3m, effect)) effect = TrackerEffect.Raw;
        if (effect == TrackerEffect.Raw) param |= command << 8;
        return new TrackerCell((byte)key, (byte)instrument, kind, (ushort)amount, effect, (ushort)param);
    }

    private static TrackerSample Sample(ReadContext r, int number, long at, CodePage page)
    {
        Bytes b = r.File;
        if (at == 0) return TrackerSample.Empty;
        r.Reach(at + 80);
        int type = b.U8(at);
        long rate = b.U32(at + 0x20);
        // Scream Tracker takes the low half of the rate of an FM sound, and no more than 65535 for a sample; a file of AMPLE names it as its maker
        if (r.Sniff.Dialect == "AMPLE" || r.Sniff.Dialect.StartsWith("ScreamTracker", StringComparison.Ordinal)) rate = type == 2 ? rate % 65536 : Math.Min(rate, 65535);
        TrackerSample named = new TrackerSample
        {
            Name = TextCodec.Stop(b, at + 0x30, 28, page),
            FileName = TextCodec.Stop(b, at + 1, 12, page),
            Volume = Math.Min(64, b.U8(at + 0x1C)),
            C5Rate = rate == 0 ? 8363 : (int)Math.Clamp(rate, SampleFit.LowestRate(TrackerFormat.S3m), ModelLimits.Rate),
        };
        if (type is >= 3 and <= 7)
        {
            r.Issues.Warn("AMP7052", $"Sample {number} is a drum of the FM chip, which no program plays: it is silent.", new TrackerPlace(ByteOffset: at, Field: $"sample {number}"));
            return named with { Missing = true };
        }

        if (type == 2) return named with { Encoding = SampleEncoding.Opl, Opl = new OplPatch([.. b.Take(at + 0x10, 12)]) };
        if (type != 1) return named;
        int flags = b.U8(at + 0x1F), channels = (flags & 2) != 0 ? 2 : 1;
        bool wide = (flags & 4) != 0;
        long frames = b.U32(at + 0x10), start = b.U32(at + 0x14), end = b.U32(at + 0x18);
        long from = (b.U8(at + 0x0D) * 65536L + b.U16(at + 0x0E)) * 16;
        if (frames == 0 || from == 0) return named with { Encoding = wide ? SampleEncoding.Pcm16 : SampleEncoding.Pcm8 };
        bool packed = b.U8(at + 0x1E) == 4 && !wide && channels == 1;
        SampleSource source = packed ? new SampleSource(SampleStorage.Adpcm4) : new SampleSource(SampleStorage.Raw, b.U16(0x2A) != 1);
        DecodedSample data = packed ? SampleCoding.ReadAdpcm(b, from, frames, channels) : SampleCoding.Read(b, from, frames, channels, wide, source);
        r.Reach(from + data.Used);
        if (data.Cut) r.CutSample(number, from);
        return named with
        {
            Encoding = wide ? SampleEncoding.Pcm16 : SampleEncoding.Pcm8,
            Channels = channels,
            Frames = data.Frames,
            Data = data.Data,
            Loop = (flags & 1) != 0 && end > 1 ? r.Loop(number, start, end, data.Frames, LoopKind.Forward) : null,
            Source = source,
            Sha256 = Hashing.OfSamples(data.Data),
        };
    }
}
