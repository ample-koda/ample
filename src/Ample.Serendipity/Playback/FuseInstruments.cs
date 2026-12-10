using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>The live instrument at the bottom of a Fuse chain (W18, W20, W21): the block's twin, with the seed and the bars the build gives the block.</summary>
public static class FuseInstruments
{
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
    /// gets <see cref="BuildEngine.EffectiveBars(BlockNode, AmpleDocument, string, SpecData?)"/> bars, the same rule for the synth, the bass and the piano.
    /// </remarks>
    /// <param name="measures">The measures of the SoundFont twins of the project (a gm take is measured once), or null.</param>
    public static IStreamingInstrument? Create(
        SpecData spec, string projectRoot, AmpleDocument doc, BlockNode block, byte[]? notes, int rate, TwinMeasures? measures = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(block);
        if (!spec.Templates.TryGetValue(block.Type, out TemplateSpec? template)) return null;
        if (StreamingInstruments.LiveLoadReason(block) is not null) return null;   // too heavy for the audio thread: its take plays
        int length = BuildEngine.EffectiveBars(block, doc, projectRoot, spec);
        ulong seed = BuildEngine.SongSeed(doc, block);
        StreamTiming timing = FusePlan.TimingOf(doc, rate);
        ModuleMidiTwin? midi = BuildEngine.ModuleMidiFor(projectRoot, doc, block, null, timing, length);
        IStreamingInstrument? twin = StreamingInstruments.Create(block, template, notes, timing, length, seed, projectRoot, midi, measures);
        return twin is null ? null : ChannelFold.Wrap(twin, ChannelMode.Of(block, doc));   // Z83: the module MIDI and the channel mode of the block, as Build does
    }
}
