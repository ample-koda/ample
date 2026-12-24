using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace Ample.Serendipity.Playback;

/// <summary>What happened at a moment of a swap.</summary>
public enum SwapEvent
{
    /// <summary>The window asked: the frame that plays, the boundary, the length of the old take, the length of the new one.</summary>
    Asked,

    /// <summary>The audio thread took the request: the frame that plays, the boundary, the frame of the new take that is ready (-1: none), the chunks read ahead.</summary>
    Taken,

    /// <summary>The boundary passed and the new take was not on it: the frame that plays, the old boundary, the new one, the frame of the new take that was ready.</summary>
    Passed,

    /// <summary>The new take came in: the frame that plays, the boundary, the length of the fade, 0.</summary>
    Fades,

    /// <summary>The old take had nothing more to give while the new one waited: its last frame, the boundary, 1 when it ended or 2 when it could not
    /// be read, the frame of the new take that was ready.</summary>
    Rescued,

    /// <summary>The new take plays alone: its frame, its length, 0, 0.</summary>
    Done,

    /// <summary>The clock stood still for a second while the song counted as playing: the frame, the length, 1 when a swap waited, the underruns.</summary>
    Stalled,
}

/// <summary>
/// The last moments of the swaps of a voice (issue 14): written on the audio thread into arrays that are there already, read on the window's thread. With AMPLE_STUDIO_TRACE_SWAP set to a file
/// every line is appended to it at once, so a run that is killed keeps them.
/// </summary>
public sealed class SwapTrace
{
    private const int Room = 128;
    private static readonly string? LogFile = Environment.GetEnvironmentVariable("AMPLE_STUDIO_TRACE_SWAP") is { Length: > 0 } f ? f : null;
    private readonly (long Ticks, SwapEvent Kind, long A, long B, long C, long D)[] ring = new (long, SwapEvent, long, long, long, long)[Room];
    private long written;
    private long read;

    /// <summary>Notes a moment. One thread at a time writes: the audio thread, or the window before the voice plays.</summary>
    /// <param name="kind">What happened.</param>
    /// <param name="a">The first number of the event.</param>
    /// <param name="b">The second.</param>
    /// <param name="c">The third.</param>
    /// <param name="d">The fourth.</param>
    public void Note(SwapEvent kind, long a, long b = 0, long c = 0, long d = 0)
    {
        long at = Volatile.Read(ref written);
        ring[at % Room] = (Stopwatch.GetTimestamp(), kind, a, b, c, d);
        Volatile.Write(ref written, at + 1);
    }

    /// <summary>Gives the lines since the last call, oldest first, and appends them to the file when one is asked for.</summary>
    /// <param name="name">The player.</param>
    /// <param name="rate">The frames of a second.</param>
    /// <returns>The lines.</returns>
    public IReadOnlyList<string> Drain(string name, int rate)
    {
        long to = Volatile.Read(ref written);
        if (to == read) return [];
        List<string> lines = [];
        for (long i = Math.Max(read, to - Room + 1); i < to; i++)
        {
            (long ticks, SwapEvent kind, long a, long b, long c, long d) = ring[i % Room];
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"{ticks / (double)Stopwatch.Frequency:0.0000} {name} {kind} {a} {b} {c} {d} at {rate}"));
        }

        read = to;
        Write(lines);
        return lines;
    }

    /// <summary>Appends a line of the window (the build, the release of a stream) to the same file.</summary>
    /// <param name="line">The line.</param>
    public static void Say(string line) => Write([string.Create(CultureInfo.InvariantCulture, $"{Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency:0.0000} window {line}")]);

    private static void Write(IReadOnlyList<string> lines)
    {
        if (LogFile is null || lines.Count == 0) return;
        try
        {
            File.AppendAllLines(LogFile, lines);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // a trace that cannot be written never stops the music
        }
    }
}
