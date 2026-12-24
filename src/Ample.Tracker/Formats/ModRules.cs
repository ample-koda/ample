// After OpenMPT soundlib/Load_mod.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Formats;

/// <summary>What the cells and the samples of a MOD say about the program that made it. The mark in the file says little: most programs
/// write that of ProTracker.</summary>
internal sealed class ModFacts
{
    /// <summary>Whether every note is one that the Amiga plays: C-4 to B-6.</summary>
    internal bool AmigaNotes { get; private set; } = true;

    /// <summary>The place furthest to the right that a pan effect names, 0 to 255.</summary>
    internal int HighestPan { get; private set; }

    /// <summary>Whether pan effects go from 0 to 127 and not to 255.</summary>
    internal bool SevenBit { get; private set; }

    /// <summary>Whether a pattern changes the sample of a sounding note four times or more.</summary>
    internal bool Swaps { get; private set; }

    /// <summary>How often the filter of the Amiga goes on or off.</summary>
    internal int FilterMoves { get; private set; }

    /// <summary>Whether the cells have no effect that NoiseTracker does not know.</summary>
    internal bool Simple { get; private set; } = true;

    /// <summary>The slowest tempo, 255 when there is none.</summary>
    internal int Slowest { get; private set; } = 255;

    /// <summary>Whether one row sets both the speed and the tempo.</summary>
    internal bool Both { get; private set; }

    /// <summary>Whether a sample has a loop of no length, on which ProTracker hangs.</summary>
    internal bool NoLength { get; private set; }

    /// <summary>Whether a slot without a sample has the full volume.</summary>
    internal bool EmptyLoud { get; private set; }

    /// <summary>Whether a sample is longer than 65,535 bytes.</summary>
    internal bool Long { get; private set; }

    /// <summary>Looks at a sample as its head has it.</summary>
    internal void Sample(int words, int loopWords, int volume)
    {
        if (words > 0 && loopWords == 0) NoLength = true;
        if (words == 0 && volume == 64) EmptyLoud = true;
        if (words * 2 > 65535) Long = true;
    }

    /// <summary>Looks at all cells, as they stand in the file.</summary>
    /// <param name="patterns">The patterns.</param>
    /// <param name="halves">Whether the file has two patterns for each of these.</param>
    internal void Cells(IReadOnlyList<TrackerPattern> patterns, bool halves)
    {
        bool left = false, wide = false, filter = false;
        foreach (TrackerPattern p in patterns)
        {
            int[] last = new int[p.Channels], changes = new int[p.Channels];
            int breaks = 0;
            for (int row = 0; row < p.Rows; row++)
            {
                bool speed = false, tempo = false;
                for (int c = 0; c < p.Channels; c++)
                {
                    TrackerCell cell = p.Cells[row * p.Channels + c];
                    int param = cell.Param;
                    if (cell.Note != 0 && (cell.Note < FlavourRules.LowPaula || cell.Note > FlavourRules.HighPaula)) AmigaNotes = Simple = false;
                    if (cell.Effect is TrackerEffect.Tremolo or TrackerEffect.Panning8 or TrackerEffect.Offset or TrackerEffect.Tempo) Simple = false;
                    if (cell.Effect == TrackerEffect.PatternBreak && ++breaks > 1) Simple = false;
                    if (cell.Effect == TrackerEffect.Panning8)
                    {
                        HighestPan = Math.Max(HighestPan, param);
                        left |= param < 0x80;
                        wide |= param > 0x8F && param != 0xA4;
                    }
                    else if (cell.Effect == TrackerEffect.ModExtended)
                    {
                        if (param > 1) Simple = false;
                        if (param >> 4 == 8) HighestPan = Math.Max(HighestPan, (param & 15) << 4);
                        bool on = (param & 1) == 0;
                        if (param < 16 && on != filter)
                        {
                            filter = on;
                            FilterMoves++;
                        }
                    }
                    else if (cell.Effect == TrackerEffect.Tempo)
                    {
                        tempo = true;
                        Slowest = Math.Min(Slowest, param);
                    }

                    speed |= cell.Effect == TrackerEffect.Speed;
                    if (cell.Note != 0) changes[c] = 0;
                    else if (cell.Instrument != 0 && !halves && last[c] != 0 && last[c] != cell.Instrument && ++changes[c] >= 4) Swaps = true;
                    if (cell.Instrument != 0) last[c] = cell.Instrument;
                }

                if (speed && tempo) Both = true;
            }
        }

        SevenBit = left && !wide && HighestPan >= ModRules.Panned;
    }
}

