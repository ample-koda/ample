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

    /// <summary>
    /// Gets or sets a value indicating whether a dry pass over a whole take stays on the thread that asks for it. A session sets it while its song plays and is measured
    /// behind the sound: a pass over every core would take them from the frames that are due. The measure is the same either way.
    /// </summary>
    public bool OneThread
    {
        get => Volatile.Read(ref oneThread);
        set => Volatile.Write(ref oneThread, value);
    }

    private bool oneThread;

    /// <summary>Gets or sets what stops a dry pass on one thread (<see cref="OneThread"/>): it can take seconds, and a session that closes waits for its background work.</summary>
    public CancellationToken Stop { get; set; }

    // what a pass made now may be stopped by: a pass that plays now runs to its end
    internal CancellationToken PassStop => OneThread ? Stop : CancellationToken.None;

    /// <summary>Gets or sets how the content of the SoundFont file is told (<see cref="SampleFingerprints.Identity"/>); null: its hash by size and time.</summary>
    public Func<string, string>? Content { get; set; }

    /// <summary>
    /// Gets or sets how a key text leaves out where the project lies (the planner's portable keys), or null to keep it: a player opens each song in a new temporary stage,
    /// and a measure written by one open is found by the next only when the stage's folder is not in its key. The content of every file stays in the key.
    /// </summary>
    public Func<string, string>? Portable { get; set; }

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

    /// <summary>
    /// Gets or sets a guess window for a take that was never measured (0: measure the whole take before it plays). With a window the twin plays with a level guessed
    /// from that many frames after its first note, for the rest of this session (one level per take, so the sound does not jump); the whole take is measured later
    /// (<see cref="MeasureLater"/>) and written to the store, so the next session plays the measured level. Only for a mode that is an approximation all the way.
    /// </summary>
    public int EstimateFrames { get; set; }

    /// <summary>
    /// Measures for an approximation that plays beside an exact path which reads this object: a take this object knows gives its whole measure, any other a level guessed
    /// from the first frames. A guess stays in the object returned here, so it never reaches this one or its store; the whole measure made later is this object's own.
    /// </summary>
    /// <param name="estimateFrames">The guess window (<see cref="EstimateFrames"/>).</param>
    /// <returns>The measures for the approximation.</returns>
    public TwinMeasures Guessing(int estimateFrames) => new() { whole = this, EstimateFrames = estimateFrames };

    // the exact measures beside this object's guesses (Guessing), or null
    private TwinMeasures? whole;

    /// <summary>Gets how many takes wait for their whole measure (<see cref="MeasureLater"/>).</summary>
    public int Waiting => later.Count;

    private readonly ConcurrentDictionary<string, Func<IReadOnlyList<TwinMeasure>>> later = new(StringComparer.Ordinal);
    private long guesses;

    /// <summary>Gets how many takes played a guessed level (a test).</summary>
    public long Guesses => Interlocked.Read(ref guesses);

    // whether the take's measure is known without a dry pass: held, made in this session, or in the store
    internal bool Known(string key)
    {
        if (held is not null) return true;
        if (whole is not null) return whole.Known(key);   // a guess held here is no measure
        if (kept.TryGetValue(key, out Lazy<IReadOnlyList<TwinMeasure>>? entry) && entry.IsValueCreated) return true;
        if (load?.Invoke(key) is not { } known) return false;
        Interlocked.Increment(ref loaded);
        kept.TryAdd(key, new Lazy<IReadOnlyList<TwinMeasure>>(() => [known]));
        return true;
    }

    // the guessed level of a take for this session, and its whole measure queued for later
    internal IReadOnlyList<TwinMeasure> Guess(string key, Func<IReadOnlyList<TwinMeasure>> guess, Func<IReadOnlyList<TwinMeasure>> measure)
    {
        // beside an exact path the whole measure is made (or was made) there, once for both
        if (later.TryAdd(key, whole is { } exact ? () => exact.Of(key, measure) : measure)) Interlocked.Increment(ref guesses);
        return Of(key, guess, store: false);
    }

    /// <summary>Measures the whole of every take that played a guess, one at a time, and writes each to the store; call it off the audio thread, after the start.</summary>
    /// <param name="cancel">Stops between takes.</param>
    /// <param name="compared">Told the guessed and the whole level of each part (the unity of both), to say how far the guess was; may be null.</param>
    /// <returns>How many were measured.</returns>
    public int MeasureLater(CancellationToken cancel, Action<long, long>? compared = null)
    {
        int done = 0;
        foreach (string key in later.Keys.Order(StringComparer.Ordinal))
        {
            cancel.ThrowIfCancellationRequested();
            if (!later.TryRemove(key, out Func<IReadOnlyList<TwinMeasure>>? measure)) continue;
            if (load?.Invoke(key) is not null) continue;
            IReadOnlyList<TwinMeasure> learned = measure();
            Interlocked.Increment(ref measured);
            if (learned.Count == 1) save?.Invoke(key, learned[0]);
            if (compared is not null && kept.TryGetValue(key, out Lazy<IReadOnlyList<TwinMeasure>>? guessed) && guessed.IsValueCreated && guessed.Value.Count == learned.Count)
            {
                for (int i = 0; i < learned.Count; i++) compared(guessed.Value[i].Unity, learned[i].Unity);
            }

            done++;
        }

        return done;
    }

    /// <summary>The measures of a take: those kept for its key, else what <paramref name="measure"/> learns (once, also when two twins ask at once).</summary>
    /// <param name="key">The key of the take (<see cref="KeyOf(RenderRequest, string, Func{string, string}?, Func{string, string}?)"/>).</param>
    /// <param name="measure">Makes the twin and gives what its dry pass learned.</param>
    /// <returns>The measures.</returns>
    internal IReadOnlyList<TwinMeasure> Of(string key, Func<IReadOnlyList<TwinMeasure>> measure) => whole is { } exact ? exact.Of(key, measure) : Of(key, measure, store: true);

    private IReadOnlyList<TwinMeasure> Of(string key, Func<IReadOnlyList<TwinMeasure>> measure, bool store)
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
            if (store && learned.Count == 1) save?.Invoke(key, learned[0]);   // a guess is never stored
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
    internal static string KeyOf(RenderRequest request, string font, Func<string, string>? content = null) => KeyOf(request, font, content, null);

    internal static string KeyOf(RenderRequest request, string font, Func<string, string>? content, Func<string, string>? portable)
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
        string text = portable is null ? s.ToString() : portable(s.ToString());
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
