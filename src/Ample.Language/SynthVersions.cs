namespace Ample.Language;

/// <summary>
/// The rule of the <c>synth</c> block 2.0 (plan instrument-depth ID06): a synth that has sections (osc, filter, env, lfo, mod ...) runs on the voice engine and reads its
/// sound from them; a synth without sections is the 1.x synth, byte for byte, so no old song changes. The flat options of the 1.x synth (wave, attack, decay, sustain,
/// release, detune, cutoff) next to sections would be ignored, so that is an error. gain, enabled and channels stay options of the block in both. One rule, one function:
/// the parser calls <see cref="Problems"/>, the build reads <see cref="IsTwo"/>.
/// </summary>
public static class SynthVersions
{
    /// <summary>The options only the 1.x synth reads.</summary>
    public static readonly IReadOnlyList<string> OneParameters = ["wave", "attack", "decay", "sustain", "release", "detune", "cutoff"];

    /// <summary>Whether a block is a 2.0 synth (it has sections).</summary>
    /// <param name="block">The block.</param>
    /// <returns>True for a synth with sections.</returns>
    public static bool IsTwo(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Type == "synth" && block.Sections.Count > 0;
    }

    /// <summary>The flat options of the 1.x synth written in a 2.0 synth: (parameter, message, hint).</summary>
    /// <param name="block">The block.</param>
    /// <returns>The problems.</returns>
    public static IEnumerable<(Parameter Parameter, string Message, string Hint)> Problems(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!IsTwo(block)) yield break;
        foreach (Parameter p in block.Parameters.Where(p => OneParameters.Contains(p.Name)))
        {
            yield return (p, $"{p.Name} {p.Value.Trim()} is an option of the 1.x synth: this synth has sections, so its sound comes from them and the option would be ignored.",
                "Write it in a section instead (osc 1 { wave saw }, amp { attack 5 ms }, filter 1 { cutoff 900 Hz }), or remove the sections for the 1.x synth.");
        }
    }
}
