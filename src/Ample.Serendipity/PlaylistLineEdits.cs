using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The line and clip edits of the Playlist (plan/playlist-view PV10, plan/native-studio-gaps.md L1): a new line (a source, its notes, and a link into a free input of the
/// bus), a line removed with its own blocks, the order of the lines (<c>order</c> in the view block), a clip moved to another line, and a clip made or pasted. Each is one
/// change of the text made of the language's own edits, so Undo and Redux take it as one step; the order changes no sound.
/// </summary>
public static class PlaylistLineEdits
{
    /// <summary>Gives the source types a new line can start with: templates that make sound from nothing audio (instruments, samplers, generators).</summary>
    /// <param name="spec">The templates.</param>
    /// <returns>The types, sorted.</returns>
    public static IReadOnlyList<string> SourceTypes(SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return [.. spec.Templates.Values.Where(t => !t.Component && PlaylistModel.KindOf(t.Id, t) == PlaylistKind.Source).Select(t => t.Id).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// Makes a new line: a block of the source type, a midi-clip with its notes when the source plays notes, and a link from the source into the first free input of the
    /// bus (none when the song has no bus).
    /// </summary>
    /// <param name="text">The song text.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="parse">How the text is read.</param>
    /// <param name="type">The source type.</param>
    /// <param name="bus">The bus the line plays into, or null.</param>
    /// <returns>The new text and the name of the source, or why not.</returns>
    public static (string? Text, string? Source, string? Error) AddLine(string text, SpecData spec, Func<string, AmpleDocument> parse, string type, string? bus)
    {
        ArgumentNullException.ThrowIfNull(parse);
        AmpleDocument doc = parse(text);
        SpecData s = doc.Spec ?? spec;
        if (!s.Templates.TryGetValue(type, out TemplateSpec? template)) return (null, null, $"There is no block type \"{type}\".");
        string name = Fresh(doc, type);
        Steps steps = new(text, parse);
        steps.Do(d => Edits.AddBlock(d, s, type, name));
        PortSpec? notesIn = template.Inputs.FirstOrDefault(p => p.Type is "midi" or "midi-sequence");
        if (notesIn is not null && s.Templates.ContainsKey("midi-clip"))
        {
            string notes = Fresh(parse(steps.Text), name + "-notes");
            steps.Do(d => Edits.AddBlock(d, s, "midi-clip", notes));
            steps.Do(d => Edits.SetParts(d, notes, [new Part(1, 4, string.Empty)]));
            steps.Do(d => Edits.Connect(d, s, notes, "notes", name, notesIn.Name));
        }

        if (bus is not null)
        {
            AmpleDocument now = parse(steps.Text);
            if (now.Blocks.FirstOrDefault(b => b.Name == bus) is not { } target || !s.Templates.TryGetValue(target.Type, out TemplateSpec? busTemplate))
            {
                return (null, null, $"There is no bus \"{bus}\".");
            }

            PortSpec? free = busTemplate.Inputs.FirstOrDefault(p => p.Type == "audio" && target.Froms.All(f => f.Input != p.Name && f.Input != PortNames.Public(p, busTemplate.Inputs, false)));
            if (free is null) return (null, null, $"Every input of {bus} is taken.");
            PortSpec? audioOut = template.Outputs.FirstOrDefault(p => p.Type == "audio");
            if (audioOut is null) return (null, null, $"A {type} has no audio output.");
            steps.Do(d => Edits.Connect(d, s, name, audioOut.Name, bus, free.Name));
        }

        return steps.Error is { } error ? (null, null, error) : (steps.Text, name, null);
    }

    /// <summary>
    /// Removes a line: its link into the bus, its chain, its sources and the note blocks only it uses. A block another line still reads (a sidechain key, a shared
    /// note source) refuses, with the reason.
    /// </summary>
    /// <param name="text">The song text.</param>
    /// <param name="parse">How the text is read.</param>
    /// <param name="line">The line.</param>
    /// <param name="sharedNotes">The note blocks that more than one line uses (they stay).</param>
    /// <returns>The new text, or why not.</returns>
    public static (string? Text, string? Error) RemoveLine(string text, Func<string, AmpleDocument> parse, PlaylistLine line, IReadOnlySet<string> sharedNotes)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(sharedNotes);
        Steps steps = new(text, parse);
        if (line.Terminal is { } bus && line.Input is { } input) steps.Do(d => Edits.Disconnect(d, bus, input));
        List<string> order = [.. Enumerable.Reverse(line.Chain), .. line.Sources.SelectMany(s => Enumerable.Reverse(s.Pre)), .. line.Sources.Select(s => s.Block).OfType<string>()];
        order.AddRange(line.NoteSides.SelectMany(n => Enumerable.Reverse(n.Steps)).Where(n => !sharedNotes.Contains(n)));
        foreach (string block in order.Distinct(StringComparer.Ordinal)) steps.Do(d => Edits.RemoveBlock(d, block));
        return steps.Error is { } error ? (null, error) : (steps.Text, null);
    }

    /// <summary>Moves a line one place up or down: writes the order of all lines (by the block each is named after) in the view block.</summary>
    /// <param name="text">The song text.</param>
    /// <param name="lines">The lines in the order they are shown.</param>
    /// <param name="lineId">The line.</param>
    /// <param name="up">True to move it up.</param>
    /// <returns>The new text, or why not.</returns>
    public static (string? Text, string? Error) MoveLine(string text, IReadOnlyList<PlaylistLine> lines, string lineId, bool up)
    {
        ArgumentNullException.ThrowIfNull(lines);
        List<PlaylistLine> list = [.. lines];
        int i = list.FindIndex(l => l.Id == lineId), j = up ? i - 1 : i + 1;
        if (i < 0) return (null, "The line was not found.");
        if (j < 0 || j >= list.Count) return (null, up ? "It is the first line." : "It is the last line.");
        (list[i], list[j]) = (list[j], list[i]);
        if (list.Any(l => l.NameBlock.Length == 0)) return (null, "A line without a block cannot keep a place.");
        return PlaylistViewLines.WithOrder(text, [.. list.Select(l => l.NameBlock)]);
    }

    /// <summary>
    /// Moves a clip to another line: the part leaves its block and joins the parts of the block that is placed on the other line. A block keeps at least one part
    /// (move the whole block on the board instead); the parts of a block do not overlap.
    /// </summary>
    /// <param name="doc">The song as parsed from <paramref name="text"/>.</param>
    /// <param name="text">The song text.</param>
    /// <param name="fromBlock">The block of the clip.</param>
    /// <param name="index">The index of its part.</param>
    /// <param name="toBlock">The block that is placed on the other line.</param>
    /// <returns>The new text, or why not.</returns>
    public static (string? Text, string? Error) MoveClip(AmpleDocument doc, string text, string fromBlock, int index, string toBlock)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (fromBlock == toBlock) return (null, "The clip is on that line already.");
        if (doc.Blocks.FirstOrDefault(b => b.Name == fromBlock) is not { } from || doc.Blocks.FirstOrDefault(b => b.Name == toBlock) is not { } to) return (null, "The blocks were not found.");
        if (index < 0 || index >= from.Parts.Count) return (null, $"{fromBlock} has no part {index + 1}.");
        if (from.Parts.Count == 1) return (null, $"{fromBlock} has only this part: it would play the whole song without it. Move the block instead.");
        Part part = from.Parts[index];
        if (Overlaps(to.Parts, part.At, part.Length)) return (null, $"The clip would overlap a clip of {toBlock}.");
        EditResult leave = Edits.SetParts(doc, fromBlock, [.. from.Parts.Where((_, k) => k != index)]);
        EditResult join = Edits.SetParts(doc, toBlock, Sorted([.. to.Parts, part]));
        if (!leave.Ok) return (null, leave.Error);
        if (!join.Ok) return (null, join.Error);
        return (Edits.Apply(text, [.. leave.Edits, .. join.Edits]), null);
    }

    /// <summary>Makes a clip on a line: a new part of the block that is placed there (a block without a placement gets its first one).</summary>
    /// <param name="doc">The song.</param>
    /// <param name="text">The song text.</param>
    /// <param name="block">The block.</param>
    /// <param name="at">The first bar.</param>
    /// <param name="length">The bars.</param>
    /// <returns>The new text, or why not.</returns>
    public static (string? Text, string? Error) AddClip(AmpleDocument doc, string text, string block, int at, int length)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return (null, $"There is no block named \"{block}\".");
        if (at < 1 || length < 1 || (long)at + length - 1 > TimelineEdits.MaxBar) return (null, $"A clip starts at bar 1 or later and ends by bar {TimelineEdits.MaxBar}.");
        if (Overlaps(node.Parts, at, length)) return (null, string.Create(CultureInfo.InvariantCulture, $"Bars {at} to {at + length - 1} overlap a clip of {block}."));
        EditResult r = Edits.SetParts(doc, block, Sorted([.. node.Parts, new Part(at, length, string.Empty)]));
        return r.Ok ? (Edits.Apply(text, r.Edits), null) : (null, r.Error);
    }

    /// <summary>
    /// Puts the blocks of a line into a group of the board (an existing one by its id, or a new one with a title), or out of every group (both null). The groups are view
    /// data of the Studio, never part of the song; a group that keeps fewer than two blocks goes.
    /// </summary>
    /// <param name="groups">The groups now.</param>
    /// <param name="lineBlocks">The blocks of the line.</param>
    /// <param name="groupId">The group to join, or null.</param>
    /// <param name="newTitle">The title of a new group, or null.</param>
    /// <returns>The groups afterwards.</returns>
    public static IReadOnlyList<BoardGroup> Regroup(IReadOnlyList<BoardGroup> groups, IEnumerable<string> lineBlocks, string? groupId, string? newTitle)
    {
        ArgumentNullException.ThrowIfNull(groups);
        HashSet<string> moved = new(lineBlocks ?? [], StringComparer.Ordinal);
        List<BoardGroup> next = [.. groups.Select(g => g with { Members = [.. g.Members.Where(m => !moved.Contains(m))] })];
        if (groupId is not null && next.FindIndex(g => g.Id == groupId) is var i and >= 0) next[i] = next[i] with { Members = [.. next[i].Members, .. moved] };
        else if (newTitle is { Length: > 0 })
        {
            int n = 1;
            while (next.Any(g => g.Id == $"group-{n}")) n++;
            next.Add(new BoardGroup($"group-{n}", newTitle, [.. moved]));
        }

        return [.. next.Where(g => g.Members.Count >= 2)];
    }

    private static bool Overlaps(IEnumerable<Part> parts, int at, int length) => parts.Any(p => at <= p.At + p.Length - 1 && p.At <= at + length - 1);

    private static List<Part> Sorted(List<Part> parts) => [.. parts.OrderBy(p => p.At)];

    // a block name no block has: the type, then type-2, type-3 ...
    private static string Fresh(AmpleDocument doc, string stem)
    {
        HashSet<string> taken = [.. doc.Blocks.Select(b => b.Name), .. doc.Uses.Select(u => u.Instance)];
        string name = stem;
        for (int n = 2; taken.Contains(name); n++) name = stem + "-" + n.ToString(CultureInfo.InvariantCulture);
        return name;
    }

    // edits made one after another on the text as it is after the one before; the first refusal stops the rest
    private sealed class Steps(string text, Func<string, AmpleDocument> parse)
    {
        public string Text { get; private set; } = text;

        public string? Error { get; private set; }

        public void Do(Func<AmpleDocument, EditResult> make)
        {
            if (Error is not null) return;
            EditResult r = make(parse(Text));
            if (!r.Ok) Error = r.Error;
            else Text = Edits.Apply(Text, r.Edits);
        }
    }
}