/// <summary>Which rules hold for a MOD, and what they make of its cells. The reader and the writer ask the same: a MOD has no place for a
/// name of its rules, so a file gets those that a reader finds.</summary>
internal static class ModRules
{
    /// <summary>From this place on the pan effects are meant; below it they are marks in the time of a demo.</summary>
    internal const int Panned = 0x30;

    /// <summary>The restart byte of ScreamTracker, for which loops do not play the sample whole first.</summary>
    internal const int NoRestart = 127;

    /// <summary>The mark of a file with 31 samples.</summary>
    internal static string Mark(string profile, int channels, int patterns)
    {
        if (profile == "startrekker" && channels == 8 && patterns <= 64) return "FLT8";
        if (profile == "startrekker" && channels == 4) return "FLT4";
        if (channels == 4 && profile != "mod-pc") return patterns > 64 ? "M!K!" : "M.K.";
        return Foundations.Num.Text(channels) + (channels < 10 ? "CHN" : "CH");
    }

    /// <summary>The restart byte that says the same as a song.</summary>
    internal static int Restart(int order, int channels, bool wholeFirst) => order > 0 ? order : channels == 4 && !wholeFirst ? NoRestart : 0;

    private static bool IsNoise(string mark) => mark is "N.T." or "M&K!" or "FEST";

    private static bool IsNumbered(string mark, int channels) =>
        mark == "WARD" || (mark.Length > 0 && mark[0] is >= '1' and <= '9' && mark.IndexOf('C', StringComparison.Ordinal) > 0) || (mark == "M.K." && channels == 8);

    /// <summary>The profile of a file with 31 samples.</summary>
    /// <param name="name">Its name, by the mark.</param>
    /// <param name="mark">The mark.</param>
    /// <param name="channels">The channels.</param>
    /// <param name="restart">The restart byte.</param>
    /// <param name="f">What the file has.</param>
    internal static TrackerProfile Of(string name, string mark, int channels, int restart, ModFacts f)
    {
        bool numbered = IsNumbered(mark, channels), amiga = f.AmigaNotes && !numbered && (name == "startrekker" || f.FilterMoves < 7);
        bool strict = mark is "M.K." or "M!K!" or "PATT" && f.AmigaNotes && !f.NoLength, pans = f.HighestPan >= Panned;
        TrackerProfile p = Profiles.Of(name)!;
        p = p with
        {
            AmigaLimits = strict,
            SamplePreAmp = ModReader.Gain(channels),
            Resampling = amiga ? ResamplingChoice.Amiga : ResamplingChoice.Default,
            Ramp = amiga ? RampLaw.None : RampLaw.Standard,
        };
        p = Profiles.With(Profiles.With(p, Quirk.ModSampleSwap, strict || f.Swaps), Quirk.ModOutOfRangeNoteDelay, strict);
        p = Profiles.With(Profiles.With(p, Quirk.ModTempoSecondTick, strict), Quirk.PtOffset, strict);
        p = Profiles.With(Profiles.With(p, Quirk.PtArpeggioWrap, strict), Quirk.PtNoTick0Vibrato, strict);
        p = Profiles.With(Profiles.With(p, Quirk.ModIgnorePanning, (strict && !pans) || mark[1] == '\0'), Quirk.ModOneShotLoops, strict && !pans && restart != NoRestart);
        return Profiles.With(p, Quirk.Ft2ModTremoloRampWaveform, numbered || mark is "M.K." or "M!K!");
    }

    /// <summary>Whether NoiseTracker made the file, by its mark or by what it does not have.</summary>
    internal static bool IsNoiseTracker(string mark, ModFacts f) => IsNoise(mark) || (mark == "M.K." && f.Simple && !f.EmptyLoud && !f.Long);

