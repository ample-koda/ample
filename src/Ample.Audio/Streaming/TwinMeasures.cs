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

    /// <summary>Gets how many dry passes were run (a test).</summary>
    public long Measured => Interlocked.Read(ref measured);

    /// <summary>Gets what is kept now (a test).</summary>
    public int Count => kept.Count;

    /// <summary>The measures of a take: those kept for its key, else what <paramref name="measure"/> learns (once, also when two twins ask at once).</summary>
    /// <param name="key">The key of the take (<see cref="KeyOf"/>).</param>
    /// <param name="measure">Makes the twin and gives what its dry pass learned.</param>
    /// <returns>The measures.</returns>
    internal IReadOnlyList<TwinMeasure> Of(string key, Func<IReadOnlyList<TwinMeasure>> measure)
    {
        if (kept.Count > MaxKept) kept.Clear();
        Lazy<IReadOnlyList<TwinMeasure>> entry = kept.GetOrAdd(key, _ => new Lazy<IReadOnlyList<TwinMeasure>>(() =>
        {
            Interlocked.Increment(ref measured);
            return measure();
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
    /// the inputs, the MIDI events and tempo map of a module, the seed, the folders) and the SoundFont file itself (its full path, size and time), as a hash.
    /// </summary>
    /// <param name="request">The request the twin is made from.</param>
    /// <param name="font">The SoundFont file the plan reads.</param>
    /// <returns>The key.</returns>
    internal static string KeyOf(RenderRequest request, string font)
    {
        ArgumentNullException.ThrowIfNull(request);
        StringBuilder s = new();
        void Line(string name, object? value) => s.Append(name).Append('=').Append(Convert.ToString(value, CultureInfo.InvariantCulture)).Append('\n');
        Line("type", request.Block.Type);
        Line("version", request.Block.Version);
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
        FileInfo file = new(font);
        Line("font", file.FullName + "|" + (file.Exists ? file.Length.ToString(CultureInfo.InvariantCulture) + "|" + file.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture) : "missing"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s.ToString())));
    }
}
