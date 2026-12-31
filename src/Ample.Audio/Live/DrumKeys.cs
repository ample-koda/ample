using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Live;

/// <summary>
/// The voice every key plays on a drum-voice block, for the live kit and for the names on the screen: one rule. A key that names a voice of the block (the <c>map</c>, the General
/// MIDI number, or the kind of drum that name means) plays that one. A voice that no key names gets the first silent key from <see cref="FirstPad"/> up, then below it. The keys
/// that are silent then play the voices again and again, from <see cref="MiddleC"/> on, so every key is heard. Of two voices of one kind the one the pattern names first has the key.
/// The build knows only the <c>map</c> and the General MIDI number:
/// a take writes the keys it used into the <c>map</c>.
/// </summary>
public sealed class DrumKeys
{
    /// <summary>The first pad of a controller.</summary>
    public const int FirstPad = 36;

    /// <summary>The key the voices begin at when they fill the silent keys.</summary>
    public const int MiddleC = 60;

    private const int Keys = 128;

    private DrumKeys(IReadOnlyList<string> voices, string?[] names, IReadOnlyList<string> unreached)
    {
        Voices = voices;
        Names = names;
        Unreached = unreached;
    }

    /// <summary>Gets the voices, in the order they are written.</summary>
    public IReadOnlyList<string> Voices { get; }

    /// <summary>Gets the voice of each of the 128 keys; null for a silent one (a <c>map</c> entry that names a voice the block does not have).</summary>
    public IReadOnlyList<string?> Names { get; }

    /// <summary>Gets the voices that no key plays, in the order they are written: the voices of the block that have a key left no silent one.</summary>
    public IReadOnlyList<string> Unreached { get; }

    /// <summary>The keys of a list of voices.</summary>
    /// <param name="voices">The voices, in the order they are written.</param>
    /// <param name="map">The entries of the <c>map</c> of the block.</param>
    /// <param name="lanes">The lanes of the pattern of the block, in its order; none when it is left out.</param>
    /// <returns>The keys.</returns>
    public static DrumKeys Of(IReadOnlyList<string> voices, IReadOnlyDictionary<int, string> map, IEnumerable<string>? lanes = null)
    {
        ArgumentNullException.ThrowIfNull(voices);
        ArgumentNullException.ThrowIfNull(map);
        // A key that asks for a kind of drum takes the first voice of that kind: a lane of the pattern, then a name of General MIDI, then what is written.
        // The voices without a key get theirs in the order they are written, whatever the order of the pattern is.
        IEnumerable<string> first = (lanes ?? []).Concat(Enumerable.Range(0, Keys).Select(DrumNoteMap.Gm)).Where(n => voices.Contains(n, StringComparer.Ordinal));
        List<string> asked = [.. first.Concat(voices).Distinct(StringComparer.Ordinal)];
        string?[] names = new string?[Keys];
        for (int pitch = 0; pitch < Keys; pitch++) names[pitch] = Named(DrumNoteMap.VoiceOf(pitch, map), asked);
        // a key the map names is what the person wrote, also when the block has no such voice
        Queue<int> silent = new(Enumerable.Range(FirstPad, Keys - FirstPad).Concat(Enumerable.Range(0, FirstPad).Reverse()).Where(p => names[p] is null && !map.ContainsKey(p)));
        HashSet<string> reached = [.. names.OfType<string>()];
        List<string> unreached = [];
        foreach (string voice in voices.Where(v => !reached.Contains(v)))
        {
            if (silent.TryDequeue(out int pitch)) names[pitch] = voice;
            else unreached.Add(voice);
        }

        if (voices.Count > 0) foreach (int pitch in silent) names[pitch] = voices[(((pitch - MiddleC) % voices.Count) + voices.Count) % voices.Count];
        return new DrumKeys(voices, names, unreached);
    }

    /// <summary>The keys of a drum-voice block, with the voices of its kit and its file.</summary>
    /// <param name="block">The block.</param>
    /// <param name="projectRoot">The project folder, or null.</param>
    /// <param name="blocks">The drum-voice blocks of the song (<see cref="DrumKitSources.VoiceBlocks"/>), or null.</param>
    /// <returns>The keys, or null for another block and for one whose voices or map cannot be read.</returns>
    public static DrumKeys? OfBlock(BlockNode block, string? projectRoot, IReadOnlyDictionary<string, BlockNode>? blocks)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "drum-voice" || !DrumNoteMap.TryParse(MapText(block), out IReadOnlyDictionary<int, string> map, out _)) return null;
        IReadOnlyList<string> voices = VoicesOf(block, projectRoot, blocks);
        return voices.Count > 0 ? Of(voices, map, LanesOf(block)) : null;
    }

    private static readonly string[] PatternLines = ["pattern", "patterns"];

    /// <summary>The lanes of the pattern of a block, in its order.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The names.</returns>
    internal static IEnumerable<string> LanesOf(BlockNode block) =>
        LiveKitMaker.LanesOf(string.Join(' ', PatternLines.Select(name => block.Parameters.LastOrDefault(p => p.Name == name)?.Value)));

    /// <summary>The voices of a drum-voice block in the order they are written: those of its kit, of its file, and its own.</summary>
    /// <param name="block">The block.</param>
    /// <param name="projectRoot">The project folder, or null.</param>
    /// <param name="blocks">The drum-voice blocks of the song, or null.</param>
    /// <returns>The names; none when they cannot be read (the build says why).</returns>
    internal static IReadOnlyList<string> VoicesOf(BlockNode block, string? projectRoot, IReadOnlyDictionary<string, BlockNode>? blocks)
    {
        try
        {
            return [.. DrumKitSources.VoicesOfBlock(block, projectRoot, blocks).Voices.Keys];
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>The voice of a kit that a name stands for: the voice itself, the one of its kind, or one that is of that kind (<c>hat-open</c> is the open hat).</summary>
    /// <param name="name">The name.</param>
    /// <param name="voices">The voices of the kit.</param>
    /// <returns>The voice, or null when the kit has none.</returns>
    internal static string? Named(string name, IReadOnlyList<string> voices)
    {
        string kind = DrumKits.Classify(name);
        return voices.Contains(name, StringComparer.Ordinal) ? name
            : voices.Contains(kind, StringComparer.Ordinal) ? kind
            : voices.FirstOrDefault(v => DrumKits.Classify(v) == kind && Known(v));
    }

    /// <summary>The kind of drum a name means (<see cref="DrumKits.Classify"/>), or null for a name that means none: that one counts as a hat in a kit, and is no hat.</summary>
    /// <param name="name">The name of a voice.</param>
    /// <returns>The kind, or null.</returns>
    public static string? KindOf(string name) => Known(name) ? DrumKits.Classify(name) : null;

    /// <summary>The text of the <c>map</c> of a block, or null.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The text.</returns>
    internal static string? MapText(BlockNode block) => block.Parameters.LastOrDefault(p => p.Name == "map")?.Value;

    // Classify calls every name it does not know a hat: a cowbell must not answer for one
    private static bool Known(string name) => DrumKits.Classify(name) != "hat" || name.Contains("hat", StringComparison.Ordinal) || name.StartsWith("hh", StringComparison.Ordinal);
}
