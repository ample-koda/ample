using Ample.Audio.Streaming;

namespace Ample.Serendipity.Playback;

/// <summary>The open output at one moment, read in one go: every value is of the same device and the same opening.</summary>
/// <param name="Opening">A number that is another one each time a device is opened.</param>
/// <param name="DeviceId">The id of the device.</param>
/// <param name="Rate">Its rate.</param>
/// <param name="Live">Whether live playing is active.</param>
/// <param name="DeviceWaits">Whether another device was chosen, which comes after what plays now.</param>
/// <param name="BuffersWait">Whether the buffers for live playing come after what plays now.</param>
/// <param name="Latency">How it is open, and its latency.</param>
public sealed record OpenOutput(int Opening, string DeviceId, int Rate, bool Live, bool DeviceWaits, bool BuffersWait, OutputLatencyReport Latency)
{
    /// <summary>Gets what was done for the thread that fills the device.</summary>
    public AudioThreadState Thread { get; init; }
}

/// <summary>Whether a measured round trip was made with the output as it is now.</summary>
public enum LoopbackMatch
{
    /// <summary>It was.</summary>
    Same,

    /// <summary>It was made with another output, mode, buffer or rate.</summary>
    Other,

    /// <summary>There is nothing to compare with.</summary>
    NotCompared,
}

/// <summary>The one comparison of a measured round trip with the open output: the step, the line and the metrics show this result.</summary>
/// <param name="Match">The result.</param>
/// <param name="Reason">What is different, or why it was not compared; empty when all is the same.</param>
public sealed record LoopbackComparison(LoopbackMatch Match, string Reason)
{
    private const double Near = 0.05;   // a note is kept in hundredths of a millisecond

    /// <summary>Gets the result in two words, for the step.</summary>
    public string Label => Match switch { LoopbackMatch.Same => "Same settings", LoopbackMatch.Other => "Other settings", _ => "Not compared" };

    /// <summary>Gets what comes after the last measurement in the line.</summary>
    public string Suffix => Match switch { LoopbackMatch.Same => string.Empty, LoopbackMatch.Other => ", with another " + Reason, _ => ", not compared: " + Reason };

    /// <summary>Compares.</summary>
    /// <param name="note">The measurement.</param>
    /// <param name="now">The open output, or null.</param>
    /// <returns>The result.</returns>
    public static LoopbackComparison Of(LoopbackNote note, OpenOutput? now)
    {
        ArgumentNullException.ThrowIfNull(note);
        if (note.Version != LoopbackNote.Newest) return Not("measured with another version");
        if (now is not { Live: true }) return Not("the live output is not open");
        if (now.DeviceWaits) return Not("the chosen output waits until the song stops");
        if (now.BuffersWait) return Not("the buffers of the settings wait until the song stops");
        OutputLatencyReport open = now.Latency;
        List<string> other = [];
        if (note.DeviceId != now.DeviceId) other.Add("output");
        if (note.Share != open.Share) other.Add("mode");
        if (Differ(note.AskedMs, open.AskedMs) || Differ(note.BufferMs, open.PeriodMs) || Differ(note.QueueMs, open.QueueMs)) other.Add("buffer");
        if (note.Rate != now.Rate) other.Add("sample rate");
        return other.Count == 0 ? new(LoopbackMatch.Same, string.Empty) : new(LoopbackMatch.Other, string.Join(", ", other));
    }

    private static bool Differ(double a, double b) => Math.Abs(a - b) >= Near;

    private static LoopbackComparison Not(string reason) => new(LoopbackMatch.NotCompared, reason);
}
