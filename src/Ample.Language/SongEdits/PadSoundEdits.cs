using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>A sound file on a pad.</summary>
/// <param name="Pitch">The note that plays it.</param>
/// <param name="Folder">The sample folder in the project.</param>
/// <param name="Sample">The name of the file without its extension.</param>
public sealed record PadSound(int Pitch, string Folder, string Sample);

/// <summary>
/// The own sounds of the pads: each one is a voice of its own in the <c>map</c> of a drums block, named after the note that plays it (<c>note-100:samples/kit/door</c>). The notes
/// are ones that General MIDI has no drum for, so the voices of the kit, the patterns of the song and the other pads stay as they are.
/// </summary>
public static partial class PadSoundEdits
{
    /// <summary>The first note for an own sound: the drums of General MIDI end at 81.</summary>
    public const int First = 82;

    /// <summary>The last note.</summary>
    public const int Last = 127;

    private const string Prefix = "note-";
    private const string Rest = "................";

    /// <summary>Gets the edits of this family by type.</summary>
    internal static IEnumerable<KeyValuePair<string, SongEditRule>> Rules { get; } =
    [
        new("pad.sound", (text, op, ctx) => Set(text, ctx, op.TextOrNull("block"), op.Whole("note"), op.Text("folder"), op.Text("sample"))),
        new("pad.sound.remove", (text, op, ctx) => Remove(text, ctx, op.Text("block"), op.Whole("note"))),
    ];

    /// <summary>The voice that a note plays.</summary>
    /// <param name="pitch">The note.</param>
    /// <returns>Its name.</returns>
    public static string VoiceOf(int pitch) => Prefix + pitch.ToString(CultureInfo.InvariantCulture);

    /// <summary>The note that plays a voice.</summary>
    /// <param name="voice">The name of the voice.</param>
    /// <returns>The note, or null for a voice that is no own sound.</returns>
    public static int? PitchOf(string voice)
    {
        ArgumentNullException.ThrowIfNull(voice);
        return voice.StartsWith(Prefix, StringComparison.Ordinal) && int.TryParse(voice.AsSpan(Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int pitch)
            && pitch is >= First and <= Last && VoiceOf(pitch) == voice ? pitch : null;
    }

    /// <summary>The own sounds of a block.</summary>
    /// <param name="block">The block, or null.</param>
    /// <returns>The sounds by their notes; empty for a block that is no drums block.</returns>
    public static IReadOnlyList<PadSound> Of(BlockNode? block)
    {
        if (block?.Type != "drums") return [];
        List<PadSound> found = [];
        foreach (string entry in Entries(block))
        {
            int colon = entry.IndexOf(':', StringComparison.Ordinal), slash = entry.LastIndexOf('/');
            if (colon <= 0 || slash <= colon || PitchOf(entry[..colon].Trim()) is not { } pitch) continue;
            found.Add(new PadSound(pitch, entry[(colon + 1)..slash].Trim(), entry[(slash + 1)..].Trim()));
        }

        return [.. found.OrderBy(s => s.Pitch)];
    }

    /// <summary>
    /// Whether a drums block holds own sounds and nothing else: its kit is the folder of those files. The song had no drums when the first one came; every other pad keeps the
    /// General MIDI kit, and the block plays nothing by itself.
    /// </summary>
    /// <param name="block">The block, or null.</param>
    /// <returns>True for such a block.</returns>
    public static bool IsOwnOnly(BlockNode? block) => block is not null && Of(block) is { Count: > 0 } own && own.Any(s => s.Folder == Value(block, "kit"));

    /// <summary>A note for a new own sound.</summary>
    /// <param name="block">The drums block, or null.</param>
    /// <param name="given">The notes that pads have already, also those of a sound in another song; or null.</param>
    /// <returns>The first free one from 100 on, then those before it; null when all are used.</returns>
    public static int? FreePitch(BlockNode? block, IEnumerable<int>? given = null)
    {
        HashSet<int> used = [.. Of(block).Select(s => s.Pitch), .. given ?? []];
        foreach (int pitch in Enumerable.Range(100, Last - 99).Concat(Enumerable.Range(First, 100 - First))) if (!used.Contains(pitch)) return pitch;
        return null;
    }

    /// <summary>Whether the pattern of a block plays the sound of a note: another file there would change the song.</summary>
    /// <param name="block">The drums block, or null.</param>
    /// <param name="pitch">The note.</param>
    /// <returns>True when it does.</returns>
    public static bool IsPlayed(BlockNode? block, int pitch)
    {
        string voice = VoiceOf(pitch);
        // a lane of rests plays nothing: the block that is there for the pads only has one
        return block is not null && block.Parameters.Any(p =>
            p.Name == voice || (p.Name is "pattern" or "patterns" && Lane().Matches(p.Value).Any(m => m.Groups[1].Value.Equals(voice, StringComparison.OrdinalIgnoreCase)
                && m.Groups[2].Value.Any(c => c != '.'))));
    }

    /// <summary>Gives a note a sound of the project.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The drums block; null makes one that holds own sounds only (<see cref="IsOwnOnly"/>).</param>
    /// <param name="pitch">The note, <see cref="First"/> to <see cref="Last"/>.</param>
    /// <param name="folder">The sample folder in the project.</param>
    /// <param name="sample">The file without its extension.</param>
    /// <returns>The new text, or why it was refused.</returns>
    public static SongEditResult Set(string text, SongEditContext context, string? block, int pitch, string folder, string sample)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(sample);
        if (pitch is < First or > Last) return SongEditResult.Refuse($"A pad sound has a note from {First} to {Last}.");
        if (!Folder().IsMatch(folder) || !Name().IsMatch(sample)) return SongEditResult.Refuse("The sound has a name that a song cannot hold.");
        EditSteps steps = new(text, context);
        string name;
        if (block is null)
        {
            HashSet<string> taken = [.. steps.Doc.Blocks.Select(b => b.Name)];
            name = "pads";
            for (int i = 2; taken.Contains(name); i++) name = "pads" + i.ToString(CultureInfo.InvariantCulture);
            string made = name;
            steps.Do(d => Edits.AddBlock(d, steps.Spec, "drums", made));
            steps.Do(d => Edits.SetParameter(d, made, "kit", folder, steps.Spec));
            steps.Do(d => Edits.SetParameter(d, made, "pattern", Silent(VoiceOf(pitch)), steps.Spec));   // it is there for the pads
        }
        else
        {
            if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } drums) return SongEditResult.Refuse($"There is no block {block}.");
            if (Of(drums).FirstOrDefault(s => s.Pitch == pitch) is { } other && (other.Folder, other.Sample) != (folder, sample))
            {
                return SongEditResult.Refuse($"Note {pitch.ToString(CultureInfo.InvariantCulture)} has a sound already ({other.Sample}).");   // a new sound is a new voice
            }

