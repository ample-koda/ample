using System.Globalization;

namespace Ample.Language;

/// <summary>
/// A choke group of the sampler 2.0 (knowledge L6, Q13): a number from 1 to 128 or a name (<c>hats</c>), written as <c>group</c> and <c>cuts</c> of a zone
/// or of the <c>choke</c> section. One reader for both, so a value is taken or refused the same way everywhere.
/// </summary>
public static class ChokeGroup
{
    /// <summary>The highest number a group can have.</summary>
    public const int MaxNumber = 128;

    /// <summary>The longest name of a group.</summary>
    public const int MaxName = 32;

    /// <summary>Reads a written group: "" (and 0) is none, a number 1 to 128 stays a number, a name is lower case.</summary>
    /// <param name="written">The value as written, quoted or not.</param>
    /// <param name="key">The group, "" for none.</param>
    /// <param name="error">Why the value is refused, or null.</param>
    /// <returns>Whether the value is a group.</returns>
    public static bool TryRead(string? written, out string key, out string? error)
    {
        string text = (written ?? string.Empty).Trim().Trim('"').Trim();
        key = string.Empty;
        error = null;
        if (text.Length == 0) return true;
        if (char.IsAsciiDigit(text[0]) || text[0] is '-' or '+' or '.')
        {
            if (text.All(char.IsAsciiDigit) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n <= MaxNumber)
            {
                key = n == 0 ? string.Empty : n.ToString(CultureInfo.InvariantCulture);
                return true;
            }

            error = $"group {text} is not a number from 0 to {MaxNumber} or a name";
            return false;
        }

        string name = text.ToLowerInvariant();
        if (name.Length > MaxName || !char.IsAsciiLetterLower(name[0]) || !name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '_'))
        {
            error = $"group {text} is not a number from 0 to {MaxNumber} or a name (a letter, then letters, digits, - or _, at most {MaxName})";
            return false;
        }

