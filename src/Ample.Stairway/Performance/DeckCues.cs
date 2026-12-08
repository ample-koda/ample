namespace Ample.Stairway.Performance;

/// <summary>A hot cue of a deck (PF19): a name and the bar it starts on (1 is the first bar).</summary>
/// <param name="Name">The name (a section of the song, or "Cue 3").</param>
/// <param name="Bar">The bar.</param>
public sealed record HotCue(string Name, int Bar);

/// <summary>A loop on a deck, in frames of the deck's song: from the start up to (not including) the end.</summary>
/// <param name="Start">The first frame.</param>
/// <param name="End">The frame after the last.</param>
public readonly record struct DeckLoop(long Start, long End)
{
    /// <summary>Gets the length in frames.</summary>
    public long Length => End - Start;

    /// <summary>Where a play position that ran past the end is inside the loop (a position before the end is itself).</summary>
    /// <param name="position">The position.</param>
    /// <returns>The position inside the loop.</returns>
    public long Wrap(long position) => Length <= 0 || position < End ? position : Start + ((position - Start) % Length);
}

/// <summary>
/// The planning of hot cues, loops and beat jumps (PF19): pure, and every answer is on the beat grid of the song (quantised), so the deck's audio side only
/// has to land the frame it gets. The grid starts at frame <c>origin</c> (bar 1, beat 1) and has <c>framesPerBeat</c> frames a beat.
/// </summary>
public static class DeckCues
{
    /// <summary>The most hot cues a deck has.</summary>
    public const int MaxHotCues = 8;

    /// <summary>The lengths an auto loop can have, in beats (1/4 beat to 8 bars of 4/4 as the buttons show them).</summary>
    public static IReadOnlyList<double> LoopBeats { get; } = [0.25, 0.5, 1, 2, 4, 8, 16, 32];

    /// <summary>The hot cues a song gets before the person sets any: one per section, in order, at most <see cref="MaxHotCues"/>.</summary>
    /// <param name="sections">The sections (name and first bar), in any order.</param>
    /// <returns>The cues, sorted by bar, without two on one bar.</returns>
    public static IReadOnlyList<HotCue> FromSections(IEnumerable<(string Name, int Bar)> sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
        List<HotCue> cues = [];
        foreach ((string name, int bar) in sections.Where(s => s.Bar >= 1).OrderBy(s => s.Bar))
        {
            if (cues.Count == MaxHotCues) break;
            if (cues.Count > 0 && cues[^1].Bar == bar) continue;
            cues.Add(new HotCue(string.IsNullOrWhiteSpace(name) ? "Cue " + (cues.Count + 1) : name, bar));
        }

        return cues;
    }

    /// <summary>The frame of the first beat at or after a frame (a press that waits for the beat).</summary>
    /// <param name="frame">The frame.</param>
    /// <param name="origin">The frame of bar 1.</param>
    /// <param name="framesPerBeat">The frames of a beat.</param>
    /// <param name="beats">The grid in beats (1 a beat, 4 a bar of 4/4, 0.5 a half beat).</param>
    /// <returns>The frame on the grid.</returns>
    public static long NextOnGrid(long frame, long origin, double framesPerBeat, double beats = 1)
    {
        double step = Step(framesPerBeat, beats);
        double k = Math.Ceiling(((frame - origin) / step) - 1e-9);
        return origin + (long)Math.Round(k * step);
    }

    /// <summary>The frame of the beat at or before a frame (where a loop starts that is set now).</summary>
    /// <param name="frame">The frame.</param>
    /// <param name="origin">The frame of bar 1.</param>
    /// <param name="framesPerBeat">The frames of a beat.</param>
    /// <param name="beats">The grid in beats.</param>
    /// <returns>The frame on the grid.</returns>
    public static long LastOnGrid(long frame, long origin, double framesPerBeat, double beats = 1)
    {
        double step = Step(framesPerBeat, beats);
        double k = Math.Floor(((frame - origin) / step) + 1e-9);
        return origin + (long)Math.Round(k * step);
    }

    /// <summary>An auto loop of some beats that starts on the beat the deck is in (so it is in time at once) and plays until it is let go.</summary>
    /// <param name="position">Where the deck is.</param>
    /// <param name="origin">The frame of bar 1.</param>
    /// <param name="framesPerBeat">The frames of a beat.</param>
    /// <param name="beats">The length in beats (one of <see cref="LoopBeats"/>, or any positive length).</param>
    /// <returns>The loop.</returns>
    public static DeckLoop AutoLoop(long position, long origin, double framesPerBeat, double beats)
    {
        double length = Math.Max(1, framesPerBeat * Math.Max(1.0 / 64, beats));
        long start = LastOnGrid(position, origin, framesPerBeat, Math.Min(1, Math.Max(1.0 / 64, beats)));
        return new DeckLoop(start, start + (long)Math.Round(length));
    }

    /// <summary>A beat jump: the same place in the beat, some beats later or earlier, never before the start of the song.</summary>
    /// <param name="position">Where the deck is.</param>
    /// <param name="framesPerBeat">The frames of a beat.</param>
    /// <param name="beats">The beats to jump (negative is back; the buttons give ±1, ±4 and ±16).</param>
    /// <returns>The new position.</returns>
    public static long BeatJump(long position, double framesPerBeat, int beats) =>
        Math.Max(0, position + (long)Math.Round(beats * Math.Max(1, framesPerBeat)));

    /// <summary>
    /// The end of a loop roll: while a roll is held the loop is heard but the song goes on underneath, so letting go lands where the song would have been
    /// without the roll (the phrase stays in time).
    /// </summary>
    /// <param name="startedAt">Where the deck was when the roll was pressed.</param>
    /// <param name="heldFrames">How many frames the roll was held.</param>
    /// <returns>The position to go on from.</returns>
    public static long RollReturn(long startedAt, long heldFrames) => startedAt + Math.Max(0, heldFrames);

    private static double Step(double framesPerBeat, double beats) => Math.Max(1, framesPerBeat) * (beats > 0 ? beats : 1);
}
