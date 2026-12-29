using System.Globalization;

namespace Ample.Serendipity;

/// <summary>
/// A recording made while the song plays: it reads both clocks now and then, and says where in the song the recording began. The device starts recording before the song
/// sounds, so the recording is longer than what was played along with it; its first part is cut off by the <c>offset</c> of the block.
/// </summary>
public sealed class RecordAlong
{
    private readonly List<double> starts = [];
    private double last = double.NaN;
    private bool jumped;

    /// <summary>Initializes a new instance of the <see cref="RecordAlong"/> class.</summary>
    /// <param name="play">Starts the song.</param>
    /// <param name="stop">Stops the song.</param>
    /// <param name="position">Where the song plays, in seconds; null while it does not.</param>
    public RecordAlong(Action play, Action stop, Func<double?> position)
    {
        Play = play;
        Stop = stop;
        Position = position;
    }

    /// <summary>Gets what starts the song.</summary>
    public Action Play { get; }

    /// <summary>Gets what stops the song.</summary>
    public Action Stop { get; }

    /// <summary>Gets where the song plays.</summary>
    public Func<double?> Position { get; }

    /// <summary>Gets the second of the song where the recording began (it can lie before the song), or null when the song did not play.</summary>
    public double? Start
    {
        get
        {
            if (starts.Count == 0) return null;
            double[] sorted = [.. starts.Order()];
            return sorted[sorted.Length / 2];   // one late reading of a busy window does not move it
        }
    }

    /// <summary>Forgets the readings, for a new recording.</summary>
    public void Clear()
    {
        starts.Clear();
        last = double.NaN;
        jumped = false;
    }

    /// <summary>Reads both clocks.</summary>
    /// <param name="recorded">The seconds recorded so far.</param>
    public void Read(double recorded)
    {
        if (jumped || Position() is not { } song) return;
        if (song < last) jumped = true;   // a loop or a jump back: what follows is another place
        else if (song > last) starts.Add(song - recorded);   // the first reading has nothing to compare with, and a song that stands still is not heard yet
        last = song;
    }

    /// <summary>The value of <c>offset</c> for a recording that lies at a bar, or null when it starts right there.</summary>
    /// <param name="start">Where in the song the recording began, in seconds.</param>
    /// <param name="at">Where the bar begins, in seconds.</param>
    /// <returns>The value.</returns>
    public static string? Offset(double start, double at) =>
        Math.Abs(start - at) < 0.0005 ? null : (start - at).ToString("0.###", CultureInfo.InvariantCulture) + "s";
}
