using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>The text of a block parameter as the engine reads it: the block's own value, else the template default (the twin of the engine's Text()).</summary>
public static class FuseParameters
{
    /// <summary>A reader of the parameters of a block, with one value replaced (the value of a knob that is being dragged, Z6) or none.</summary>
    /// <param name="block">The block.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="drafts">The parameters and the values to read for them instead.</param>
    /// <param name="songVersion">The version of the song (AmpleVersions.Of(doc)); required, see the other overload.</param>
    /// <returns>The reader.</returns>
    public static Func<string, string> Of(BlockNode block, SpecData spec, IReadOnlyList<(string Name, string Value)> drafts, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(drafts);
        Func<string, string> own = Of(block, spec, songVersion);
        return name =>
        {
            foreach ((string n, string v) in drafts)
            {
                if (n == name) return UnitValues.Of(block.Type, name, v);
            }

            // a preset that is being tried sets what the block does not write
            string? preset = drafts.FirstOrDefault(d => d.Name == "preset").Value?.Trim().Trim('"');
            return (preset is null ? null : Ample.Audio.Streaming.StreamingEffects.PresetText(block, name, preset)) ?? own(name);
        };
    }

    /// <summary>The value of a parameter of a block as the chain reads it: a draft first, then what the block writes, then the template's default.</summary>
    /// <param name="block">The block.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="songVersion">The version of the song (AmpleVersions.Of(doc)). Required: a value read from the block's text (the math word, a distortion's
    /// oversample) is the block's version's, and a reader that forgot it measured with another maths than the twin plays (#2732).</param>
    /// <param name="draft">One value being tried, or null.</param>
    /// <returns>The reader.</returns>
    public static Func<string, string> Of(BlockNode block, SpecData spec, int songVersion, (string Name, string Value)? draft = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(spec);
        spec.Templates.TryGetValue(block.Type, out TemplateSpec? template);
        return name =>
        {
            if (draft is { } d && d.Name == name) return UnitValues.Of(block.Type, name, d.Value);   // in the declared unit, as the build reads it
            // whether a tone that follows notes plays live is asked without its notes; the host gives them to the twin it makes (FuseChainHost.RingNotesOfAsync)
            if (name == Ample.Audio.Streaming.StreamingEffects.RingNotes) return Ample.Audio.Streaming.StreamingEffects.NoHeldNotes;
            if (name == "envelope" && block.Type is "compressor" or "gate" or "deesser") return Envelopes.Of(block);   // also a pin
            if (name == "rounding" && block.Type is "eq" or "filter" or "reverb") return Rounding.Of(block);   // also a pin
            if (name == "model" && block.Type == "filter") return FilterVersions.ModelOf(block);   // also a pin: a filter kept at 1.x ignores its model
            if (CompressorKnee.NotWritten(block, name)) return string.Empty;   // mode nectar has a knee of its own
            // a distortion's oversample: the block's word, else its block's version (a component file's own), never the template's word
            if (name == "oversample" && block.Type == "distortion") return DistortionVersions.OversampleOf(block, songVersion);
            if (name == "curves" && RoomCurves.Types.Contains(block.Type)) return RoomCurves.WordOf(block, songVersion);   // as math: never the template's
            if (name == "math") return MathReading.WordOf(block, songVersion);   // the block's word, else its version's: never the template's
            string? own = block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"');
            return own is { Length: > 0 } ? UnitValues.Of(block.Type, name, own)
                : Ample.Audio.Streaming.StreamingEffects.PresetText(block, name) ?? template?.Parameters.GetValueOrDefault(name) ?? string.Empty;
        };
    }
}
