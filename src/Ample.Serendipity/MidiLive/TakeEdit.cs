using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>What of a take is kept, and how. The take itself keeps the timing it was played with.</summary>
internal sealed record TakeChoice
{
    /// <summary>Gets the lap that is kept, or null for all of them on top of each other.</summary>
    public int? Lap { get; init; }

    /// <summary>Gets the first bar that is kept, counted from the first bar of the take.</summary>
    public int FromBar { get; init; }

    /// <summary>Gets the bar after the last one that is kept.</summary>
    public int ToBar { get; init; } = int.MaxValue;

    /// <summary>Gets the grid of the quantize in beats; 0 is off.</summary>
    public double Grid { get; init; }

    /// <summary>Gets how far a note goes to the grid, 0 (as played) to 1 (on it).</summary>
    public double Strength { get; init; } = 1;

    /// <summary>Gets the swing in percent of a step, 0 to 60 (the swing of the language).</summary>
    public int Swing { get; init; }
}

/// <summary>A note that is written into a clip.</summary>
/// <param name="Start">The start in beats.</param>
/// <param name="Length">The length in beats.</param>
/// <param name="Pitch">The pitch.</param>
/// <param name="Velocity">The velocity.</param>
/// <param name="Marks">Its marks (the pressure), or empty.</param>
/// <param name="PressureError">How far the written pressure is from the played one at most, in percent.</param>
internal sealed record KeptNote(double Start, double Length, int Pitch, int Velocity, string Marks = "", double PressureError = 0)
{
    /// <summary>Gets the note for a drawing.</summary>
    public ToolNote Drawn => new(Start, Length, Pitch, Velocity);
}

/// <summary>A controller that is written into a clip.</summary>
/// <param name="Number">The controller, or <see cref="TakeLane.Bend"/>.</param>
/// <param name="Initial">The value at the start of the range.</param>
/// <param name="Points">The moves inside the range (beat, value as MIDI has it).</param>
internal sealed record KeptLane(int Number, int Initial, IReadOnlyList<(double Beat, int Value)> Points);

/// <summary>What goes into one clip.</summary>
/// <param name="Target">Melody or drums.</param>
/// <param name="Block">The block it was played on, or null.</param>
/// <param name="Notes">The notes.</param>
/// <param name="Lanes">The controllers.</param>
/// <param name="From">The first beat of the range.</param>
/// <param name="To">The beat after the range.</param>
/// <param name="InSong">Whether the beats are places in the song.</param>
internal sealed record KeptPart(
    LiveTarget Target, string? Block, IReadOnlyList<KeptNote> Notes, IReadOnlyList<KeptLane> Lanes, double From, double To, bool InSong)
{
    /// <summary>Gets a value indicating whether these are the hits on the sound files of the pads, apart from the General MIDI drums beside them (<see cref="TakeWriter.Split"/>).</summary>
    public bool Own { get; init; }

    /// <summary>Gets what sounded from its first note on, or null when the take does not say it.</summary>
    public TakenSound? Sound { get; init; }

    /// <summary>Gets what it was played on, for a person.</summary>
    public string? PlayedOn => Sound?.Block is { } played ? (Sound.SetSong is { } set ? $"{played} of {System.IO.Path.GetFileNameWithoutExtension(set)}" : played) : Sound?.Name ?? Block;
}

/// <summary>The choices after a recording: the layer, the bars, the quantize. Pure.</summary>
internal static class TakeEdit
{
    private const double Micro = 1_000_000;

    /// <summary>What a choice keeps of a take.</summary>
    /// <param name="take">The take.</param>
    /// <param name="choice">The choice.</param>
    /// <returns>A part per clip; a target without notes in the range is left out.</returns>
    public static IReadOnlyList<KeptPart> Keep(Take take, TakeChoice choice)
    {
        int fromBar = Math.Clamp(choice.FromBar, 0, take.Bars - 1), toBar = Math.Clamp(choice.ToBar, fromBar + 1, take.Bars);
        double from = (take.FirstBar + fromBar) * take.BeatsPerBar, to = (take.FirstBar + toBar) * take.BeatsPerBar;
        double shift = take.InSong ? 0 : from;   // a free take begins at the start of its clip
        List<KeptPart> parts = [];
        foreach (TakePart part in take.Parts)
        {
            List<KeptNote> notes = [];
            foreach (TakeNote n in part.Notes.Where(n => choice.Lap is not { } lap || n.Lap == lap))
            {
                (double start, double length) = Quantized(n.Start, n.Length, choice);
                if (take.Loops && start >= take.LoopTo - 1e-9 && n.Start < take.LoopTo) start = take.LoopFrom;   // just ahead of the first beat of the next lap
                if (start < from - 1e-9 || start >= to - 1e-9) continue;
                (string marks, double error) = Pressure(n.Press);
                notes.Add(new KeptNote(Round(start - shift), Round(Math.Min(length, to - start)), n.Pitch, n.Velocity, marks, error));
            }

            if (notes.Count == 0) continue;
            notes = [.. notes.OrderBy(n => n.Start).ThenBy(n => n.Pitch)];
            List<KeptLane> lanes = [.. part.Lanes.Select(l => Lane(l, choice.Lap, from, to, shift)).OfType<KeptLane>()];
            parts.Add(new KeptPart(part.Target, part.Block, notes, lanes, from - shift, to - shift, take.InSong) { Sound = part.Sound });
        }

        return parts;
    }

