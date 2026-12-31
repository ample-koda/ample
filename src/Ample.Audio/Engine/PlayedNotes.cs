using System.Buffers;
using System.Text;
using System.Text.Json;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The notes an instrument gets, without those of the bars in which it has no clip (<see cref="GapNotes"/>). The one place for every instrument, in a build, in live play and in a segment: a
/// renderer needs no check of its own. The notes stand in pieces of a bar, so a note held into a gap ends at the bar line and rings out with its release, and the piece after the gap,
/// with nothing before it to go on with, begins the note again. A song with later tempos or meters leaves these notes out already (<see cref="ClockNotes"/>).
/// </summary>
public static class PlayedNotes
{
    private const string Stops = "strumStops";

    /// <summary>The notes a block plays, of a take that starts at its first clip.</summary>
    /// <param name="block">The block, as the build reads it (through the steps).</param>
    /// <param name="notes">The notes it gets, or null.</param>
    /// <param name="first">The bar its take starts at.</param>
    /// <returns>The same bytes when nothing falls away.</returns>
    public static byte[]? Of(BlockNode block, byte[]? notes, int first = 1)
    {
        ArgumentNullException.ThrowIfNull(block);
        return notes is null || !LeavesOut(block) ? notes : Of(block, notes, RenderClock.PlayedBars(block, first, 1));
    }

