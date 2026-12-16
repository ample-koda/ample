using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Midi;

namespace Ample.Audio.Streaming;

/// <summary>What the dry pass of a SoundFont twin learned about its take: the level of <c>level auto</c> and whether each side fades at the end.</summary>
/// <param name="Unity">The divisor of the level (0: as it is).</param>
/// <param name="FadeLeft">Whether the left side fades at the end.</param>
/// <param name="FadeRight">Whether the right side fades at the end.</param>
public readonly record struct TwinMeasure(long Unity, bool FadeLeft, bool FadeRight);

/// <summary>An instrument twin that learned a level when it was made.</summary>
public interface IMeasuredInstrument
{
    /// <summary>Gets what it learned (empty for a twin that learns nothing).</summary>
    IReadOnlyList<TwinMeasure> Measured { get; }
}

/// <summary>
/// The dry passes of the SoundFont twins of one project, kept by everything the take is made from (plan/pulse/architecture.md 13.6): a twin of a gm block
/// learns its level by running every voice of its take once (on a song of 141 blocks about a second per gm block, twenty of them per Play), and the next
/// twin of the same take (the next Play, a branch made again) takes what was learned. It lives on the project that makes the twins, never in a static.
/// </summary>
public sealed class TwinMeasures
{
    private const int MaxKept = 1024;   // one per gm take of the songs a session plays: a long session starts again instead of growing
    private readonly ConcurrentDictionary<string, Lazy<IReadOnlyList<TwinMeasure>>> kept = new(StringComparer.Ordinal);
    private long measured;
    private long loaded;
    private Func<string, TwinMeasure?>? load;
    private Action<string, TwinMeasure>? save;

    private IReadOnlyList<TwinMeasure>? held;

    /// <summary>
    /// Measures that give one level for every take and learn nothing: a twin made again while it plays (new notes) keeps the level it had, so nothing jumps
    /// and no dry pass is waited for. The level is Build's again at the next twin made the ordinary way.
    /// </summary>
    /// <param name="level">The level to keep.</param>
    public static TwinMeasures Holding(IReadOnlyList<TwinMeasure> level) => new() { held = level };

    /// <summary>Gets or sets how the content of the SoundFont file is told (<see cref="SampleFingerprints.Identity"/>); null: its hash by size and time.</summary>
    public Func<string, string>? Content { get; set; }

    /// <summary>Gets how many dry passes were run (a test).</summary>
    public long Measured => Interlocked.Read(ref measured);

    /// <summary>Gets how many measures were taken from <see cref="Persist"/>'s store instead of being measured (a test).</summary>
    public long Loaded => Interlocked.Read(ref loaded);

    /// <summary>
    /// Lets the measures outlive this object: a take that is not kept here is asked of <paramref name="read"/> before its dry pass runs, and what a dry pass learned is given to
    /// <paramref name="write"/>. Only a take of one part is persisted (a gm block); what <paramref name="read"/> gives is the caller's to check.
    /// </summary>
    /// <param name="read">Gives the measure of a take key, or null.</param>
    /// <param name="write">Keeps the measure of a take key.</param>
    public void Persist(Func<string, TwinMeasure?> read, Action<string, TwinMeasure> write)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(write);
        load = read;
        save = write;
    }

    /// <summary>Gets what is kept now (a test).</summary>
    public int Count => kept.Count;

    /// <summary>The measures of a take: those kept for its key, else what <paramref name="measure"/> learns (once, also when two twins ask at once).</summary>
    /// <param name="key">The key of the take (<see cref="KeyOf"/>).</param>
    /// <param name="measure">Makes the twin and gives what its dry pass learned.</param>
    /// <returns>The measures.</returns>
    internal IReadOnlyList<TwinMeasure> Of(string key, Func<IReadOnlyList<TwinMeasure>> measure)
    {
        if (held is not null) return held;
        if (kept.Count > MaxKept) kept.Clear();
        Lazy<IReadOnlyList<TwinMeasure>> entry = kept.GetOrAdd(key, _ => new Lazy<IReadOnlyList<TwinMeasure>>(() =>
        {
            if (load?.Invoke(key) is { } known)
            {
                Interlocked.Increment(ref loaded);
                return [known];
            }

            Interlocked.Increment(ref measured);
            IReadOnlyList<TwinMeasure> learned = measure();
            if (learned.Count == 1) save?.Invoke(key, learned[0]);
            return learned;
        }, LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            return entry.Value;
        }
        catch
        {
            kept.TryRemove(key, out _);   // a twin that could not be made is not kept
            throw;
        }
    }

    /// <summary>
    /// The key of a SoundFont take: everything its plan is made from (the block's type and parameters, the template's defaults, the timing, the bars,
    /// the inputs, the MIDI events and tempo map of a module, the seed, the folders) and the SoundFont file itself (its full path, size, write time and content), as a hash.
    /// </summary>
    /// <param name="request">The request the twin is made from.</param>
    /// <param name="font">The SoundFont file the plan reads.</param>
    /// <param name="content">The identity of the font file's content, or null.</param>
    /// <returns>The key.</returns>
    internal static string KeyOf(RenderRequest request, string font, Func<string, string>? content = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        StringBuilder s = new();
        void Line(string name, object? value) => s.Append(name).Append('=').Append(Convert.ToString(value, CultureInfo.InvariantCulture)).Append('\n');
        Line("type", request.Block.Type);
        Line("version", request.Block.Version);
        Line("math", Ample.Audio.Engine.SampleMath.Of(request).Exact);   // #2515: the same block of an ample 2 and an ample 3 song plays other maths
        foreach (Ample.Language.Parameter p in request.Block.Parameters) Line("p:" + p.Name, p.Value);
        foreach (KeyValuePair<string, string> d in request.Template.Parameters.OrderBy(d => d.Key, StringComparer.Ordinal)) Line("t:" + d.Key, d.Value);
        Line("template", request.Template.Id + "@" + request.Template.Version);
        Line("rate", request.SampleRate);
        Line("spb", request.SamplesPerBar);
        Line("first", request.FirstBar);
        Line("count", request.BarCount);
        Line("active", string.Join(',', request.ActiveBars.Order()));
        Line("beats", request.BeatsPerBar.ToString("R", CultureInfo.InvariantCulture));
        Line("seed", request.Seed);
        Line("root", request.ProjectRoot);
        Line("ample", request.AmpleRoot);
        Line("channel", request.SampleChannel);
        Line("ppq", request.MidiPpq);
        foreach (KeyValuePair<string, byte[]> input in request.Inputs.OrderBy(i => i.Key, StringComparer.Ordinal)) Line("in:" + input.Key, Convert.ToHexString(SHA256.HashData(input.Value)));
        foreach (SmfTempo t in request.MidiTempoMap ?? []) Line("tempo", t);
        foreach (MidiPerformanceEvent e in request.PerformanceEvents ?? []) Line("event", e);
        foreach (KeyValuePair<string, string> setting in (request.Settings ?? new Dictionary<string, string>()).OrderBy(x => x.Key, StringComparer.Ordinal)) Line("s:" + setting.Key, setting.Value);
        Line("font", Ample.Audio.Engine.SampleFingerprints.Describe(font, content));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s.ToString())));
    }
}
