using Ample.Language;
using Ample.Playback.Host.Protocol;

namespace Ample.Playback.Host;

/// <summary>How a song is played; the numbers are the wire values.</summary>
public enum PlaybackMode : byte
{
    /// <summary>The song's own <c>pulse.mode</c> (or the project's).</summary>
    FromSong = 0,

    /// <summary>Only Build's sound.</summary>
    Exact = 1,

    /// <summary>An approximate start, then the exact sound.</summary>
    Dynamic = 2,

    /// <summary>Approximate sound all the way.</summary>
    Quick = 3,

    /// <summary>The live tree; refused by this host.</summary>
    Jam = 4,
}

/// <summary>A failure with a wire code.</summary>
public sealed class PlaybackException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="PlaybackException"/> class.</summary>
    /// <param name="code">The code sent to the player.</param>
    /// <param name="message">What happened.</param>
    public PlaybackException(WireError code, string message)
        : base(message) => Code = code;

    /// <summary>Gets the code.</summary>
    public WireError Code { get; }
}

/// <summary>What to open.</summary>
/// <param name="Path">The <c>.amplet</c>, <c>.ampletx</c> or <c>.ampletx.zip</c> file.</param>
/// <param name="Mode">How to play it.</param>
/// <param name="UsePreview">Play the embedded master preview (not implemented: refused).</param>
public sealed record PlaybackOpenRequest(string Path, PlaybackMode Mode = PlaybackMode.FromSong, bool UsePreview = false)
{
    /// <summary>Gets the folder of the language specification, or null for the one next to the program.</summary>
    public string? SpecFolder { get; init; }

    /// <summary>Gets the folder for private temporary projects, or null for the user's temp folder.</summary>
    public string? TempRoot { get; init; }

    /// <summary>
    /// Gets the most bytes of rendered frames the exact mode keeps in memory while it renders ahead of the play head (8 per frame, so 512 MiB hold
    /// about 25 minutes); 0 switches it off.
    /// </summary>
    public long RenderAheadBytes { get; init; } = 512L << 20;

    /// <summary>Gets the folder the checkpoints of the exact sound are kept in between opens (chosen by the host program, see <see cref="HostCache"/>), or null: none kept.</summary>
    public string? CacheFolder { get; init; }

    /// <summary>Gets the most bytes of <see cref="CacheFolder"/>.</summary>
    public long CacheBytes { get; init; } = HostCache.DefaultBytes;

    /// <summary>Gets a value indicating whether only the title and the length are wanted (a playlist scan): nothing is built or played.</summary>
    public bool Describe { get; init; }
}

/// <summary>What a player needs to know before it asks for frames.</summary>
/// <param name="SampleRate">Frames per second.</param>
/// <param name="Channels">Always 2.</param>
/// <param name="Frames">The length in frames.</param>
/// <param name="Title">A name for the song.</param>
/// <param name="Mode">The mode that plays.</param>
/// <param name="FloatSource">True for an ample 3 song that keeps float samples.</param>
/// <param name="Warnings">What was left out or approximated.</param>
public sealed record PlaybackInfo(int SampleRate, int Channels, long Frames, string Title, PlaybackMode Mode, bool FloatSource, IReadOnlyList<string> Warnings)
{
    /// <summary>Gets what a player may show about the song (META: title, description, encoded-by), in order.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Meta { get; init; } = [];

    /// <summary>Gets the length in microseconds.</summary>
    public long DurationMicroseconds => TimeMath.FramesToMicroseconds(Frames, SampleRate);
}

/// <summary>Frame and time arithmetic.</summary>
public static class TimeMath
{
    /// <summary>Frames to microseconds without overflow (rounded down).</summary>
    /// <param name="frames">The frames.</param>
    /// <param name="rate">The rate.</param>
    /// <returns>The microseconds.</returns>
    public static long FramesToMicroseconds(long frames, int rate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rate);
        long whole = frames / rate, rest = frames % rate;
        return (whole * 1_000_000L) + (rest * 1_000_000L / rate);
    }

    /// <summary>Microseconds to frames (rounded down).</summary>
    /// <param name="microseconds">The time.</param>
    /// <param name="rate">The rate.</param>
    /// <returns>The frames.</returns>
    public static long MicrosecondsToFrames(long microseconds, int rate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rate);
        long whole = microseconds / 1_000_000L, rest = microseconds % 1_000_000L;
        return (whole * rate) + (rest * rate / 1_000_000L);
    }
}

/// <summary>The one rule for which Pulse mode plays.</summary>
public static class PlaybackModes
{
    /// <summary>Picks the mode, refusing Jam.</summary>
    /// <param name="requested">What the player asked for.</param>
    /// <param name="fromSong">What the song's settings say.</param>
    /// <returns>A segment mode.</returns>
    public static PulseMode Resolve(PlaybackMode requested, PulseMode fromSong)
    {
        PulseMode mode = requested switch
        {
            PlaybackMode.FromSong => fromSong,
            PlaybackMode.Exact => PulseMode.Exact,
            PlaybackMode.Dynamic => PulseMode.Dynamic,
            PlaybackMode.Quick => PulseMode.Quick,
            PlaybackMode.Jam => PulseMode.Jam,
            _ => throw new PlaybackException(WireError.Protocol, $"unknown mode {(int)requested}"),
        };
        if (mode == PulseMode.Jam)
        {
            throw new PlaybackException(WireError.UnsupportedMode, "Jam needs the live tree of the Studio; this host plays exact, dynamic and quick only");
        }

        return mode;
    }

    /// <summary>The wire value of a segment mode.</summary>
    /// <param name="mode">The mode.</param>
    /// <returns>The value.</returns>
    public static PlaybackMode ToPlayback(PulseMode mode) => mode switch
    {
        PulseMode.Exact => PlaybackMode.Exact,
        PulseMode.Dynamic => PlaybackMode.Dynamic,
        PulseMode.Quick => PlaybackMode.Quick,
        _ => PlaybackMode.Jam,
    };
}
