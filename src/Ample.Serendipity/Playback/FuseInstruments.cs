using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>The live instrument at the bottom of a Fuse chain (W18, W20, W21): the block's twin, with the seed and the bars the build gives the block.</summary>
public static class FuseInstruments
{
    /// <summary>What cuts a sampler 2.0 or a drum block: the clips it reads under its choke inputs, and the notes and drum hits that cut its choke groups.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="block">The instrument.</param>
    /// <returns>The feeds: empty when nothing cuts it.</returns>
    public static IReadOnlyList<FromLine> ChokeFeedsOf(AmpleDocument doc, BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(block);
        return StreamingInstruments.ChokeFeeds(block, doc.Blocks);
    }

    /// <summary>The hits of a drum block that cut a choke group, as its build writes them; null when they cannot be worked out.</summary>
    /// <param name="spec">The templates.</param>
    /// <param name="projectRoot">The project.</param>
    /// <param name="doc">The parsed song.</param>
    /// <param name="feed">The link: the drum block and its output for the group.</param>
    /// <param name="rate">The device rate.</param>
    /// <returns>The notes data, or null.</returns>
    public static byte[]? DrumCutsOf(SpecData spec, string projectRoot, AmpleDocument doc, FromLine feed, int rate)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(feed);
        if (doc.Blocks.FirstOrDefault(b => b.Name == feed.Block) is not { } drum || !spec.Templates.TryGetValue(drum.Type, out TemplateSpec? template)) return null;
        int length = BuildEngine.EffectiveBars(drum, doc, BuildFiles.Of(projectRoot, StudioSession.FindAmpleRoot()), spec);
        return StreamingInstruments.CutsOf(drum, template, feed.Output, FusePlan.From(FusePlan.TimingOf(doc, rate), drum, doc, spec), length,
            BuildEngine.RenderSeed(doc, drum), projectRoot, DrumKitSources.VoiceBlocks(doc.Blocks));
    }

    /// <summary>Makes the twin of an instrument block, or null when it has none (its take plays then).</summary>
    /// <param name="spec">The templates.</param>
    /// <param name="projectRoot">The project.</param>
    /// <param name="doc">The parsed song.</param>
    /// <param name="block">The instrument.</param>
    /// <param name="notes">The notes it gets (the take of the block that makes them), or null when it plays from its own text.</param>
    /// <param name="rate">The device rate.</param>
    /// <returns>The instrument, or null.</returns>
    /// <remarks>
    /// Z56: every instrument is as long as the build makes its take: an instrument that plays (it is not arranged, its notes come in on the notes input)
    /// gets <see cref="BuildEngine.EffectiveBars"/> bars, the same rule for the synth, the bass and the piano.
    /// </remarks>
    /// <param name="measures">The measures of the SoundFont twins of the project (a gm take is measured once), or null.</param>
    /// <param name="key">The take of the block on its key input (a synth 2.0 that follows it), or null.</param>
    /// <param name="output">The output of the block the chain reads (a sequencer's lane), or null for its main sound.</param>
    /// <param name="chokeInputs">
    /// The notes and hits that cut it (by input name, see <see cref="ChokeFeedsOf"/>), or null when nothing does. The caller asks for them first: a twin without them rings on.
    /// </param>
    /// <param name="trackers">The players the trackers of the tree share, or null: a tracker then has one of its own.</param>
    /// <param name="steered">What the controls of the block steer; a block that a control steers has no twin without it, or when it says something else by now.</param>
    /// <param name="oneKey">Whether the notes are one key that is tried and not those of the song, so the gaps of the song say nothing about them.</param>
    public static IStreamingInstrument? Create(
        SpecData spec, string projectRoot, AmpleDocument doc, BlockNode block, byte[]? notes, int rate, TwinMeasures? measures = null, byte[]? key = null,
        IReadOnlyDictionary<string, byte[]>? chokeInputs = null, string? output = null, Ample.Audio.Tracker.TrackerTileTable? trackers = null, SteeredValues? steered = null, bool oneKey = false)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(block);
        if (!spec.Templates.TryGetValue(block.Type, out TemplateSpec? template)) return null;
        if (!oneKey) notes = PlayedNotes.WithStops(block, notes, doc);
        int length = BuildEngine.EffectiveBars(block, doc, BuildFiles.Of(projectRoot, StudioSession.FindAmpleRoot()), spec);
        ulong seed = BuildEngine.RenderSeed(doc, block);   // as Build: a seed-free type (the synth) renders with 0
        StreamTiming timing = FusePlan.From(FusePlan.TimingOf(doc, rate), block, doc, spec);   // a song with later tempos: the clock from the bar the block starts at
        ModuleMidiTwin? midi = BuildEngine.ModuleMidiFor(projectRoot, doc, block, null, timing, length);
        using IDisposable? points = steered?.Use();   // the twin copies the points when it is made
        if (ControlLines.Of(block, spec).Count > 0)
        {
            if (steered?.Holds(FuseParameters.Of(block, spec, AmpleVersions.Of(doc))) != true) return null;
            block = steered.Apply(block);
        }

        // speech is made beside the sound, not in it: only this tree, which plays at the pace of the sound, may ask for that twin
        IStreamingInstrument? twin = block.Type == "speech" ? StreamingInstruments.SpeechInRealTime(block, template, notes, timing, length, seed, projectRoot) : StreamingInstruments.Create(
            // the song's drum-voice blocks make a synth: kit
            block, template, notes, timing, length, seed, projectRoot, midi, measures, key, DrumKitSources.VoiceBlocks(doc.Blocks), chokeInputs, output, trackers);
        return twin is null ? null : ChannelFold.Wrap(twin, ChannelMode.Of(block, doc));   // Z83: the module MIDI and the channel mode of the block, as Build does
    }
}
