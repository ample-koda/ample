// After OpenMPT soundlib/Load_mod.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
using Ample.Tracker.Playing;

namespace Ample.Tracker.Formats;

/// <summary>Reads MOD files, with 31 or 15 samples.</summary>
internal static class ModReader
{
    /// <summary>The notes that a MOD can hold start here: the first entry of Tables.ModPeriods.</summary>
    internal const int FirstNote = 25;

    /// <summary>The module, or null with the reason in the issues.</summary>
    internal static TrackerModule? Read(ReadContext r)
    {
        ModHeader? header = ModHeader.Of(r.File);
        if (header is null) return r.Refuse("AMP7041", "The head of this MOD file is damaged.");
        Bytes b = header.File;
        int channels = header.Channels, stored = header.Halves ? channels / 2 : channels;
        int length = Orders(b, header.SongAt), restart = b.U8(header.SongAt + 1), parts = header.Patterns(stored);
        long patternBytes = 256L * stored, sampleBytes = 0;
        ModFacts facts = new ModFacts();
        for (int i = 0; i < header.Samples; i++)
        {
            int words = b.U16Be(20 + i * 30 + 22);
            facts.Sample(words, b.U16Be(20 + i * 30 + 28), b.U8(20 + i * 30 + 25));
            sampleBytes += words * 2L;
        }

        if (header.Halves) parts += parts % 2;
        int patterns = header.Halves ? parts / 2 : parts;
        if (!r.Within(patterns, 256, channels, header.Samples, 0, patterns * 64L * channels, Math.Min(sampleBytes, b.Length) * 2)) return null;

        List<RawPeriod> periods = [];
        List<TrackerPattern> made = [];
        for (int p = 0; p < patterns; p++)
        {
            r.Token.ThrowIfCancellationRequested();
            made.Add(Pattern(r, header, p, periods));
        }

        long at = header.PatternsAt + parts * patternBytes;
        r.Reach(at);
        List<ushort> orders = [];
        for (int i = 0; i < length; i++)
        {
            int order = b.U8(header.SongAt + 2 + i);
            bool mark = order >= Math.Max(parts, 254);
            orders.Add(mark ? order == 255 ? TrackerSequence.End : TrackerSequence.Skip : (ushort)(header.Halves ? order / 2 : order));
        }

        r.CheckOrders(orders, patterns, "it is skipped");
        facts.Cells(made, header.Halves);
        TrackerProfile profile = Profile(r, header, facts, made, orders, restart);
        bool whole = header.Mark == "M.K." && facts.AmigaNotes && !facts.EmptyLoud;
        List<TrackerSample> samples = [];
        for (int i = 0; i < header.Samples; i++)
        {
            r.Token.ThrowIfCancellationRequested();
            samples.Add(header.Samples == 15 ? OldSample(r, i, at) : Sample(r, header, profile, i, at, whole));
            at += Size(b, i);
            if (samples[i].Source.Storage == SampleStorage.Adpcm4) at = r.End;
        }

        List<TrackerChannel> strips = [];
        for (int c = 0; c < channels; c++) strips.Add(new TrackerChannel("", c % 4 is 0 or 3 ? 0 : 256));
        int tempo = 1250000, back = 0;
        if (header.Samples == 15)
        {
            int slow = OldSoundTracker.Tempo(b);
            if (slow != 120) tempo = (int)Math.Clamp(Math.Floor(709379.0 * 2.5 / ((240 - slow) * 122.0) * 10000 + 0.5), 320000, 5000000);
        }
        else if (restart < length && (restart != 120 || channels != 4))
        {
            back = restart;
        }

        return new TrackerModule
        {
            Title = TextCodec.Field(b, 0, 20, CodePage.Latin1),
            MadeWith = r.MadeWith,
            Profile = profile,
            Channels = [.. strips],
            Samples = [.. samples],
            Patterns = [.. made],
            Sequences = [new TrackerSequence("", [.. orders], back, tempo, 6)],
            RawPeriods = [.. periods],
        };
    }

    // The bytes of a sample; a length of one word says that there is none.
    private static int Size(Bytes b, int index)
    {
        int words = b.U16Be(20 + index * 30L + 22);
        return words == 1 ? 0 : words * 2;
    }

    /// <summary>The gain of the samples: a file does not say it, and more channels are together louder.</summary>
    internal static int Gain(int channels) => Math.Clamp(256 / Math.Max(1, channels), 32, 128);

