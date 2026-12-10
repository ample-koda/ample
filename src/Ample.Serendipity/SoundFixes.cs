using System.Globalization;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The fix buttons of the sound check (Z10, the web's <c>/api/sound-check/fix</c>): a finding may suggest <c>normalize</c> or <c>volume:-3</c>; the fix puts a
/// normalize block (peak -3 dB) or a volume block with that gain after the block, and what read the block reads the effect. Z22: the suggestion in plain words.
/// </summary>
public static class SoundFixes
{
    private const string VolumePrefix = "volume:";

    /// <summary>The label of the button (the web's words).</summary>
    /// <param name="fix">The suggested fix.</param>
    public static string Label(string fix) => fix == "normalize" ? "Add normalize" : $"Add volume {Gain(fix)} dB";

    /// <summary>The suggestion in plain words, next to the button (Z22): never the song's own syntax.</summary>
    /// <param name="fix">The suggested fix.</param>
    public static string Plain(string fix)
    {
        if (fix == "normalize") return "Suggested: bring its level up evenly, to a peak of -3 dB.";
        if (!double.TryParse(Gain(fix), NumberStyles.Float, CultureInfo.InvariantCulture, out double db)) return "Suggested: change its volume.";
        string amount = Math.Abs(db).ToString("0.#", CultureInfo.InvariantCulture);
        return db < 0 ? $"Suggested: set the volume {amount} dB lower." : $"Suggested: set the volume {amount} dB higher.";
    }

    /// <summary>"1 block has" or "3 blocks have": the sentence of the blocks without a take.</summary>
    /// <param name="count">How many blocks have no take.</param>
    public static string NotBuilt(int count) =>
        count == 1 ? "1 block has no take yet: build the song for a full check." : $"{count.ToString(CultureInfo.InvariantCulture)} blocks have no take yet: build the song for a full check.";

    /// <summary>Puts the fix into the song text, as the server does: the new text, or null with the reason.</summary>
    /// <param name="text">The song text.</param>
    /// <param name="spec">The spec.</param>
    /// <param name="block">The block the finding is about.</param>
    /// <param name="fix">The suggested fix.</param>
    public static (string? Text, string? Error) Apply(string text, SpecData spec, string block, string fix)
    {
        string? failure;
        string? next = fix switch
        {
            "normalize" => Edits.InsertEffectAfter(text, spec, block, "normalize", block + "-normalize", [("peak", "-3")], out failure),
            _ when fix.StartsWith(VolumePrefix, StringComparison.Ordinal) && double.TryParse(Gain(fix), NumberStyles.Float, CultureInfo.InvariantCulture, out _)
                => Edits.InsertEffectAfter(text, spec, block, "volume", block + "-lower", [("gain", Gain(fix))], out failure),
            _ => Unknown(out failure),
        };
        return next is null ? (null, failure ?? "The fix could not be put into the song.") : (next, null);
    }

    private static string Gain(string fix) => fix.StartsWith(VolumePrefix, StringComparison.Ordinal) ? fix[VolumePrefix.Length..] : fix;

    private static string? Unknown(out string? failure)
    {
        failure = "Unknown fix.";
        return null;
    }
}
