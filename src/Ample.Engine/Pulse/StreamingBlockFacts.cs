using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Engine.Pulse;

/// <summary>
/// The compile-time facts of the live twins (plan 8.3): <c>StreamingEffects.Create</c> gives a twin or null for the values the song writes, and the twin says if it
/// is exact and how much look-ahead it adds; <c>MemoryOf</c> gives the warm-up. The question applies to the blocks of the Effects category only; an instrument,
/// a mixer or a source is not an effect twin.
/// </summary>
/// <param name="sampleRate">The song rate.</param>
/// <param name="tempo">The song's tempo, which places the bars of an automated value.</param>
/// <param name="beatsPerBar">The beats in a bar.</param>
/// <param name="hasAnalysis">Whether the analysis of a measured block (normalize, vocoder, denoise, convolution) is cached; null: none is.</param>
/// <param name="hasTake">Whether a block made outside the song has a take (the caller knows its store); null: none has.</param>
/// <param name="projectRoot">The project folder; a block that runs a program of the machine (the plugin effect) has a twin only with it. Null: its take plays.</param>
public sealed class StreamingBlockFacts(int sampleRate = 44100, double tempo = 120, double beatsPerBar = 4, Func<BlockNode, bool>? hasTake = null,
    Func<BlockNode, bool>? hasAnalysis = null, string? projectRoot = null)
    : IPulseFacts
{
    /// <inheritdoc/>
    public TwinFact? TwinOf(BlockNode block, TemplateSpec blockSpec)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(blockSpec);
        if (blockSpec.Category != "Effects") return null;
        // an effect with sections (2.0) without a twin of its own is a take, as in Fuse (FuseChain)
        if (block.Sections.Count > 0 && StreamingEffects.SectionReason(block.Type) is { } noTwin) return new TwinFact(false, false, 0, 0, Why: "has " + noTwin + ".");
        EffectSections? sections = block.Sections.Count > 0 ? new EffectSections(block.Sections, blockSpec.Sections) : null;

        // a distortion's oversample: the block's word, else its block's version (the planner hands stepped blocks), never the template's word
        string Text(string name) => name == "oversample" && block.Type == "distortion" ? Ample.Language.DistortionVersions.OversampleOf(block, Ample.Language.AmpleVersions.Current)
            : name == "model" && block.Type == "filter" ? Ample.Language.FilterVersions.ModelOf(block)
            : Ample.Language.CompressorKnee.NotWritten(block, name) ? string.Empty
            : name == "curves" && Ample.Language.RoomCurves.Types.Contains(block.Type)
                ? Ample.Language.RoomCurves.WordOf(block, Ample.Language.AmpleVersions.Current)
            : name == "math" ? Ample.Language.MathReading.WordOf(block, Ample.Language.AmpleVersions.Current)
            : block.Parameters.LastOrDefault(p => p.Name == name) is { } own ? Ample.Language.UnitValues.Of(block.Type, name, own.Value)
            : StreamingEffects.PresetText(block, name) ?? blockSpec.Parameters.GetValueOrDefault(name) ?? string.Empty;
        int samplesPerBar = (int)Math.Round(sampleRate * 60.0 * beatsPerBar / Math.Max(1, tempo));
        // the facts of a song of the current version with 16-bit takes, as Text above reads it (no caller hands a song)
        StreamTiming timing = new(1, samplesPerBar, sampleRate, sampleRate, beatsPerBar, Ample.Language.AmpleVersions.Current, false, false);
        bool keyed = block.Froms.Any(f => blockSpec.Inputs.FirstOrDefault(p => p.Name == f.Input || p.Stream == f.Input || p.Stream == f.RawInput)?.Pulse?.Role == "key");
        int Memory() => StreamingEffects.MemoryOf(block.Type, Text, sampleRate, sections);
        EffectHost? host = projectRoot is { Length: > 0 } ? new EffectHost(projectRoot, block) : null;
        IStreamingEffect? twin = StreamingEffects.Create(block.Type, Text, sampleRate, 2, false, timing, keyed, sections: sections, host: host);
        if (twin is not null) return new TwinFact(true, twin.Exact, twin.LatencyFrames, Memory());
        if (StreamingEffects.SectionedReason(block.Type, Text, sampleRate, 2, sections, timing) is { } sectioned) return new TwinFact(false, false, 0, 0, Why: sectioned);
        if (StreamingEffects.Measured(block.Type))
        {
            // made by the host from what it measures first: a twin once the analysis is there, unless the engine says it cannot run live with these values
            string? measured = StreamingEffects.MeasuredReason(block.Type, Text, keyed, sampleRate);
            return measured is null ? new TwinFact(true, true, 0, Memory(), Measured: true) : new TwinFact(false, false, 0, 0, Why: measured);
        }

        // a twin that is made only where an approximation is allowed (the pitch shift) counts as an inexact twin
        twin = StreamingEffects.Create(block.Type, Text, sampleRate, 2, false, timing, keyed, approximate: true, sections: sections, host: host);
        if (twin is not null) return new TwinFact(true, false, twin.LatencyFrames, Memory());
        return new TwinFact(false, false, 0, 0, Why: StreamingEffects.TakeReason(block.Type, Text));
    }

    /// <inheritdoc/>
    public bool HasTake(BlockNode block) => hasTake?.Invoke(block) ?? false;

    /// <inheritdoc/>
    public bool HasAnalysis(BlockNode block) => hasAnalysis?.Invoke(block) ?? false;
}
