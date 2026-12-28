namespace Ample.Tracker.Playing;

/// <summary>Which options can be played, and their canonical text.</summary>
internal static class OptionRules
{
    /// <summary>The longest render, in frames.</summary>
    private const long MostFrames = 1L << 40;

    private static void Need(bool good, string what)
    {
#pragma warning disable CA2208 // the name of the parameter of the callers
        if (!good) throw new ArgumentException(what, "options");
#pragma warning restore CA2208
    }

    /// <summary>Throws an ArgumentException that names the first option outside its range.</summary>
    internal static void Check(TrackerModule module, TrackerPlayOptions o)
    {
        Need(o.SampleRate >= 8000 && o.SampleRate <= 192000, $"SampleRate {o.SampleRate} is outside 8000 to 192000.");
        Need(o.Sequence >= 0 && o.Sequence < Math.Max(1, module.Sequences.Length), $"The module has no sequence {o.Sequence}.");
        int orders = o.Sequence < module.Sequences.Length ? module.Sequences[o.Sequence].Orders.Length : 0;
        Need(o.StartOrder >= 0 && o.StartOrder < Math.Max(1, orders), $"The sequence has no order {o.StartOrder}.");
        Need(o.StartRow >= 0 && o.StartRow < ModelLimits.Rows, $"StartRow {o.StartRow} is outside 0 to {ModelLimits.Rows - 1}.");
        Need(o.EndOrder >= -1 && o.EndOrder <= orders, $"The sequence has no order {o.EndOrder}.");
        Need(o.EndRow >= 0 && o.EndRow < ModelLimits.Rows, $"EndRow {o.EndRow} is outside 0 to {ModelLimits.Rows - 1}.");
        Need(o.Repeats >= -1 && o.Repeats <= 1_000_000, $"Repeats {o.Repeats} is outside -1 to 1000000.");
        Need(o.MaxFrames >= 1 && o.MaxFrames <= MostFrames, $"MaxFrames {o.MaxFrames} is outside 1 to {MostFrames}.");
        Need(o.TailSeconds >= 0 && o.TailSeconds <= 600, $"TailSeconds {o.TailSeconds} is outside 0 to 600.");
        Need(o.Profile == "auto" || Profiles.Of(o.Profile) is not null, $"There is no profile {o.Profile}.");
        Need(o.StereoSeparation >= 0 && o.StereoSeparation <= 200, $"StereoSeparation {o.StereoSeparation} is outside 0 to 200.");
        Need(o.Ticks is TrackerTicks.Exact or TrackerTicks.OpenMpt, $"Ticks {(int)o.Ticks} is no choice.");
        Need(IsFactor(o.TempoFactor), "TempoFactor is outside 1/4 to 4.");
        Need(IsFactor(o.PitchFactor), "PitchFactor is outside 1/4 to 4.");
        Need(OuterClock.IsPossible(o.TempoMap), "TempoMap has fewer than two points, does not begin at 0 or before it, does not rise or has a stretch that is too long.");
        foreach (int lane in o.LaneOfChannel) Need(lane >= 0 && lane <= Mixer.Lanes, $"LaneOfChannel {lane} is outside 0 to {Mixer.Lanes}.");
        foreach (int lane in o.LaneOfInstrument) Need(lane >= 0 && lane <= Mixer.Lanes, $"LaneOfInstrument {lane} is outside 0 to {Mixer.Lanes}.");
        long frame = 0;
        int channel = 0;
        foreach (TrackerOutsideNote note in o.Notes)
        {
            Need(note.Channel >= 1 && note.Channel <= Score.MostOutside, $"The channel {note.Channel} of a note is outside 1 to {Score.MostOutside}.");
            Need(Math.Abs((long)note.Cents) <= Score.MostCents, $"The bend {note.Cents} of a note is outside -{Score.MostCents} to {Score.MostCents}.");
            Need(note.Frame > frame || (note.Frame == frame && note.Channel >= channel), "Notes are not sorted by frame, then channel.");
            frame = note.Frame;
            channel = note.Channel;
        }
    }