        key = name;
        return true;
    }

    /// <summary>
    /// The groups of a block as small numbers for a renderer that counts in numbers: a number keeps its value, a name gets a number above 128 by its place
    /// among the names of the block in ordinal order. The same names give the same numbers in every block that has them all.
    /// </summary>
    /// <param name="keys">The groups that were read (<see cref="TryRead"/>).</param>
    /// <returns>The number of every group, 0 for none.</returns>
    public static IReadOnlyDictionary<string, int> Numbers(IEnumerable<string> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        Dictionary<string, int> numbers = new(StringComparer.Ordinal) { [string.Empty] = 0 };
        string[] names = [.. keys.Where(k => k.Length > 0 && !char.IsAsciiDigit(k[0])).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        for (int i = 0; i < names.Length; i++) numbers[names[i]] = MaxNumber + 1 + i;
        foreach (string k in keys.Where(k => k.Length > 0 && char.IsAsciiDigit(k[0]))) numbers[k] = int.Parse(k, CultureInfo.InvariantCulture);
        return numbers;
    }

    /// <summary>The group of a section option of a block (<c>choke</c> or a zone), "" when it is not written or not a group (the renderer reports that).</summary>
    /// <param name="section">The section, or null.</param>
    /// <param name="option">group or cuts.</param>
    public static string Of(SectionNode? section, string option)
    {
        string? written = section?.Parameters.LastOrDefault(p => p.Name == option)?.Value;
        return TryRead(written, out string key, out _) ? key : string.Empty;
    }

    /// <summary>
    /// The links a block gets from its groups (a sampler 2.0 with <c>choke { group hats }</c>, a drum voice with <c>voice open { choke { group hats } }</c>):
    /// the notes of every other sampler 2.0 of the song whose <c>cuts</c> names one of them, and the output <c>choke~&lt;group&gt;</c> of every drum block
    /// with a voice that cuts it, as connections to the input <c>choke~&lt;group&gt;~&lt;block&gt;</c>. Empty for a block in no group. The build reads
    /// them like written connections (order, plan, inputs), so a note of a block of the group cuts on the same sample as a written <c>-> choke</c>.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="blocks">The blocks of the song.</param>
    public static IReadOnlyList<FromLine> Links(BlockNode block, IEnumerable<BlockNode> blocks)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(blocks);
        HashSet<string> groups = GroupsOf(block);
        if (groups.Count == 0) return [];
        List<FromLine> links = [];
        foreach (BlockNode other in blocks)
        {
            if (ReferenceEquals(other, block) || other.Name == block.Name || other.Skipped || other.Flags.Contains("disabled")) continue;
            if (IsGroupedSampler(other))
            {
                string cuts = Of(other.Sections.LastOrDefault(s => s.Kind == "choke"), "cuts");
                if (!groups.Contains(cuts)) continue;
                // one input per connection: a sampler fed by two clips keeps both (an input name is a key of the inputs of a build)
                int n = 0;
                foreach (FromLine notes in other.Froms.Where(f => f.Input == "notes" && !f.Disabled))
                {
                    string input = InputName(cuts, other.Name, n++);
                    links.Add(notes with { Input = input, RawInput = input });
                }

                continue;
            }

            // a drum block whose voices cut the group: its take holds the hits of those voices (output choke~<group>); a pair of drum blocks
            // that cut each other is left out here (it would be a loop) and refused by the renderer (Loop)
            if (Loop(block, other) is not null) continue;
            foreach (string g in GroupsCut(other).Where(groups.Contains))
            {
                string output = OutputName(g), input = InputName(g, other.Name, 0);
                links.Add(new FromLine(other.Name, output, input, block.Line, other.Name, output, input));
            }
        }

        return links;
    }

    /// <summary>The choke of a voice of a drums or drum-voice block: <c>voice open { choke { group hats } }</c>.</summary>
    /// <param name="Group">The group the voice is in ("" for none): a hit of a voice or a note of a sampler whose cuts names it cuts the voice.</param>
    /// <param name="Cuts">The group a hit of the voice cuts ("" for none).</param>
    /// <param name="Self">Whether a hit of the voice cuts its own sounding hits (self on).</param>
    public sealed record VoiceChoke(string Group, string Cuts, bool Self);

    /// <summary>The voices of a drums or drum-voice block that have a choke section, by voice name (lower case). Empty for any other block.</summary>
    /// <param name="block">The block.</param>
    public static IReadOnlyDictionary<string, VoiceChoke> Voices(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        Dictionary<string, VoiceChoke> found = new(StringComparer.Ordinal);
        if (block.Type is not ("drums" or "drum-voice")) return found;
        foreach (SectionNode voice in block.Sections.Where(s => s.Kind == "voice" && !string.IsNullOrEmpty(s.Label)))
        {
            SectionNode? choke = voice.Sections.LastOrDefault(s => s.Kind == "choke");
            if (choke is null) continue;
            string self = (choke.Parameters.LastOrDefault(p => p.Name == "self")?.Value ?? string.Empty).Trim().Trim('"').Trim();
            found[voice.Label!.ToLowerInvariant()] = new VoiceChoke(Of(choke, "group"), Of(choke, "cuts"), self == "on");
        }

        return found;
    }

    /// <summary>What is wrong with the choke sections of the voices of a block (a group that is not a number or a name, self that is not on or off), or null.</summary>
    /// <param name="block">The block.</param>
    public static string? VoiceProblem(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        foreach (SectionNode voice in block.Sections.Where(s => s.Kind == "voice" && !string.IsNullOrEmpty(s.Label)))
        {
            foreach (Parameter p in voice.Sections.Where(s => s.Kind == "choke").SelectMany(s => s.Parameters))
            {
                if (p.Name is "group" or "cuts" && !TryRead(p.Value, out _, out string? error)) return $"voice {voice.Label}: {error}";
                if (p.Name == "self" && p.Value.Trim().Trim('"').Trim() is not ("on" or "off")) return $"voice {voice.Label}: self is on or off";
            }
        }

        return null;
    }

    /// <summary>The groups the voices of a drum block cut, in ordinal order: one output <c>choke~&lt;group&gt;</c> each.</summary>
    /// <param name="block">The block.</param>
    public static IReadOnlyList<string> GroupsCut(BlockNode block) =>
        [.. Voices(block).Values.Select(v => v.Cuts).Where(g => g.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>
    /// The other drum block that makes a loop with this one (each has a voice in a group the other cuts), or null. Two such blocks would each wait for the
    /// hits of the other, so the renderer refuses them: the voices of one group belong in one block.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="other">Another block of the song.</param>
    public static string? Loop(BlockNode block, BlockNode other)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(other);
        if (block.Type is not ("drums" or "drum-voice") || other.Type is not ("drums" or "drum-voice") || other.Name == block.Name) return null;
        HashSet<string> mine = GroupsOf(block), theirs = GroupsOf(other);
        return GroupsCut(other).Any(mine.Contains) && GroupsCut(block).Any(theirs.Contains) ? other.Name : null;
    }

    /// <summary>The name of the output of a drum block with the hits of the voices that cut a group.</summary>
    /// <param name="group">The group.</param>
    public static string OutputName(string group) => "choke~" + group;

    /// <summary>The group of a link input (<c>choke~&lt;group&gt;~&lt;block&gt;</c>), or null for the written <c>choke</c> and any other input.</summary>
    /// <param name="input">The name of the input.</param>
    public static string? GroupOfInput(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!input.StartsWith("choke~", StringComparison.Ordinal)) return null;
        int end = input.IndexOf('~', 6);
        return end < 0 ? null : input[6..end];
    }

    /// <summary>The block whose notes or hits come in through a link input (<c>choke~&lt;group&gt;~&lt;block&gt;</c>), or null for the written <c>choke</c> and any other input.</summary>
    /// <param name="input">The name of the input.</param>
    /// <param name="blocks">The blocks of the song.</param>
    public static BlockNode? PeerOf(string input, IEnumerable<BlockNode> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        if (GroupOfInput(input) is not { } group) return null;
        string name = input[(group.Length + 7)..];
        int more = name.IndexOf('~', StringComparison.Ordinal);
        if (more >= 0) name = name[..more];
        return blocks.FirstOrDefault(b => b.Name == name);
    }

    /// <summary>Whether an input of a sampler is a cut: the written <c>choke</c> or a link of its group.</summary>
    /// <param name="input">The name of the input.</param>
    public static bool IsChokeInput(string input) => input == "choke" || input.StartsWith("choke~", StringComparison.Ordinal);

    private static string InputName(string group, string block, int n) =>
        "choke~" + group + "~" + block + (n == 0 ? string.Empty : "~" + (n + 1).ToString(CultureInfo.InvariantCulture));

    // the groups a block is in: the group of a sampler 2.0, the groups of the voices of a drum block
    private static HashSet<string> GroupsOf(BlockNode block)
    {
        if (IsGroupedSampler(block))
        {
            string group = Of(block.Sections.LastOrDefault(s => s.Kind == "choke"), "group");
            return group.Length == 0 ? [] : [group];
        }

        return [.. Voices(block).Values.Select(v => v.Group).Where(g => g.Length > 0)];
    }

    private static bool IsGroupedSampler(BlockNode b) => b.Type == "sampler" && b.Sections.Any(s => s.Kind == "choke") && !b.Flags.Contains("disabled");
}
