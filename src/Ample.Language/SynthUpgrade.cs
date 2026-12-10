using System.Globalization;

namespace Ample.Language;

/// <summary>
/// Turns a 1.x <c>synth</c> block into a 2.0 block with sections (plan instrument-depth ID06): the wave becomes <c>osc 1</c> (a detune becomes two unison voices), the
/// ADSR becomes <c>amp</c>, a cutoff becomes a one-pole <c>filter 1</c>; gain, enabled and channels stay options of the block. The 2.0 engine is not the 1.x engine, so the
/// sound is close but not the same: the result says what changed, and the song is only written when the person asks for it.
/// </summary>
public static class SynthUpgrade
{
    /// <summary>The result of an upgrade.</summary>
    /// <param name="Text">The song with the block upgraded, or null when it could not be.</param>
    /// <param name="Notes">What changed and what is not the same, in plain words.</param>
    /// <param name="Problem">Why it could not be done, or null.</param>
    public sealed record Result(string? Text, IReadOnlyList<string> Notes, string? Problem);

    private static string? Written(BlockNode block, string name) =>
        block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v ? v : null;

    private static string WithUnit(string value, string unit) => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? $"{value} {unit}" : value;

    /// <summary>Upgrades one synth block of a song text.</summary>
    /// <param name="text">The song.</param>
    /// <param name="block">The parsed block (a synth without sections).</param>
    /// <returns>The result.</returns>
    public static Result Upgrade(string text, BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "synth") return new Result(null, [], $"{block.Name} is a {block.Type} block, not a synth.");
        if (SynthVersions.IsTwo(block)) return new Result(null, [], $"{block.Name} is a synth 2.0 already: it has sections.");
        string wave = Written(block, "wave") ?? "saw";
        List<string> notes = [];
        if (wave == "noise")
        {
            wave = "white";
            notes.Add("wave noise is wave white now (the 2.0 synth also has pink and brown noise).");
        }

        string detune = Written(block, "detune") ?? "0";
        bool detuned = double.TryParse(detune, NumberStyles.Float, CultureInfo.InvariantCulture, out double cents) && cents > 0;
        string sustain = Written(block, "sustain") ?? "70";
        List<string> add = [];
        add.Add(detuned
            ? $"osc 1 {{ wave {wave}  unison {{ voices 2  detune {(cents * 2).ToString(CultureInfo.InvariantCulture)} cents }} }}"
            : $"osc 1 {{ wave {wave} }}");
        if (detuned) notes.Add($"detune {detune} is two unison voices now (detune {(cents * 2).ToString(CultureInfo.InvariantCulture)} cents is the distance between the outer voices).");
        if (Written(block, "cutoff") is { } cutoff)
        {
            add.Add($"filter 1 {{ type lowpass  model clean  slope 6  cutoff {WithUnit(cutoff, "Hz")} }}");
            notes.Add("the cutoff is a filter 1 section with a one-pole low pass (slope 6, model clean); the 2.0 filter has more types and models.");
        }

        add.Add($"amp {{ attack {WithUnit(Written(block, "attack") ?? "10", "ms")}  decay {WithUnit(Written(block, "decay") ?? "200", "ms")}  sustain {WithUnit(sustain, "%")}  "
            + $"release {WithUnit(Written(block, "release") ?? "250", "ms")} }}");
        notes.Add("the voice engine of the 2.0 synth is not the 1.x synth: the sound is close, not the same (envelope shapes, the filter and the level differ a little). Listen before you keep it.");

        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        HashSet<int> drop = [.. block.Parameters.Where(p => SynthVersions.OneParameters.Contains(p.Name)).Select(p => p.Line)];
        const string indent = "  ";
        List<string> result = [];
        for (int i = 0; i < lines.Length; i++)
        {
            if (drop.Contains(i)) continue;
            result.Add(lines[i]);
            if (i == block.Line) result.AddRange(add.Select(a => indent + a));
        }

        return new Result(string.Join('\n', result), notes, null);
    }
}
