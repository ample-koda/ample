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

    // a line of the block without its 1.x settings: the line as it is when it has none, null when nothing else stands on it
    private static string? Kept(string line)
    {
        string code = Comments.WithoutTrailing(line);
        // the reader of statements knows a text: a ; inside quotes ends nothing (a 1.x synth has no braces, so the version does not matter here)
        List<string> settings = [.. Statements.Split(code, 1).Select(x => x.Text)];
        bool Old(string setting) => SynthVersions.OneParameters.Contains(setting.Split([' ', '\t'], 2)[0]);
        if (!settings.Any(Old)) return line;
        List<string> stay = [.. settings.Where(x => !Old(x))];
        if (stay.Count == 0) return null;
        return line[..(line.Length - line.TrimStart().Length)] + string.Join("; ", stay) + (code.Length < line.Length ? "  " + line[code.Length..].TrimStart() : string.Empty);
    }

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

        // the old settings go one by one, not by their lines: a line can hold more than one setting, and a block on one line is one line (it is written over several lines here)
        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (block.Line < 0 || block.CloseLine < block.Line || block.CloseLine >= lines.Length) return new Result(null, [], $"{block.Name} is not complete; fix it first.");
        IReadOnlyList<string> own = block.CloseLine == block.Line && OneLineBlock.Read(lines[block.Line]) is { Problem: null } form
            ? OneLineBlock.Lines(lines[block.Line], form)
            : lines[block.Line..(block.CloseLine + 1)];
        if (own.Count < 2) return new Result(null, [], $"{block.Name} cannot be read as a block; write it over several lines first.");
        string indent = own[0][..(own[0].Length - own[0].TrimStart().Length)] + "  ";
        List<string> result = [.. lines[..block.Line], own[0], .. add.Select(a => indent + a)];
        for (int i = 1; i < own.Count - 1; i++)
        {
            if (Kept(own[i]) is { } kept) result.Add(kept);
        }

        result.Add(own[^1]);
        result.AddRange(lines[(block.CloseLine + 1)..]);
        return new Result(string.Join('\n', result), notes, null);
    }
}
