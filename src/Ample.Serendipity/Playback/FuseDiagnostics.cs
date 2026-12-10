using System.Globalization;

namespace Ample.Serendipity.Playback;

/// <summary>
/// The runtime diagnostics of Fuse (W12): one line per change of state, never one per buffer or per remake of the same tree. A line is about a subject
/// (a block, or a kind such as the load); it is written when that subject's state is new, and left out while it repeats. Written on the UI thread, never
/// on the audio thread (the audio thread only counts: load, underruns).
/// </summary>
public sealed class FuseDiagnostics
{
    private readonly Dictionary<string, string> last = new(StringComparer.Ordinal);

    /// <summary>Gets how many lines were left out because they said again what was said (for a test and the log's end line).</summary>
    public int Repeats { get; private set; }

    /// <summary>Whether a line is to be written: its subject's state is new.</summary>
    /// <param name="block">The block it is about, or null.</param>
    /// <param name="kind">What it is about when that is not the text itself (the load: its state is the note limit), or null.</param>
    /// <param name="state">The state (the text of the line, or what the kind is now).</param>
    /// <returns>True when it is to be written.</returns>
    public bool Changed(string? block, string? kind, string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        string subject = (block ?? string.Empty) + "\u0001" + (kind ?? (block is null ? state : "state"));
        if (last.TryGetValue(subject, out string? was) && was == state)
        {
            Repeats++;
            return false;
        }

        last[subject] = state;
        return true;
    }

    /// <summary>Forgets what was said (a new start of Fuse: everything is said again).</summary>
    public void Clear()
    {
        last.Clear();
        Repeats = 0;
    }

    /// <summary>The line of the load's tail (Z74), meant for the Fuse log once a minute while playing (not wired yet: FuseChainHost.WatchLoad).</summary>
    /// <param name="p99">The 99th percentile of the buffers' share of their audio time (1 is the whole deadline).</param>
    /// <param name="worst">The worst buffer's share.</param>
    /// <param name="misses">How many buffers took longer than their audio time.</param>
    /// <returns>The text.</returns>
    public static string BufferLine(double p99, double worst, long misses) =>
        string.Create(CultureInfo.InvariantCulture, $"Fuse buffers: p99 {p99:P0} of the deadline, worst {worst:P0}, {misses} over the deadline.");

    /// <summary>The look-ahead of the tree beside the limit, for the status line (W7, W43): what is heard late and why.</summary>
    /// <param name="treeMs">The look-ahead of the whole live tree.</param>
    /// <param name="maxMs">The limit of the Fuse settings.</param>
    /// <param name="deviceMs">The device's own buffer.</param>
    /// <returns>The text (it says so when the device alone is at or over the limit).</returns>
    public static string LookAheadLine(double treeMs, double maxMs, double deviceMs)
    {
        string N(double ms) => Math.Round(Math.Max(0, ms)).ToString("0", CultureInfo.InvariantCulture);
        string device = deviceMs > 0 ? $" + {N(deviceMs)} ms of the device" : string.Empty;
        // R3: when the device alone takes the whole limit nothing with a look-ahead can fit, and the line must not read as if it did
        string over = deviceMs > 0 && deviceMs >= maxMs
            ? " The device alone is over the limit: every block with a look-ahead plays from its take."
            : string.Empty;
        return $"Look-ahead {N(treeMs)} ms{device}, limit {N(maxMs)} ms.{over}";
    }
}