    /// <summary>The notes a block plays in the bars it sounds in.</summary>
    /// <param name="block">The block, as the build reads it (through the steps).</param>
    /// <param name="notes">The notes it gets.</param>
    /// <param name="active">The bars in which it sounds, counted as the notes count them.</param>
    /// <returns>The same bytes when nothing falls away.</returns>
    public static byte[] Of(BlockNode block, byte[] notes, IReadOnlySet<int> active)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(active);
        if (!LeavesOut(block) || active.Count == 0 || notes.Length == 0 || notes[0] != (byte)'{') return notes;
        int last = active.Max(), from = active.Min();
        return Without(notes, [.. Enumerable.Range(from, last - from).Where(bar => !active.Contains(bar))], GapNotes.OnlyGlides(block));
    }

    /// <summary>The notes a clip or another note block gives, without those of its own gaps: what reads them, through whatever blocks, gets none there.</summary>
    /// <param name="block">The block, as the build reads it (through the steps).</param>
    /// <param name="outputs">What it made.</param>
    /// <param name="active">The bars in which it has a clip, counted as its notes count them.</param>
    /// <returns>The same outputs when nothing falls away.</returns>
    public static IReadOnlyList<RenderOutput> Given(BlockNode block, IReadOnlyList<RenderOutput> outputs, IReadOnlySet<int> active)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(outputs);
        return GapNotes.Gives(block) && GapNotes.Silences(block) ? [.. outputs.Select(o => o.Role == "notes" ? o with { Data = Of(block, o.Data, active) } : o)] : outputs;
    }

    /// <summary>
    /// The bars in which the last strum of a guitar stops because a clip that gives its chords has a gap there (<see cref="NoteGaps"/>, the rule the Playlist draws). The notes do not say it:
    /// a bar of a placed clip without a chord looks the same, and there the strum rings on.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="doc">Its song.</param>
    /// <returns>The bars, counted as the notes count them; none for another block and for one with the older reading.</returns>
    public static IReadOnlyList<int> StrumStops(BlockNode block, AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(doc);
        int version = AmpleVersions.Of(doc);
        return block.Type == "guitar" && GapNotes.Word.IsNew(block, version) ? NoteGaps.SilentBars(doc.Blocks, version, block) : [];
    }

    /// <summary>The notes of a block with the bars of <see cref="StrumStops(BlockNode, AmpleDocument)"/> beside them, so that everything that makes its sound or names it has them.</summary>
    /// <param name="block">The block.</param>
    /// <param name="notes">The notes it gets, or null.</param>
    /// <param name="doc">Its song.</param>
    /// <returns>The same bytes when there are no such bars.</returns>
    public static byte[]? WithStops(BlockNode block, byte[]? notes, AmpleDocument doc) =>
        notes is [(byte)'{', .. byte[] rest] && StrumStops(block, doc) is { Count: > 0 } bars
            ? [.. Encoding.UTF8.GetBytes("{\"" + Stops + "\":[" + string.Join(',', bars) + "],"), .. rest] : notes;

    /// <summary>The bars that <see cref="WithStops"/> put beside the notes.</summary>
    /// <param name="notes">The notes, or null.</param>
    /// <returns>The bars; none when the notes say none.</returns>
    internal static IReadOnlySet<int> StopsOf(byte[]? notes)
    {
        if (notes is null || notes.Length == 0 || notes[0] != (byte)'{') return new HashSet<int>();
        using JsonDocument read = JsonDocument.Parse(notes);
        return read.RootElement.TryGetProperty(Stops, out JsonElement bars) ? bars.EnumerateArray().Select(b => b.GetInt32()).ToHashSet() : [];
    }

    /// <summary>
    /// What cuts a block through its choke group: the notes of another sampler, without those in a gap of that sampler. A note that is not heard cuts nothing. The hits of a drum block
    /// come from its take and lie in no gap.
    /// </summary>
    /// <param name="input">The name of the input (<c>choke~group~block</c>).</param>
    /// <param name="notes">The notes that come in.</param>
    /// <param name="blocks">The blocks of the song, as the build reads them.</param>
    /// <returns>The same bytes when nothing falls away.</returns>
    public static byte[] Cutting(string input, byte[] notes, IReadOnlyList<BlockNode> blocks) => CutterWithGap(input, blocks) is { } other ? Of(other, notes)! : notes;

    /// <summary>The sampler that cuts through an input and leaves out the notes of a gap of its own, or null: a cut take is named after those bars.</summary>
    /// <param name="input">The name of the input.</param>
    /// <param name="blocks">The blocks of the song, as the build reads them.</param>
    /// <returns>The sampler, or null.</returns>
    public static BlockNode? CutterWithGap(string input, IReadOnlyList<BlockNode> blocks) =>
        ChokeGroup.PeerOf(input, blocks) is { Type: "sampler" } other && GapNotes.Silences(other) ? other : null;

    // the notes without those of the silent bars. A glide goes on from the voice before it and holds that voice until it is done, so over a gap it would sound through the silence: the
    // first note of a channel behind a gap is struck, as the engine does with a glide that has no voice before it. A note that is held over the gap begins there: it is no tied piece.
    // onlyGlides: an instrument that asks its bars itself keeps all its notes but for the glide, so a song in which nothing glides gives it the bytes it had.
    private static byte[] Without(byte[] notes, SortedSet<int> silent, bool onlyGlides)
    {
        static int? Bar(JsonElement note) =>
            note.ValueKind == JsonValueKind.Object && note.TryGetProperty("bar", out JsonElement b) && b.TryGetInt32(out int bar) ? bar : null;
        static double Number(JsonElement note, string name) =>
            note.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double number) ? number : 0;
        static bool Slides(JsonElement note) => note.TryGetProperty("slide", out JsonElement slide) && slide.ValueKind == JsonValueKind.True;
        bool Plays(JsonElement note) => Bar(note) is not { } bar || !silent.Contains(bar);
        using JsonDocument read = JsonDocument.Parse(notes);
        if (!read.RootElement.TryGetProperty("notes", out JsonElement all) || all.ValueKind != JsonValueKind.Array) return notes;
        // the first struck note of every channel behind every gap
        Dictionary<(int Gap, double Channel), (int Bar, double Beat)> first = [];
        (int Gap, double Channel)? Behind(JsonElement note) =>
            Bar(note) is { } bar && !Slides(note) && silent.GetViewBetween(int.MinValue, bar) is { Count: > 0 } before ? (before.Max, Number(note, "channel")) : null;
        foreach (JsonElement note in all.EnumerateArray().Where(Plays))
        {
            if (Behind(note) is not { } place) continue;
            (int Bar, double Beat) at = (Bar(note)!.Value, Number(note, "beat"));
            if (!first.TryGetValue(place, out (int, double) known) || at.CompareTo(known) < 0) first[place] = at;
        }

        bool Struck(JsonElement note) => Bar(note) is not null && Plays(note) && Number(note, "port") > 0 && Behind(note) is { } place && first[place] == (Bar(note)!.Value, Number(note, "beat"));
        bool Begins(JsonElement note) =>
            !onlyGlides && Bar(note) is { } bar && silent.Contains(bar - 1) && Number(note, "beat") == 0 && note.TryGetProperty("tie", out JsonElement tie) && tie.ValueKind == JsonValueKind.True;
        bool Stays(JsonElement note) => onlyGlides || Plays(note);
        if (all.EnumerateArray().All(n => Stays(n) && !Struck(n) && !Begins(n))) return notes;
        ArrayBufferWriter<byte> made = new(notes.Length);
        using (Utf8JsonWriter writer = new(made))
        {
            writer.WriteStartObject();
            foreach (JsonProperty property in read.RootElement.EnumerateObject())
            {
                if (property.Name != "notes")
                {
                    property.WriteTo(writer);
                    continue;
                }

                writer.WriteStartArray("notes");
                foreach (JsonElement note in all.EnumerateArray().Where(Stays))
                {
                    bool struck = Struck(note), begins = Begins(note);
                    if (!struck && !begins)
                    {
                        note.WriteTo(writer);
                        continue;
                    }

                    writer.WriteStartObject();
                    foreach (JsonProperty part in note.EnumerateObject().Where(x => !(struck && x.Name == "port") && !(begins && x.Name == "tie"))) part.WriteTo(writer);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
        }

        return made.WrittenSpan.ToArray();
    }

    // a guitar, a miauw, a speech and a tracker ask their bars themselves and hold nothing over a gap for a glide: they hear no difference and keep the bytes they had
    // (what a guitar does with the word, the end of its last strum, is in its renderer)
    private static bool LeavesOut(BlockNode block) =>
        block.Type == "opl" ? GapNotes.HasGap(block) : block.Type != "guitar" && GapNotes.Word.Types.Contains(block.Type) && GapNotes.Silences(block);
}