            if (drums.Type != "drums") return SongEditResult.Refuse($"{block} ({drums.Type}) takes no sound files. A drums block does.");
            string kit = Value(drums, "kit");
            if (kit == DrumKitCatalog.Legacy || DrumKitCatalog.LegacySpellings.Contains(kit, StringComparer.Ordinal))
            {
                return SongEditResult.Refuse($"The kit of {block} ({kit}) takes no sound files. Choose another kit.");
            }

            name = block;
        }

        string voice = VoiceOf(pitch);
        BlockNode? now = steps.Error is null ? steps.Doc.Blocks.First(b => b.Name == name) : null;
        List<string> entries = [.. (now is null ? [] : Entries(now)).Where(e => !IsOf(e, voice)), $"{voice}:{folder}/{sample}"];
        steps.Do(d => Edits.SetParameter(d, name, "map", Quoted(entries), steps.Spec));
        return steps.Result();
    }

    /// <summary>Takes the sound of a note away. The file stays.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The drums block.</param>
    /// <param name="pitch">The note.</param>
    /// <returns>The new text (the same when the note has no sound), or why it was refused.</returns>
    public static SongEditResult Remove(string text, SongEditContext context, string block, int pitch)
    {
        EditSteps steps = new(text, context);
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } drums || Of(drums).All(s => s.Pitch != pitch)) return SongEditResult.Of(text);
        string voice = VoiceOf(pitch);
        if (IsPlayed(drums, pitch)) return SongEditResult.Refuse($"The pattern of {block} plays this sound ({voice}).");
        List<string> left = [.. Entries(drums).Where(e => !IsOf(e, voice))];
        if (IsOwnOnly(drums))
        {
            // the last one takes the block along, unless something reads it
            if (Of(drums).Count == 1 && steps.Doc.Blocks.All(b => b.Froms.All(f => f.Block != block)))
            {
                steps.Do(d => Edits.RemoveBlock(d, block));
                return steps.Result();
            }

            // a voice that is gone cannot be in the lane of rests either
            string pattern = Value(drums, "pattern");
            if (Of(drums).FirstOrDefault(s => s.Pitch != pitch) is { } stays && pattern == voice + ":" + Rest)
            {
                steps.Do(d => Edits.SetParameter(d, block, "pattern", Silent(VoiceOf(stays.Pitch)), steps.Spec));
            }
        }

        steps.Do(d => left.Count == 0 ? Edits.RemoveParameter(d, block, "map") : Edits.SetParameter(d, block, "map", Quoted(left), steps.Spec));
        return steps.Result();
    }

    private static string Silent(string voice) => "\"" + voice + ":" + Rest + "\"";

    private static string Value(BlockNode block, string name) => block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"').Trim() ?? string.Empty;

    private static string[] Entries(BlockNode block) => Value(block, "map").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool IsOf(string entry, string voice) =>
        entry.IndexOf(':', StringComparison.Ordinal) is > 0 and var colon && entry[..colon].Trim().Equals(voice, StringComparison.OrdinalIgnoreCase);

    private static string Quoted(IEnumerable<string> entries) => "\"" + string.Join(';', entries) + "\"";

    [GeneratedRegex(@"\A[A-Za-z0-9_-]+(/[A-Za-z0-9_-]+)+\z", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Folder();

    // a lane of a pattern: the voice and its cells, without the options after an at sign
    [GeneratedRegex(@"([A-Za-z][A-Za-z0-9_-]*):([^\s"";|@]*)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Lane();

    [GeneratedRegex(@"\A[a-z0-9_-]+\z", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Name();
}
