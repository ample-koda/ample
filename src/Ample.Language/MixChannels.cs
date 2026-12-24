using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// The level and the pan of one input of a mixer or bus as parameters of their own: <c>gain2</c> and <c>pan2</c> belong to <c>audio2</c> and go before the second item of the lists <c>gains</c> and
/// <c>pan</c>; <c>level2</c> of a send does the same for <c>levels</c>. They can follow a curve; an item of a list cannot. The web has the same rule in <c>web/lib/mix-channels.mjs</c>.
/// </summary>
public static partial class MixChannels
{
    /// <summary>The most inputs a mixer has.</summary>
    public const int Most = 16;

    /// <summary>Whether a block has such parameters.</summary>
    /// <param name="type">The block type.</param>
    /// <returns>True for a mixer, a bus and a send.</returns>
    public static bool Has(string? type) => type is "mixer" or "bus" or "send";

    /// <summary>How many inputs a mixer, bus or send has: what <c>inputs</c> says (4 when it says nothing), or more when a cable goes to a later one; a send has 4.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The inputs.</returns>
    public static int Inputs(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type == "send") return 4;
        string? written = block.Parameters.LastOrDefault(p => p.Name == "inputs")?.Value.Trim().Trim('"');
        int says = int.TryParse(written, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? Math.Clamp(n, 2, Most) : 4;
        return Math.Max(says, block.Froms.Where(f => !f.Disabled).Select(f => PortNames.LaneOf(f.Input) + 1).DefaultIfEmpty(0).Max());
    }

    /// <summary>The names of these parameters in short, for a list of what a block takes: ", gain1 to gain16, pan1 to pan16".</summary>
    /// <param name="type">The block type.</param>
    /// <returns>The text, empty for a block without them.</returns>
    public static string Range(string type) => type switch { "mixer" or "bus" => ", gain1 to gain16, pan1 to pan16", "send" => ", level1 to level4", _ => string.Empty };

    /// <summary>The names of all these parameters of a block type; empty for a block without them.</summary>
    /// <param name="type">The block type.</param>
    /// <returns>The names.</returns>
    public static IEnumerable<string> Names(string type) => type switch
    {
        "mixer" or "bus" => Enumerable.Range(1, Most).SelectMany(k => new[] { Name("gain", k), Name("pan", k) }),
        "send" => Enumerable.Range(1, 4).Select(k => Name("level", k)),
        _ => [],
    };

    /// <summary>Whether a control moves a parameter of a block: an expression that reads one (<c>gain2 -6 + 12 * sweep.level</c>), or a cable into it
    /// (<c>from sweep.level -> gain2</c>). Nobody can turn it by hand then.</summary>
    /// <param name="block">The block.</param>
    /// <param name="name">The parameter.</param>
    /// <returns>True when one does.</returns>
    public static bool Steered(BlockNode block, string name)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Froms.Any(f => !f.Disabled && f.Input == name) || ControlExpression.LooksLike((block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? string.Empty).Trim().Trim('"'));
    }

    /// <summary>The name of the parameter of an input.</summary>
    /// <param name="kind">gain, pan or level.</param>
    /// <param name="input">The input, 1 for audio1.</param>
    /// <returns>The name.</returns>
    public static string Name(string kind, int input) => kind + input.ToString(CultureInfo.InvariantCulture);

    /// <summary>What a parameter name says: gain or pan, and the input; null for any other name.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The kind (gain, pan or level) and the input, 1 for audio1.</returns>
    public static (string Kind, int Input)? Of(string? name)
    {
        string? kind = name?.StartsWith("gain", StringComparison.Ordinal) == true ? "gain" : name?.StartsWith("pan", StringComparison.Ordinal) == true ? "pan"
            : name?.StartsWith("level", StringComparison.Ordinal) == true ? "level" : null;
        if (kind is null || name!.Length == kind.Length || name[kind.Length] == '0') return null;
        return int.TryParse(name.AsSpan(kind.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int input) && input is >= 1 and <= Most ? (kind, input) : null;
    }

    /// <summary>Whether a list of the parameters of a block should name one: every other name, and of the 32 of a mixer those that are written or whose input has a cable.</summary>
    /// <param name="block">The block, or null for a new one.</param>
    /// <param name="name">The parameter.</param>
    /// <returns>True when it should.</returns>
    public static bool Shown(BlockNode? block, string name) =>
        Of(name) is not { } channel || (block is not null && (block.Parameters.Any(p => p.Name == name) || block.Froms.Any(f => !f.Disabled && PortNames.LaneOf(f.Input) == channel.Input - 1)));

    /// <summary>The list an input has an item in.</summary>
    /// <param name="kind">gain, pan or level.</param>
    /// <returns>gains, pan or levels.</returns>
    public static string List(string kind) => kind switch { "gain" => "gains", "level" => "levels", _ => "pan" };

    /// <summary>The items of a list, without its quotes; a word dB of its own is no item.</summary>
    /// <param name="list">The list, or null.</param>
    /// <returns>The items.</returns>
    public static IReadOnlyList<string> Items(string? list) =>
        [.. (list ?? string.Empty).Trim().Trim('"').Split([' ', ',', '\t', '\n'], StringSplitOptions.RemoveEmptyEntries).Where(i => !i.Equals("dB", StringComparison.OrdinalIgnoreCase))];

    /// <summary>What counts for an input: its own parameter, else its item in the list, else the value of an input that says nothing.</summary>
    /// <param name="value">Gives a parameter of the block as written, or null.</param>
    /// <param name="kind">gain, pan or level.</param>
    /// <param name="input">The input, 1 for audio1.</param>
    /// <returns>The text.</returns>
    public static string Text(Func<string, string?> value, string kind, int input)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (Own(value, kind, input) is { } own) return own;
        IReadOnlyList<string> items = Items(value(List(kind)));
        return input - 1 < items.Count ? items[input - 1] : kind switch { "gain" => "0", "level" => "-12", _ => "c" };
    }

    /// <summary>The first value of a curve, as text: what a control shows while the song stands still; null for a text that is no curve.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The value.</returns>
    public static string? FirstOfCurve(string? text) => FirstValue().Match(text ?? string.Empty) is { Success: true } found ? found.Groups[1].Value : null;

    [GeneratedRegex(@"^\s*""?\s*(?:auto\s*\([^:,)]*:|lfo\s*\([^,)]*,|env\s*\((?:[^,)]*,){4})\s*([+-]?[\d.]+)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex FirstValue();

    /// <summary>The own parameter of an input, or null when it is not written.</summary>
    /// <param name="value">Gives a parameter of the block as written, or null.</param>
    /// <param name="kind">gain, pan or level.</param>
    /// <param name="input">The input, 1 for audio1.</param>
    /// <returns>The text without quotes.</returns>
    public static string? Own(Func<string, string?> value, string kind, int input)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value(Name(kind, input))?.Trim().Trim('"').Trim() is { Length: > 0 } own ? own : null;
    }
}