    /// <summary>A cell as the program that made the file meant it.</summary>
    internal static TrackerCell Meant(TrackerCell c, string profile, string mark, ModFacts f, bool noise)
    {
        if (profile == "startrekker")
        {
            // E is a program of its own there, and there is no tempo: the slowest speed is 31
            if (c.Effect == TrackerEffect.ModExtended) return c with { Effect = TrackerEffect.None, Param = 0 };
            if (c.Effect == TrackerEffect.Tempo) return c with { Effect = TrackerEffect.Speed, Param = 31 };
        }

        // a break of NoiseTracker always goes to the first row
        if (noise && c.Effect == TrackerEffect.PatternBreak) return c with { Param = 0 };
        if (mark is "M&K!" or "FEST" && c.Effect == TrackerEffect.Tremolo) return c with { Effect = TrackerEffect.Raw, Param = (ushort)(0x700 | c.Param) };
        if (IsNoise(mark) || !f.SevenBit || c.Effect != TrackerEffect.Panning8) return c;
        return c.Param == 0xA4 ? c with { Effect = TrackerEffect.S3mExtended, Param = 0x91 } : c with { Param = (ushort)Math.Min(c.Param * 2, 255) };
    }

    /// <summary>All patterns as the program that made the file meant them.</summary>
    /// <param name="patterns">The patterns, which are changed.</param>
    /// <param name="profile">The name of the profile.</param>
    /// <param name="mark">The mark.</param>
    /// <param name="f">What the file has.</param>
    /// <returns>Where the first cell stands that was changed, or null.</returns>
    internal static TrackerPlace? Mean(List<TrackerPattern> patterns, string profile, string mark, ModFacts f)
    {
        TrackerPlace? first = null;
        bool noise = IsNoiseTracker(mark, f);
        for (int n = 0; n < patterns.Count; n++)
        {
            TrackerPattern p = patterns[n];
            TrackerCell[]? cells = null;
            for (int i = 0; i < p.Cells.Length; i++)
            {
                TrackerCell made = Meant(p.Cells[i], profile, mark, f, noise);
                if (made == p.Cells[i]) continue;
                if (cells is null) cells = [.. p.Cells];
                cells[i] = made;
                if (first is null) first = new TrackerPlace(Pattern: n, Row: i / p.Channels, Channel: i % p.Channels + 1);
            }

            if (cells is not null) patterns[n] = p with { Cells = [.. cells] };
        }

        return first;
    }

    /// <summary>Whether the tempo effects are speeds, because the song would last over 8 minutes and is shorter that way.</summary>
    internal static bool IsByScreen(string mark, ModFacts f, IReadOnlyList<TrackerPattern> patterns, IReadOnlyList<ushort> orders)
    {
        if (mark is not "M.K." and not "M!K!" || f.Slowest >= 100 || f.Both || f.Long) return false;
        double seconds = Seconds(patterns, orders, false);
        return seconds >= 480 && Seconds(patterns, orders, true) < seconds;
    }

    // The length of the song by its orders, speeds and breaks; loops and jumps back do not count.
    private static double Seconds(IReadOnlyList<TrackerPattern> patterns, IReadOnlyList<ushort> orders, bool screen)
    {
        double seconds = 0;
        int speed = 6, tempo = 125, start = 0;
        foreach (ushort number in orders)
        {
            if (number == TrackerSequence.End) break;
            if (number >= patterns.Count) continue;
            TrackerPattern p = patterns[number];
            int next = 0;
            for (int row = start; row < p.Rows; row++)
            {
                bool leave = false;
                for (int c = 0; c < p.Channels; c++)
                {
                    TrackerCell cell = p.Cells[row * p.Channels + c];
                    if (cell.Effect == TrackerEffect.Speed && cell.Param > 0) speed = cell.Param;
                    if (cell.Effect == TrackerEffect.Tempo && screen) speed = cell.Param;
                    else if (cell.Effect == TrackerEffect.Tempo) tempo = cell.Param;
                    if (cell.Effect == TrackerEffect.PatternBreak)
                    {
                        leave = true;
                        next = Math.Min(63, (cell.Param >> 4) * 10 + (cell.Param & 15));
                    }

                    if (cell.Effect == TrackerEffect.PositionJump) leave = true;
                }

                seconds += speed * 2.5 / tempo;
                if (leave) break;
            }

            start = next;
        }

        return seconds;
    }
}
