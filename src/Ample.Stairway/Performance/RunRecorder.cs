using Ample.Language;

namespace Ample.Stairway.Performance;

/// <summary>A clip that was heard from one beat to another (beats from the start of the capture).</summary>
/// <param name="Clip">The clip (its block).</param>
/// <param name="Lane">The lane.</param>
/// <param name="From">The beat it started on.</param>
/// <param name="To">The beat it stopped on.</param>
public readonly record struct CapturedRun(string Clip, string Lane, double From, double To);

/// <summary>
/// The capture of a set (plan/native-studio-performance.md 8), the twin of the web's <c>createRecorder</c> and <c>capturedParts</c>
/// (<c>web/app/performance-capture.js</c>): the confirmed starts and stops of the engine, in beats, as runs of clips; a start on a lane ends that lane's
/// clip before it on the same beat. Only events the set confirmed on its clock reach it, so a launch that was taken back leaves nothing.
/// </summary>
public sealed class RunRecorder
{
    private readonly Dictionary<string, (string Clip, double From)> open = new(StringComparer.Ordinal);
    private readonly List<CapturedRun> runs = [];
    private double? start;
    private double last;

    /// <summary>Gets whether a capture runs.</summary>
    public bool Recording => start is not null;

    /// <summary>Starts a capture at a beat; the clips heard at that moment count from it.</summary>
    /// <param name="beat">The beat of the set.</param>
    /// <param name="playing">The clips heard now (lane and clip).</param>
    public void Start(double beat, IEnumerable<(string Lane, string Clip)>? playing = null)
    {
        start = double.IsFinite(beat) ? beat : 0;
        last = 0;
        open.Clear();
        runs.Clear();
        foreach ((string lane, string clip) in playing ?? []) open[lane] = (clip, 0);
    }

    /// <summary>A confirmed event of the set; false when nothing was recorded (not capturing, or a stop of a clip that does not play).</summary>
    /// <param name="kind">Start or stop.</param>
    /// <param name="clip">The clip.</param>
    /// <param name="lane">The lane.</param>
    /// <param name="beat">The beat of the set it was heard on.</param>
    /// <returns>Whether it was recorded.</returns>
    public bool Confirm(LaneEventKind kind, string clip, string lane, double beat)
    {
        if (start is null || !double.IsFinite(beat)) return false;
        if (kind == LaneEventKind.Start)
        {
            double when = At(beat);
            Close(lane, when);
            open[lane] = (clip, when);
            return true;
        }

        if (!open.TryGetValue(lane, out (string Clip, double From) o) || o.Clip != clip) return false;   // not playing (any more): nothing to close
        Close(lane, At(beat));
        return true;
    }

    /// <summary>Stop all: every clip ends at the beat, the capture goes on.</summary>
    /// <param name="beat">The beat.</param>
    public void StopAll(double beat)
    {
        if (start is null) return;
        double at = double.IsFinite(beat) ? At(beat) : last;
        foreach (string lane in open.Keys.ToList()) Close(lane, at);
    }

    /// <summary>Ends the capture: the clips that play end at the beat; the runs in the order of their start.</summary>
    /// <param name="beat">The beat.</param>
    /// <returns>The runs.</returns>
    public IReadOnlyList<CapturedRun> Finish(double beat)
    {
        if (start is null) return [];
        StopAll(beat);
        start = null;
        last = 0;
        CapturedRun[] done = [.. runs.OrderBy(r => r.From).ThenBy(r => r.Clip, StringComparer.Ordinal)];
        runs.Clear();
        return done;
    }

    // a beat of the set as a beat of the capture; time never runs backwards
    private double At(double beat)
    {
        double v = Math.Max(Math.Max(last, beat - start!.Value), 0);
        last = v;
        return v;
    }

    private void Close(string lane, double at)
    {
        if (!open.Remove(lane, out (string Clip, double From) o)) return;
        if (at > o.From) runs.Add(new CapturedRun(o.Clip, lane, o.From, at));
    }

    /// <summary>
    /// The runs as parts per block (the web's <c>capturedParts</c>): start and end on the nearest bar (bar 1 is the first beat of the capture), a part at least
    /// one bar, the overlapping parts of one block merged. The second list names the runs that were moved to a bar line (a beat launch inside a bar).
    /// </summary>
    /// <param name="runs">The runs.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The parts per block, and the runs that did not start and end on a bar line.</returns>
    public static (IReadOnlyDictionary<string, IReadOnlyList<Part>> Parts, IReadOnlyList<CapturedRun> Moved) PartsOf(IReadOnlyList<CapturedRun> runs, double beatsPerBar)
    {
        ArgumentNullException.ThrowIfNull(runs);
        double bpb = beatsPerBar > 0 ? beatsPerBar : 4;
        const double Near = 0.02;   // the web's EPS: a launch this near a bar line is on it
        Dictionary<string, List<(int Start, int End)>> byClip = new(StringComparer.Ordinal);
        List<CapturedRun> moved = [];
        foreach (CapturedRun r in runs)
        {
            if (!double.IsFinite(r.From) || !double.IsFinite(r.To)) continue;
            int s = (int)Math.Max(0, Math.Round(r.From / bpb, MidpointRounding.AwayFromZero));
            int e = (int)Math.Max(s + 1, Math.Round(r.To / bpb, MidpointRounding.AwayFromZero));
            if (Math.Abs(r.From - (s * bpb)) > Near || Math.Abs(r.To - (e * bpb)) > Near) moved.Add(r);
            if (!byClip.TryGetValue(r.Clip, out List<(int, int)>? list)) byClip[r.Clip] = list = [];
            list.Add((s, e));
        }

        Dictionary<string, IReadOnlyList<Part>> parts = new(StringComparer.Ordinal);
        foreach ((string clip, List<(int Start, int End)> spans) in byClip)
        {
            List<(int Start, int End)> merged = [];
            foreach ((int s, int e) in spans.OrderBy(x => x.Start).ThenBy(x => x.End))
            {
                if (merged.Count > 0 && s < merged[^1].End) merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, e));
                else merged.Add((s, e));
            }

            parts[clip] = [.. merged.Select(m => new Part(m.Start + 1, m.End - m.Start, string.Empty))];
        }

        return (parts, moved);
    }
}
