using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// Where the steps and the notes of a sequence are in the take. A pattern counts its bars in one meter: the song's from ample 4 on, four quarters before
/// (<see cref="SequencerMeter"/>). In a song with later tempos or meters each bar of the sequence is the bar of the song it plays in: a step or a note past the line of a
/// shorter bar is cut off, and in a longer bar the rest of the bar is silent.
/// </summary>
/// <param name="r">The request.</param>
/// <param name="meter">The bar of the patterns in quarters, as a fraction.</param>
internal readonly struct SeqClock(RenderRequest r, (long Quarters, long Over) meter)
{
    private readonly long micro = meter.Quarters * NotePipeline.Beat / meter.Over;

    /// <summary>Gets how many bars the block plays.</summary>
    public int Bars => r.Span?.Bars ?? r.BarCount;

    /// <summary>The first frame of a bar.</summary>
    /// <param name="bar">The bar of the take, from 0.</param>
    /// <returns>The frame.</returns>
    public int BarStart(int bar) => r.Span is { } span ? (int)span.Clock.BarStart(bar + 1) : bar * r.SamplesPerBar;

    /// <summary>The steps of a drum row or a strum in a bar.</summary>
    /// <param name="bar">The bar of the take, from 0.</param>
    /// <param name="written">The steps the row divides a bar in itself (12, 24 or 32), or 0 for sixteenth notes.</param>
    /// <returns>At least 1.</returns>
    public int Steps(int bar, int written)
    {
        int sixteenths = Math.Max(1, (int)Math.Round(4 * r.BaseBeats));
        return new BarGrid(r, written > 0 ? written : sixteenths).Count(bar + 1);
    }

    /// <summary>The first frame of a step.</summary>
    /// <param name="bar">The bar of the take, from 0.</param>
    /// <param name="step">The step, from 0.</param>
    /// <param name="steps">The steps of the bar.</param>
    /// <returns>The frame.</returns>
    public int Step(int bar, int step, int steps)
    {
        if (r.Span is not null) return (int)BarSteps.Start(r, bar, step, steps);
        int spb = r.SamplesPerBar;
        bool sixteen = steps == 16 && (int)Math.Round(4 * r.BeatsPerBar) == 16;   // sixteen steps of a 4/4 bar keep their old rounding
        return (bar * spb) + (sixteen ? step * (spb / 16) : (int)((long)step * spb / steps));
    }

    /// <summary>Whether a place is before the end of the bar.</summary>
    /// <param name="bar">The bar of the take, from 0.</param>
    /// <param name="at">The place in millionths of a quarter note.</param>
    /// <returns>Always so in a song with one meter.</returns>
    public bool Has(int bar, long at) => r.Span is not { } span || at < (long)Math.Round(span.Clock.BeatsInBar(bar + 1) * NotePipeline.Beat);

    /// <summary>A note as a piece of a tie, on the time of the song in millionths of a quarter note; what is past the end of a shorter bar is cut off, as it is played.</summary>
    /// <param name="bar">The bar of the take, from 0.</param>
    /// <param name="note">The note as it is written.</param>
    /// <returns>The piece.</returns>
    public TiedNotes.Piece Piece(int bar, StructuredMidiNote note)
    {
        if (r.Span is not { } span) return TiedNotes.PieceOf(note, 0, bar * micro);
        long start = 0;
        for (int b = 1; b <= bar; b++) start += (long)Math.Round(span.Clock.BeatsInBar(b) * NotePipeline.Beat);
        TiedNotes.Piece piece = TiedNotes.PieceOf(note, 0, start);
        long end = start + (long)Math.Round(span.Clock.BeatsInBar(bar + 1) * NotePipeline.Beat);
        return piece with { Length = Math.Max(1, Math.Min(piece.Length, end - piece.Start)) };
    }

    /// <summary>The first frame and the frames of a note.</summary>
    /// <param name="bar">The bar of the take, from 0.</param>
    /// <param name="at">Its place in the bar, in millionths of a quarter note.</param>
    /// <param name="length">Its length, in millionths of a quarter note.</param>
    /// <returns>The frame it starts at and its frames.</returns>
    public (int Start, int Length) Note(int bar, long at, long length)
    {
        if (r.Span is not { } span) return ((bar * r.SamplesPerBar) + (int)(at * r.SamplesPerBar / micro), (int)(length * r.SamplesPerBar / micro));
        long start = span.Clock.FrameOf(bar + 1, at);
        return ((int)start, (int)(Math.Min(span.Frames, span.Clock.FrameOf(bar + 1, at + length)) - start));
    }

    /// <summary>The frame of a tick of an imported file.</summary>
    /// <param name="bar">The bar of the take, from 0.</param>
    /// <param name="tick">The tick in the bar.</param>
    /// <param name="ppq">The ticks of a quarter note.</param>
    /// <returns>The frame.</returns>
    public int Tick(int bar, long tick, int ppq) => r.Span is { } span
        ? (int)Math.Min(span.Frames, span.Clock.FrameOf(bar + 1, checked(tick * NotePipeline.Beat) / ppq))
        : checked((int)(((long)bar * r.SamplesPerBar) + (tick * r.SamplesPerBar * meter.Over / (meter.Quarters * ppq))));

    /// <summary>Writes the place of a note for a player that sees the whole block as one bar (<see cref="RenderClock"/>).</summary>
    /// <param name="note">The note.</param>
    /// <param name="start">Its first frame.</param>
    /// <param name="length">Its frames.</param>
    public void OnSpan(Dictionary<string, object> note, int start, int length)
    {
        note["bar"] = 1;
        note["beat"] = ClockNotes.OnSpan(start, r.SamplesPerBar, (int)r.BeatsPerBar) / 1_000_000m;
        note["beats"] = ClockNotes.OnSpan(Math.Max(1, length), r.SamplesPerBar, (int)r.BeatsPerBar) / 1_000_000m;
    }
}
