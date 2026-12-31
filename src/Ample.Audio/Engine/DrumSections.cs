using System.Globalization;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>What a <c>voice</c> section of a drums block changes for one lane: where its sound comes from, its level and its pan.</summary>
/// <param name="Source">The source of the sound (a kit source with an optional <c>.sample</c>, or a synth block), or empty.</param>
/// <param name="GainCentiDb">The extra level in hundredths of a decibel.</param>
/// <param name="Pan">The pan in hundredths of a percent, 0 when not written.</param>
/// <param name="Pitch">The MIDI note a synth block plays, or null.</param>
/// <param name="LengthMs">The length of the note a synth block plays, or 0.</param>
internal sealed record VoiceOverride(string Source, int GainCentiDb, int Pan, int? Pitch, int LengthMs);

/// <summary>The <c>voice</c> sections of a drums block: <c>voice snare { source pack:big-rusty.snare  gain -3 dB  pan -20 % }</c>.</summary>
internal static class DrumSections
{
    /// <summary>The longest note a synth block plays for a lane, in milliseconds.</summary>
    public const int MaxLengthMs = 10_000;

    /// <summary>The overrides of a block by lane (lower case).</summary>
    /// <param name="block">The drums block.</param>
    /// <returns>The overrides; empty when the block has no voice section.</returns>
    /// <exception cref="AmpleException">AMP5351 for a note or a number that cannot be read.</exception>
    public static IReadOnlyDictionary<string, VoiceOverride> Of(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        Dictionary<string, VoiceOverride> found = new(StringComparer.Ordinal);
        foreach (SectionNode s in block.Sections.Where(s => s.Kind == "voice" && s.Label is not null))
        {
            string Text(string name) => s.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"').Trim() ?? string.Empty;
            string note = Text("note");
            int? pitch = null;
            if (note.Length > 0)
            {
                pitch = SampleSet.NoteOf(note) ?? (int.TryParse(note, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n <= 127 ? n : null);
                if (pitch is null) throw new AmpleException("AMP5351", $"voice {s.Label}: the note '{note}' is not a note name (C5, F#3) or a number from 0 to 127.");
            }

            int length = Math.Clamp(Decibels.Hundredths(Text("length"), 0) / 100, 0, MaxLengthMs);
            found[s.Label!.ToLowerInvariant()] = new VoiceOverride(
                Text("source"),
                block.Type == "drum-voice" ? 0 : Math.Clamp(Decibels.Hundredths(Text("gain"), 0), -2400, 1200),   // there it is in the sound itself (DrumVoiceSpec.GainDb)
                Math.Clamp(Decibels.Hundredths(Text("pan"), 0), -(PanTable.Range * 100), PanTable.Range * 100),
                pitch,
                length);
        }

        return found;
    }
}
