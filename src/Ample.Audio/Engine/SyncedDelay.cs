using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The time of an echo that is a note value, in a song whose tempo changes. By default it moves with the tempo as a tape does: along a ramp it follows the ramp, and where the
/// tempo jumps it slides there in 50 ms, which bends the pitch of the echoes for that moment. With <c>sync 1/8 step</c> it is the value of the start of the bar and changes
/// only at a bar line, in 10 ms. While the tempo stands still the time is a whole number of frames, as in a song with one tempo, so an echo loses nothing going round. Every
/// value is a function of the frame alone, so a seek and a range hear what the whole song plays.
/// </summary>
public sealed class SyncedDelay
{
    private const double SlideSeconds = 0.05;
    private const double StepSeconds = 0.01;
    private readonly SongClock clock;
    private readonly double quarters;
    private readonly bool step;
    private readonly double most;
    private readonly double scale;

    /// <summary>Initializes a new instance of the <see cref="SyncedDelay"/> class.</summary>
    /// <param name="clock">The clock of the song from the start of the block.</param>
    /// <param name="quarters">The note value in quarter notes (1/8 is 0.5).</param>
    /// <param name="step">Whether it changes only at bar lines.</param>
    /// <param name="rate">The frames per second of the sound (it may differ from the clock's).</param>
    /// <param name="mostSeconds">The longest time.</param>
    public SyncedDelay(SongClock clock, double quarters, bool step, int rate, double mostSeconds)
    {
        ArgumentNullException.ThrowIfNull(clock);
        this.clock = clock;
        this.quarters = quarters;
        this.step = step;
        scale = rate / (double)clock.Rate;
        most = mostSeconds * rate;
        Longest = Math.Min(most, Math.Ceiling(clock.LongestQuarter() * quarters * scale) + 1);
    }

    /// <summary>Gets the longest time in frames.</summary>
    public double Longest { get; }

    /// <summary>Whether another delay has the same time at every frame.</summary>
    /// <param name="other">The other delay.</param>
    /// <returns>True for the same note value on the same clock.</returns>
    public bool Same(SyncedDelay other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return clock.Identity == other.clock.Identity && quarters == other.quarters && step == other.step && scale == other.scale && most == other.most;
    }

    /// <summary>The time of the echo at a frame of the sound.</summary>
    /// <param name="frame">The frame from the start of the block.</param>
    /// <returns>The frames, at least 1.</returns>
    public double At(long frame)
    {
        long at = Math.Max(0, scale == 1 ? frame : (long)(frame / scale));
        if (step)
        {
            int bar = clock.BarAt(at);
            long line = clock.BarStart(bar);
            double now = Whole(clock.FramesPerQuarterAt(line));
            return bar == 1 ? now : Slide(Whole(clock.FramesPerQuarterAt(clock.BarStart(bar - 1))), now, at - line, StepSeconds);
        }

        (double since, double before, bool moved, bool moves) = clock.TempoPieceAt(at);
        double quarter = clock.FramesPerQuarterAt(at);

        // before a jump the tempo stood still or was on its way: both ends of the slide are the time the echo really has there
        return Slide(moved ? Any(before) : Whole(before), moves ? Any(quarter) : Whole(quarter), at - since, SlideSeconds);
    }

    private double Slide(double from, double to, double passed, double seconds)
    {
        double length = seconds * clock.Rate;
        return from == to || passed >= length ? to : from + ((to - from) * Math.Max(0, passed) / length);
    }

    private double Any(double quarter) => Math.Clamp(quarter * quarters * scale, 1, most);

    private double Whole(double quarter) => Math.Round(Any(quarter));
}
