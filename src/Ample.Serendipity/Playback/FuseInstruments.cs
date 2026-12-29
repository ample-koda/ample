using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>The live instrument at the bottom of a Fuse chain (W18, W20, W21): the block's twin, with the seed and the bars the build gives the block.</summary>
public static class FuseInstruments
{
    /// <summary>The notes that cut a sampler 2.0: the clips it reads under its choke inputs and the choke group's.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="block">The instrument.</param>
    /// <returns>The feeds: empty when nothing cuts it.</returns>
    public static IReadOnlyList<FromLine> ChokeFeedsOf(AmpleDocument doc, BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(block);
        return StreamingInstruments.ChokeFeeds(block, doc.Blocks);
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
    /// <param name="chokeInputs">The notes that cut a sampler 2.0 (by input name, see <see cref="ChokeFeedsOf"/>), or null when it has none: a sampler that is cut and gets none has no twin.</param>
    /// <param name="trackers">The players the trackers of the tree share, or null: a tracker then has one of its own.</param>
    public static IStreamingInstrument? Create(
        SpecData spec, string projectRoot, AmpleDocument doc, BlockNode block, byte[]? notes, int rate, TwinMeasures? measures = null, byte[]? key = null,
        IReadOnlyDictionary<string, byte[]>? chokeInputs = null, string? output = null, Ample.Audio.Tracker.TrackerTileTable? trackers = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(block);
        if (!spec.Templates.TryGetValue(block.Type, out TemplateSpec? template)) return null;
        if (StreamingInstruments.LiveLoadReason(block) is not null) return null;   // too heavy for the audio thread: its take plays
        int length = BuildEngine.EffectiveBars(block, doc, BuildFiles.Of(projectRoot, StudioSession.FindAmpleRoot()), spec);
        ulong seed = BuildEngine.RenderSeed(doc, block);   // as Build: a seed-free type (the synth) renders with 0
        StreamTiming timing = FusePlan.From(FusePlan.TimingOf(doc, rate), block, doc, spec);   // a song with later tempos: the clock from the bar the block starts at
        ModuleMidiTwin? midi = BuildEngine.ModuleMidiFor(projectRoot, doc, block, null, timing, length);
        IStreamingInstrument? twin = StreamingInstruments.Create(
            // the song's drum-voice blocks make a synth: kit
            block, template, notes, timing, length, seed, projectRoot, midi, measures, key, DrumKitSources.VoiceBlocks(doc.Blocks), chokeInputs, output, trackers);
        return twin is null ? null : ChannelFold.Wrap(twin, ChannelMode.Of(block, doc));   // Z83: the module MIDI and the channel mode of the block, as Build does
    }
}
