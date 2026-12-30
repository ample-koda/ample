using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>
/// What every host of a live tree does the same between the plan (<see cref="FusePlan"/>) and the sound: the values a control steers, the notes a tone follows, the twin of an effect.
/// The Studio (FuseChainHost) and Jam on the phone (JamTree) both call it, so neither can leave out what the other gives. No WPF in this file: it is compiled for the phone too.
/// </summary>
public static class LiveTwins
{
    /// <summary>The controls of a block worked out as the build does (<see cref="ControlBinding.Resolve"/>), over the span the build uses, from bar 1.</summary>
    /// <param name="spec">The templates.</param>
    /// <param name="doc">The parsed song.</param>
    /// <param name="block">The block.</param>
    /// <param name="content">The content of each control the block reads, by its block and output (<see cref="ControlLines.Of"/>).</param>
    /// <returns>The points and the bound parameters, or null when a control has no content.</returns>
    public static SteeredValues? Steered(SpecData spec, AmpleDocument doc, BlockNode block, IReadOnlyDictionary<(string Block, string Output), byte[]?> content)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(content);
        if (BlockTemplates.Wider(spec.Templates.GetValueOrDefault(block.Type), block) is not { } template) return null;
        Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal);
        foreach (ControlLines.Line line in ControlLines.Of(block, spec))
        {
            if (content.GetValueOrDefault((line.Block, line.Output)) is not { } bytes || !ControlCurve.IsControl(bytes)) return null;
            inputs[line.Key] = bytes;
        }

        (int rate, int samplesPerBar) = BuildEngine.Clock(doc);
        int bars = ControlSpan.Bars(block, doc, FusePlan.SongBars(doc));
        BlockNode normalized = UnitValues.Normalize(block, template.Sections);   // as the build, before the controls are worked out
        (BlockNode resolved, IReadOnlyDictionary<string, IReadOnlyList<(long Sample, int Value)>> points) =
            ControlBinding.Resolve(normalized, template, inputs, rate, samplesPerBar, 1, bars);
        Func<string, string> written = FuseParameters.Of(block, spec, songVersion: AmpleVersions.Of(doc));
        Dictionary<string, (string Bound, string? From)> values = new(StringComparer.Ordinal);
        foreach (Parameter p in resolved.Parameters.Where(p => ControlBinding.Is(p.Value)))
        {
            string from = written(p.Name);
            values[p.Name] = (p.Value.Trim(), ControlExpression.LooksLike(from) ? from : null);   // a connected control goes before what is written
        }

        return values.Count == 0 ? null : new SteeredValues(points, values);
    }

    /// <summary>The line that brings a ring mod the notes its tone follows, or null when there is none.</summary>
    /// <param name="ring">The ring mod.</param>
    /// <param name="many">Whether more than one line does: no twin follows those.</param>
    /// <returns>The line.</returns>
    public static FromLine? NotesOf(BlockNode ring, out bool many)
    {
        ArgumentNullException.ThrowIfNull(ring);
        FromLine[] from = [.. ring.Froms.Where(f => !f.Disabled && f.Input == "notes")];
        many = from.Length > 1;
        return from.FirstOrDefault();
    }

    /// <summary>The notes a ring mod with <c>follow notes</c> follows, as its twin reads them, from the data the build reads.</summary>
    /// <param name="spec">The templates.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="doc">The parsed song.</param>
    /// <param name="ring">The ring mod.</param>
    /// <param name="notes">The data of the notes.</param>
    /// <returns>The notes, or null when a twin cannot follow them here (a song whose tempo or meter changes later).</returns>
    public static string? HeldNotes(SpecData spec, string projectRoot, AmpleDocument doc, BlockNode ring, byte[] notes)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(ring);
        StreamTiming timing = FusePlan.TimingOf(doc, BuildEngine.Clock(doc).Rate);
        if (timing.Song is not null || !spec.Templates.TryGetValue(ring.Type, out TemplateSpec? template)) return null;
        int bars = ring.Parts.Count > 0 ? ring.Parts.Max(p => p.At + p.Length - 1) : ControlSpan.Bars(ring, doc, FusePlan.SongBars(doc));
        HashSet<int> active = [.. ring.Parts.Count == 0 ? Enumerable.Range(1, bars) : ring.Parts.SelectMany(p => Enumerable.Range(p.At, p.Length))];
        Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal) { ["notes"] = notes };
        return StreamingEffects.HeldNotes(new RenderRequest(
            ring, template, timing.SongRate, timing.SamplesPerBar, 1, bars, active, inputs, 0, projectRoot)
        { BeatsPerBar = timing.BeatsPerBar });
    }

    /// <summary>
    /// The twin of a live effect that needs nothing measured. Null: its take plays. A block whose controls have no points, a ring mod without the notes it follows and a block
    /// with a float take whose twin has no float path have none.
    /// </summary>
    /// <param name="node">The block.</param>
    /// <param name="values">Its values as they are now.</param>
    /// <param name="rate">The rate of the tree.</param>
    /// <param name="channels">Its channels.</param>
    /// <param name="mono">Whether both sides carry the same sound here.</param>
    /// <param name="timing">The timing of the block (<see cref="FusePlan.From"/>).</param>
    /// <param name="keyed">Whether a key input plays with it.</param>
    /// <param name="plan">The plan: its approximations and outputs.</param>
    /// <param name="sections">The sections of the block, or null.</param>
    /// <param name="reads">Whether the block reads a control.</param>
    /// <param name="steered">What the controls of the block steer.</param>
    /// <param name="ringNotes">The notes a ring mod follows.</param>
    /// <param name="host">Where a twin that runs a program is made, or null.</param>
    /// <param name="last">Changes the values after the controls (the cheaper strategies of the budget), or null.</param>
    /// <returns>The twin, or null.</returns>
    public static IStreamingEffect? Effect(
        BlockNode node, Func<string, string> values, int rate, int channels, bool mono, StreamTiming timing, bool keyed, FusePlan plan,
        EffectSections? sections, bool reads, SteeredValues? steered, string? ringNotes, EffectHost? host = null,
        Func<Func<string, string>, Func<string, string>>? last = null)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(plan);
        // a block's own takes 16 or takes float replaces the song's mode for its twin, as Build and the segment planner read it (TakePrecision.BlockMode)
        timing = TimingOf(node, timing);

        // takes float / ample 3: a block that keeps a float take plays live only through a twin that reads and gives floats (the one the segment planner uses); the volume,
        // mixer and bus carry floats themselves. A float block whose twin has no float path plays its take, as Build wrote it.
        bool floatBlock = TakePrecision.MakesFloat(node, timing.FloatMode) && node.Type is not ("volume" or "mixer" or "bus" or "master");

        // a block that reads controls follows their points as its automation; an edit of such a parameter since then (another expression) has no points yet: no twin,
        // its take plays until the tree is made again
        if (reads || steered is not null)
        {
            if (steered is null || !steered.Holds(values)) return null;
            Func<string, string?> read = steered.Read(values);
            values = name => read(name) ?? string.Empty;
        }

        using IDisposable? points = steered?.Use();   // the twin copies the points when it is made
        if (node.Type == "ringmod")
        {
            // without its notes a tone that follows them would play a fixed pitch: no twin then
            Func<string, string> others = values;
            values = name => name == StreamingEffects.RingNotes ? ringNotes ?? string.Empty : others(name);
        }

        if (last is not null) values = last(values);
        bool near = plan.Approximate?.Contains(node.Name) == true;
        IStreamingEffect? made = StreamingEffects.Create(
            node.Type, values, rate, channels, mono, timing, keyed, approximate: near, output: plan.OutputOf(node.Name), sections: sections, host: host)
            ?? (near ? StreamingEffects.PulseApproximation(node.Type, values, rate, channels, timing) : null);   // Pulse only
        return floatBlock && !ReadsFloat(made, keyed) ? null : made;
    }

    /// <summary>The timing a block's twin is made with: the song's, with the take mode of the block (its own <c>takes</c> word, else the song's).</summary>
    /// <param name="node">The block.</param>
    /// <param name="timing">The timing of the song.</param>
    /// <returns>The timing of the block.</returns>
    public static StreamTiming TimingOf(BlockNode node, StreamTiming timing)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(timing);
        FloatMode mode = TakePrecision.BlockMode(timing.FloatMode, node.Parameters.FirstOrDefault(p => p.Name == "takes")?.Value);
        return mode == timing.FloatMode ? timing : timing with { FloatTakes = mode != FloatMode.None, FloatAll = mode == FloatMode.All };
    }

    /// <summary>Whether a mixer or bus gives an input a place of its own: a pan that is not the centre, a curve, or a control.</summary>
    /// <param name="mixer">The block.</param>
    /// <returns>True when its sound has two sides though its inputs have one.</returns>
    public static bool Places(BlockNode mixer)
    {
        ArgumentNullException.ThrowIfNull(mixer);
        return Enumerable.Range(1, MixChannels.Top(mixer)).Any(k => MixChannels.Steered(mixer, MixChannels.Name("pan", k))
            || MixChannels.Text(name => mixer.Parameters.FirstOrDefault(p => p.Name == name)?.Value, "pan", k) is not ("c" or "centre" or "center" or "0"));
    }

    // whether a twin reads floats from its input and gives floats on, as the float segments of the planner need it (SegmentPlanner.UsesFloat)
    private static bool ReadsFloat(IStreamingEffect? twin, bool keyed) =>
        keyed ? twin is IFloatKeyedStreamingEffect k && k.TakesFloat(true) : twin is IFloatStreamingEffect f && f.TakesFloat(true);
}