    /// <summary>The knobs of the bars and the lap that are kept, with the timing they were turned with: a grid is for notes.</summary>
    /// <param name="take">The take.</param>
    /// <param name="choice">The choice.</param>
    /// <returns>The lanes; a knob that was not turned there is left out.</returns>
    public static IReadOnlyList<KnobLane> KeepKnobs(Take take, TakeChoice choice)
    {
        int fromBar = Math.Clamp(choice.FromBar, 0, take.Bars - 1), toBar = Math.Clamp(choice.ToBar, fromBar + 1, take.Bars);
        double from = (take.FirstBar + fromBar) * take.BeatsPerBar, to = (take.FirstBar + toBar) * take.BeatsPerBar;
        return [.. take.Knobs
            .Select(l => l with { Points = [.. l.Points.Where(p => (choice.Lap is not { } lap || p.Lap == lap) && p.Beat >= from - 1e-9 && p.Beat < to - 1e-9)] })
            .Where(l => l.Points.Count > 0)];
    }

    /// <summary>
    /// A start and a length on the grid: the start goes to the nearest place of the (swung) grid by the strength, the length to whole steps, at least one, by
    /// the same strength. Full strength without swing is <see cref="VirtualKeys.Quantize"/>.
    /// </summary>
    /// <param name="start">The start in beats.</param>
    /// <param name="length">The length in beats.</param>
    /// <param name="choice">The grid, the strength and the swing.</param>
    /// <returns>The start and the length.</returns>
    public static (double Start, double Length) Quantized(double start, double length, TakeChoice choice)
    {
        double strength = Math.Clamp(double.IsFinite(choice.Strength) ? choice.Strength : 1, 0, 1);
        if (!(choice.Grid > 0) || strength == 0) return (start, length);
        long step = (long)Math.Round(choice.Grid * Micro);
        long near = (long)Math.Round(start / choice.Grid, MidpointRounding.AwayFromZero);
        double best = Place(near);
        foreach (long k in new[] { near - 1, near + 1 })
        {
            if (Math.Abs(Place(k) - start) < Math.Abs(best - start) - 1e-9) best = Place(k);
        }

        double steps = Math.Max(1, Math.Round(length / choice.Grid, MidpointRounding.AwayFromZero)) * choice.Grid;
        return (start + ((best - start) * strength), length + ((steps - length) * strength));

        double Place(long k) => ((k * step) + Swing.Offset(step, k, choice.Swing * 100)) / Micro;
    }

    /// <summary>The marks for the pressure on a note (<c>;pressure=</c> or <c>;pressurecurve=</c>), thinned as the import of a MIDI file does.</summary>
    /// <param name="press">The pressure.</param>
    /// <returns>The marks, or empty, and how far they are from what was played at most (percent).</returns>
    public static (string Marks, double Error) Pressure(IReadOnlyList<TakePress> press)
    {
        if (press.All(p => p.Value <= 0)) return (string.Empty, 0);
        List<(long Micro, int Value)> points = [];
        if (press[0].Beat > 0) points.Add((0, 0));   // it was struck without pressure
        points.AddRange(press.Select(p => ((long)Math.Round(Math.Max(0, p.Beat) * 1000) * 1000, NoteCurves.Percent(p.Value))).Where(p => p.Item1 <= NoteCurves.MaxMicro));
        if (points.Count == 0) return (string.Empty, 0);
        List<(long Micro, int Value)> kept = NoteCurves.Reduce(points, 1);
        double error = NoteCurves.LargestError(points, kept);
        if (kept.Count > 1) return (";pressurecurve=" + NoteCurves.Format(kept), error);
        return (kept[0].Value > 0 ? ";pressure=" + kept[0].Value.ToString(CultureInfo.InvariantCulture) : string.Empty, error);
    }

    // the moves of one lap inside the range; of all laps the last one that moved the controller
    private static KeptLane? Lane(TakeLane lane, int? lap, double from, double to, double shift)
    {
        int own = lap ?? (lane.Points.Count > 0 ? lane.Points.Max(p => p.Lap) : 0);
        int initial = lane.Initial;
        List<(double Beat, int Value)> points = [];
        foreach (TakePoint p in lane.Points)
        {
            if (p.Lap > own || (p.Lap == own && p.Beat >= to)) break;
            if (p.Lap < own || p.Beat <= from) initial = p.Value;
            else points.Add((p.Beat - shift, p.Value));
        }

        bool rests = points.Count == 0 && (TakeLane.Rest(lane.Number) is not { } rest || rest == initial);
        return rests ? null : new KeptLane(lane.Number, initial, points);
    }

    private static double Round(double beats) => Math.Max(0, Math.Round(beats, 3));
}