    private static bool IsFactor(Rational factor) => factor.Denominator > 0 && factor.Numerator > 0 && factor.Value >= 0.25 && factor.Value <= 4;

    /// <summary>Everything that changes a sample, as one line of text.</summary>
    internal static string Text(TrackerPlayOptions o)
    {
        List<string> parts =
        [
            $"rate {o.SampleRate}", $"sequence {o.Sequence}", $"from {o.StartOrder}/{o.StartRow}", $"to {o.EndOrder}/{o.EndRow}",
            $"repeats {o.Repeats}", $"most {o.MaxFrames}", $"tail {(int)o.Tail}/{o.TailSeconds}", $"profile {o.Profile}",
            $"read {(int)o.Interpolation}", $"width {o.StereoSeparation}", $"ramp {(int)o.Ramping}", $"seed {SeedText(o)}",
            $"tempo {o.TempoFactor.Numerator}/{o.TempoFactor.Denominator}", $"pitch {o.PitchFactor.Numerator}/{o.PitchFactor.Denominator}",
            $"patterns {(o.PlayPatterns ? 1 : 0)}", $"silent {MaskText(o.SilentInstruments)}", $"muted {MaskText(o.MutedChannels)}",
            $"solo {MaskText(o.SoloChannels)}", $"lanes {Numbers(o.LaneOfChannel)}/{Numbers(o.LaneOfInstrument)}",
        ];
        List<string> notes = [];
        foreach (TrackerOutsideNote note in o.Notes)
        {
            TrackerCell c = note.Cell;
            string bend = note.Cents == 0 ? "" : $" {note.Cents}";
            notes.Add($"{note.Frame} {note.Channel} {(note.Off ? 1 : 0)} {c.Note} {c.Instrument} {(int)c.VolumeCommand} {c.Volume} {(int)c.Effect} {c.Param}{bend}");
        }

        // only when it is chosen: every song from before the choice keeps its text
        if (o.Ticks != TrackerTicks.Exact) parts.Add($"ticks {(int)o.Ticks}");
        parts.Add(notes.Count == 0 ? "notes none" : $"notes {Hashing.OfText(string.Join("\n", notes))}");
        if (!o.TempoMap.IsDefaultOrEmpty) parts.Add($"map {Hashing.OfText(string.Join("\n", o.TempoMap.Select(p => $"{p.Steady} {p.Frame}")))}{(o.TempoMapMovesPitch ? " pitch" : "")}");
        return string.Join("; ", parts);
    }

    private static string Numbers(System.Collections.Immutable.ImmutableArray<int> numbers)
    {
        List<string> parts = [];
        foreach (int number in numbers) parts.Add($"{number}");
        while (parts.Count > 0 && parts[parts.Count - 1] == "0") parts.RemoveAt(parts.Count - 1);
        return string.Join(",", parts);
    }

    //js-skip
    private static string SeedText(TrackerPlayOptions o) => o.Seed.ToString(System.Globalization.CultureInfo.InvariantCulture);

    //js-skip
    private static string MaskText(ulong[] mask)
    {
        List<string> parts = [];
        foreach (ulong word in mask) parts.Add(word.ToString("x", System.Globalization.CultureInfo.InvariantCulture));
        while (parts.Count > 0 && parts[^1] == "0") parts.RemoveAt(parts.Count - 1);
        return string.Join(",", parts);
    }

    //js: function optionRulesSeedText(o) { return BigInt.asUintN(64, BigInt(o.seed)).toString(); }
    //js: function optionRulesMaskText(mask) {
    //js:   const parts = Array.from(mask, (word) => BigInt.asUintN(64, BigInt(word)).toString(16));
    //js:   while (parts.length > 0 && parts.at(-1) === '0') parts.pop();
    //js:   return parts.join(',');
    //js: }
}