    // The orders that play. A file that says none has them up to the last one that is not 0.
    private static int Orders(Bytes b, long at)
    {
        int count = b.U8(at);
        if (count > 0) return Math.Min(count, 128);
        count = 128;
        while (count > 1 && b.U8(at + 1 + count) == 0) count--;
        return count;
    }

    /// <summary>The note whose period is the nearest to one of a MOD file.</summary>
    internal static int NoteOf(int period)
    {
        int best = 0;
        for (int i = 1; i < Tables.ModPeriods.Length; i++)
        {
            if (Math.Abs(Tables.ModPeriods[i] - period) < Math.Abs(Tables.ModPeriods[best] - period)) best = i;
        }

        return best + FirstNote;
    }

    /// <summary>The period of a note in a MOD file; 0 when the table does not hold it.</summary>
    internal static int PeriodOf(int note) => note >= FirstNote && note < FirstNote + Tables.ModPeriods.Length ? Tables.ModPeriods[note - FirstNote] : 0;

    /// <summary>A cell from its bytes in the file.</summary>
    internal static TrackerCell Cell(int period, int instrument, int command, int param) =>
        new TrackerCell((byte)(period == 0 ? 0 : NoteOf(period)), (byte)instrument, VolumeCommand.None, 0, EffectLetters.OfXm(command, param), (ushort)param);

    private static TrackerPattern Pattern(ReadContext r, ModHeader header, int number, List<RawPeriod> periods)
    {
        Bytes b = header.File;
        int channels = header.Channels, stored = header.Halves ? channels / 2 : channels;
        TrackerCell[] cells = new TrackerCell[64 * channels];
        long size = 256L * stored, from = header.PatternsAt + number * size * (header.Halves ? 2 : 1);
        for (int row = 0; row < 64; row++)
        {
            for (int c = 0; c < channels; c++)
            {
                long at = from + (c / stored) * size + (row * stored + c % stored) * 4;
                int b0 = b.U8(at), period = ((b0 & 15) << 8) | b.U8(at + 1), b2 = b.U8(at + 2), param = b.U8(at + 3);
                int note = period == 0 ? 0 : NoteOf(period), instrument = (b0 & 16) | (b2 >> 4), command = b2 & 15;
                if ((period != 0 && PeriodOf(note) != period) || (b0 & 0xE0) != 0) periods.Add(new RawPeriod(number, row, c + 1, period | ((b0 & 0xE0) << 8)));
                cells[row * channels + c] = header.Program is null ? Cell(period, instrument, command, param) : header.Program.Cell(period, instrument, command, param);
            }
        }

        if (from + size > b.Length)
        {
            r.Issues.Warn("AMP7042", $"Pattern {number} is cut off: the file ends in it, and the rest of it is empty.", new TrackerPlace(ByteOffset: from, Pattern: number));
        }

        return new TrackerPattern(64, channels, [.. cells]);
    }

    private static TrackerSample Sample(ReadContext r, ModHeader header, TrackerProfile profile, int index, long at, bool whole)
    {
        Bytes b = header.File;
        long head = 20 + index * 30L;
        int size = b.U16Be(head + 22) * 2, start = b.U16Be(head + 26) * 2, length = b.U16Be(head + 28) * 2, finetune = b.U8(head + 24) & 15;
        if (length > 2 && start + length > size && start / 2 + length <= size) start /= 2;
        if (size == 2) size = 0;
        bool noise = header.Mark is "M&K!" or "FEST";
        SampleSource source = new(header.Steps ? SampleStorage.Delta : SampleStorage.Raw);
        DecodedSample data;
        int frames = size;
        if (size > 0 && !header.Steps && b.Is(at, "ADPCM"))
        {
            source = new SampleSource(SampleStorage.Adpcm4);
            data = SampleCoding.ReadAdpcm(b, at + 5, size, 1);
            r.Reach(at + 5 + data.Used);
        }
        else
        {
            // a loop that ends behind its sample plays on into the next one, which stood right behind it in the memory of the Amiga
            if (whole && size > 4 && length >= 4) frames = Math.Max(size, start + length);
            if (frames > size) frames = Math.Max(size, b.Left(at, frames));
            data = SampleCoding.Read(b, at, frames, 1, false, source);
            r.Reach(at + Math.Min(data.Used, size));
        }

        if (data.Cut) r.CutSample(index + 1, at);
        TrackerLoop? loop = null;

        // two or four words at the start of four channels are the mark for "no loop" of some programs
        bool tiny = header.Channels == 4 && start == 0 && length <= 8 && frames > length;
        if (length > 2 && frames > 0 && !tiny)
        {
            loop = r.Loop(index + 1, start, (long)start + length, data.Frames, LoopKind.Forward);
            if (loop is not null)
            {
                TrackerLoop found = loop.Value;
                bool first = found.Start == 0 && found.End < data.Frames && profile.Quirks.Has(Quirk.ModOneShotLoops);
                loop = found.End - found.Start < 4 ? null : found with { OneShotFirst = first };
            }
        }

        return new TrackerSample
        {
            Name = TextCodec.Field(b, head, 22, CodePage.Latin1),
            Frames = data.Frames,
            Data = data.Data,
            C5Rate = FormatConversion.ModRate(profile.Name),
            Finetune = (sbyte)(noise ? -(finetune + 1) / 2 : finetune > 7 ? finetune - 16 : finetune),
            Volume = Math.Min(64, b.U8(head + 25)),
            Loop = loop,
            Source = source,
            Sha256 = Hashing.OfSamples(data.Data),
        };
    }

    // The oldest programs count the start of a loop in bytes, and never play what stands before it.
    private static TrackerSample OldSample(ReadContext r, int index, long at)
    {
        Bytes b = r.File;
        long head = 20 + index * 30L;
        int size = Size(b, index), start = b.U16Be(head + 26), length = b.U16Be(head + 28) * 2;
        bool loops = size > 0 && length >= 4 && (start > 0 || length > 8 || size <= length);
        int end = Math.Min(start + length, size);
        if (start >= end || end - start < 4) loops = false;
        if (!loops) start = 0;
        SampleSource source = new(SampleStorage.Raw);
        DecodedSample data = SampleCoding.Read(b, at + start, size - start, 1, false, source);
        r.Reach(at + start + data.Used);
        if (data.Cut) r.CutSample(index + 1, at);
        TrackerLoop? loop = null;
        if (loops) loop = r.Loop(index + 1, 0, end - start, data.Frames, LoopKind.Forward);
        return new TrackerSample
        {
            Name = TextCodec.Field(b, head, 22, CodePage.Latin1),
            Frames = data.Frames,
            Data = data.Data,
            C5Rate = FormatConversion.ModRate("soundtracker-15"),
            Volume = Math.Min(64, b.U8(head + 25)),
            Loop = loop,
            Source = source,
            Sha256 = Hashing.OfSamples(data.Data),
        };
    }

    // Which program's rules hold: the mark says a little, the cells and the samples say the rest. The cells get the effects that they
    // had there.
    private static TrackerProfile Profile(ReadContext r, ModHeader header, ModFacts facts, List<TrackerPattern> patterns, List<ushort> orders, int restart)
    {
        if (header.Samples == 15)
        {
            r.Issues.Note("AMP7049", $"This file has no mark; its data looks like {header.MadeWith}.", TrackerPlace.None);
            Silent(r, patterns, "The volume slides that go on by themselves");
            return Profiles.Of(header.Profile)! with { SamplePreAmp = 64 };
        }

        string name = header.Channels == 8 && header.Mark == "M.K." ? "mod-pc" : header.Profile;
        TrackerPlace? changed = ModRules.Mean(patterns, name, header.Mark, facts);
        if (changed is not null)
        {
            r.Issues.Note("AMP7049", "The effects of this module are those of an older program than its mark says: some mean something else, or nothing.", changed.Value);
        }

        Silent(r, patterns, "The long arpeggios of His Master's Noise");
        if (ModRules.IsByScreen(header.Mark, facts, patterns, orders))
        {
            name = "protracker-vblank";
            string why = "The tempo commands of this module would make it last over 8 minutes, so they are read as speeds (VBlank timing)."
                + " The profile protracker-2.3 reads them as tempos.";
            r.Issues.Note("AMP7049", why, TrackerPlace.None);
        }

        return ModRules.Of(name, header.Mark, header.Channels, restart, facts);
    }

    // An effect that no other program has is kept in the cell, and does nothing.
    private static void Silent(ReadContext r, List<TrackerPattern> patterns, string what)
    {
        for (int n = 0; n < patterns.Count; n++)
        {
            TrackerPattern p = patterns[n];
            for (int i = 0; i < p.Cells.Length; i++)
            {
                if (p.Cells[i].Effect != TrackerEffect.Raw) continue;
                r.Issues.Warn("AMP7049", $"{what} are not played by AMPLE; the cells keep them.", new TrackerPlace(Pattern: n, Row: i / p.Channels, Channel: i % p.Channels + 1));
                return;
            }
        }
    }
}
