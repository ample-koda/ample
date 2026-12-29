using System.Windows;
using System.Windows.Controls;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What the lists and menus of the song do with the patterns of a drums block, and the notes of an instrument that has none yet. Every act is one step of Undo.</summary>
public sealed partial class SongDocument
{
    /// <summary>The bars of the notes that are made for an instrument.</summary>
    internal const int NewNoteBars = 4;

    /// <summary>Gives the pattern that is open in the rack, with the name the lists show.</summary>
    /// <returns>Its name and its block, or null when the song has none.</returns>
    internal (string Name, string Block)? PatternNow() =>
        PatternInRack() is not { } open ? null : (open.Pattern == DrumPatternSet.Main ? open.Block : open.Pattern, open.Block);

    // the patterns of the drums blocks and the sequencers, in the order of the list
    private IReadOnlyList<PatternItem> RackPatterns() =>
        [.. patternItems.Where(i => i.Kind is PatternKind.Drums or PatternKind.Sequence || Parsed?.Blocks.FirstOrDefault(b => b.Name == i.Block)?.Type == "drums")];

    /// <summary>The place of the pattern that a step leads to; it goes round at both ends.</summary>
    /// <param name="count">How many patterns there are.</param>
    /// <param name="now">The place of the one that is shown, or -1.</param>
    /// <param name="by">1 for the next one, -1 for the one before.</param>
    /// <returns>The place, or -1 without patterns.</returns>
    internal static int Stepped(int count, int now, int by) => count == 0 ? -1 : now < 0 ? 0 : (((now + by) % count) + count) % count;

    /// <summary>Shows the next or the previous pattern in the rack.</summary>
    /// <param name="by">1 or -1.</param>
    internal void StepPattern(int by)
    {
        IReadOnlyList<PatternItem> all = RackPatterns();
        int next = Stepped(all.Count, IndexNow(all), by);
        if (next < 0) Say("No pattern in this song.");
        else ShowPatternOf(all[next]);
    }

    private int IndexNow(IReadOnlyList<PatternItem> all)
    {
        OpenPattern? now = PatternInRack();
        for (int i = 0; i < all.Count; i++) if (all[i].Block == now?.Block && (all[i].Pattern ?? DrumPatternSet.Main) == now.Pattern) return i;
        return -1;
    }

    private void ShowPatternOf(PatternItem item)
    {
        rackBlock = item.Block;
        board.SelectBlock(item.Block);
        ShowInRack(item);
        patternsPanel?.Choose(item.Source, item.Pattern);
        (RackHost.Content as SongRackPanel)?.Draw();
    }

    /// <summary>Opens the list of patterns under a button, with what can be done with the one that is shown.</summary>
    /// <param name="at">The button.</param>
    internal void OpenPatternList(UIElement at)
    {
        IReadOnlyList<PatternItem> all = RackPatterns();
        int now = IndexNow(all);
        ContextMenu menu = new() { PlacementTarget = at, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        bool many = all.Select(i => i.Block).Distinct().Skip(1).Any();
        string? block = null;
        foreach ((int index, PatternItem item) in all.Index())
        {
            if (many && item.Block != block) menu.Items.Add(new MenuItem { Header = item.Block, IsEnabled = false });
            block = item.Block;
            MenuItem one = new() { Header = item.Name, IsChecked = index == now };
            one.Click += (_, _) => ShowPatternOf(item);
            menu.Items.Add(one);
        }

        menu.Items.Add(new Separator());
        bool free = !session.ReadOnly;
        AddTo(menu, "New pattern" + KeyMap.Hint("new-pattern"), NewPatternNow, free);
        if (now >= 0 && all[now] is var own)
        {
            AddTo(menu, "Name...", () => StylePattern(own), free);
            AddTo(menu, "Duplicate", () => DuplicatePattern(own), free);
            AddTo(menu, "Delete", () => DeletePattern(own), free && own.Pattern is not null);
        }

        ThingMenu.Open(menu, "plain");
    }

    private void DuplicatePattern(PatternItem item)
    {
        string own = item.Pattern ?? DrumPatternSet.Main;
        if (item.Kind == PatternKind.Sequence) EditSequencerClips(item.Block, s => SequenceEdits.DuplicatePattern(s, item.Name), null, $"Copied the pattern {item.Name}.");
        else AddDrumPattern(item.Block, (own == DrumPatternSet.Main ? "main" : own) + "-copy", own);
    }

    /// <summary>Adds an empty pattern to the block of the pattern that is shown, without a question, and shows it.</summary>
    internal void NewPatternNow()
    {
        if (session.ReadOnly) return;
        if (PatternInRack()?.Block is not { } block || Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { } node)
        {
            Say("No drums block and no sequencer in this song.");
            return;
        }

        string name = DrumPatternSet.UniqueName("pattern", patternItems.Where(i => i.Block == block).Select(i => i.Name));
        if (node.Type == "drums")
        {
            AddDrumPattern(block, name, null);
        }
        else
        {
            int bars = PatternInRack()?.Bars ?? 1;
            EditSequencerClips(block, s => SequenceEdits.AddPattern(s, name, bars), null, $"Added the pattern {name} of {block}. It has no steps yet.");
            ShowRackPattern(block, name);
        }

        (RackHost.Content as SongRackPanel)?.Draw();
    }

    /// <summary>Adds a pattern to a drums block and shows it in the rack.</summary>
    /// <param name="block">The block.</param>
    /// <param name="name">Its name; a number is added when it is taken.</param>
    /// <param name="copyOf">The pattern it is a copy of, or null for one with the same voices and no steps.</param>
    /// <returns>Its name, or null when it was refused.</returns>
    internal string? AddDrumPattern(string block, string name, string? copyOf)
    {
        string made = name;
        SongEditResult? edit = EditSong((t, context) => WithDrumPattern(t, context, block, name, copyOf, copyOf ?? RackPattern(block), out made),
            copyOf is null ? $"Added a pattern of {block}. It has no steps yet." : $"Copied the pattern {Shown(copyOf, block)}.");
        if (edit is null) return null;
        ShowRackPattern(block, made);
        return made;
    }

    /// <summary>Writes one more pattern in a drums block.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block.</param>
    /// <param name="name">The name of the pattern.</param>
    /// <param name="copyOf">The pattern it is a copy of, or null.</param>
    /// <param name="like">The pattern whose voices it gets.</param>
    /// <param name="made">The name it got.</param>
    /// <returns>The result.</returns>
    internal static SongEditResult WithDrumPattern(string text, SongEditContext context, string block, string name, string? copyOf, string? like, out string made)
    {
        made = name;
        AmpleDocument doc = context.Parse(text);
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { Type: "drums" } node) return SongEditResult.Refuse($"{block} is not in the song any more.");
        (IReadOnlyList<NamedPattern> defined, IReadOnlyList<string> problems) = DrumPatternSet.ParsePatterns(PatternWord(node, "patterns"));
        if (problems.Count > 0) return SongEditResult.Refuse(problems[0]);
        string grid = ChannelRackSong.DrumPattern(node, like).Grid;
        if (copyOf is null)
        {
            int version = AmpleVersions.OfBlock(node, AmpleVersions.Of(doc.Project));
            int bar = StepPatterns.StepsOfBlock(PatternWord(node, "steps"), SongPlaces.BeatsOf(doc.Project, node));
            (IReadOnlyList<DrumVoice> voices, _, string? error) = StepPatterns.ParseDrums(grid, StepPatterns.GridWidth(grid, bar, version), version);
            string empty = new('.', bar);
            grid = StepPatterns.FormatDrums(
                error is null && voices.Count > 0
                    ? [.. voices.Select(v => v with { Steps = empty, Length = bar, Tokens = null, Rest = string.Empty, Mute = false })]
                    : [new DrumVoice("kick", empty, bar)],
                version);
        }

        (IReadOnlyList<NamedPattern> next, made) = DrumPatternSet.Add(defined, name, grid);
        return Set(doc, text, context, block, [("patterns", DrumPatternSet.FormatPatterns(next))]);
    }

    /// <summary>Takes a pattern out of a drums block. Its bars in the song become rest, so nothing after them moves.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block.</param>
    /// <param name="name">The pattern.</param>
    /// <returns>The result.</returns>
    internal static SongEditResult WithoutDrumPattern(string text, SongEditContext context, string block, string name)
    {
        AmpleDocument doc = context.Parse(text);
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { Type: "drums" } node) return SongEditResult.Refuse($"{block} is not in the song any more.");
        IReadOnlyList<NamedPattern> left = [.. DrumPatternSet.ParsePatterns(PatternWord(node, "patterns")).Patterns.Where(p => p.Name != name)];
        (IReadOnlyList<PatternSection> sections, IReadOnlyList<string> problems) = DrumPatternSet.ParseSong(PatternWord(node, "song"));
        if (problems.Count > 0) return SongEditResult.Refuse(problems[0]);
        List<(string, string)> values = [("patterns", DrumPatternSet.FormatPatterns(left))];
        if (sections.Any(s => s.Name == name))
        {
            if (left.Any(p => p.Name == DrumPatternSet.Rest)) return SongEditResult.Refuse($"{block} has a pattern called rest. Give that pattern another name first.");
            IReadOnlyList<PatternSection> now = sections;
            for (int i = sections.Count - 1; i >= 0; i--) if (sections[i].Name == name) now = DrumClips.Clear(now, i);
            values.Add(("song", DrumPatternSet.FormatSong(now)));
        }

        return Set(doc, text, context, block, values);
    }

    /// <summary>Makes a midi-clip without notes for an instrument, on its bars, and connects it.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The instrument.</param>
    /// <param name="made">The name of the midi-clip.</param>
    /// <returns>The result.</returns>
    internal static SongEditResult WithNotesFor(string text, SongEditContext context, string block, out string made)
    {
        made = string.Empty;
        AmpleDocument doc = context.Parse(text);
        SpecData spec = doc.Spec ?? context.Spec;
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return SongEditResult.Refuse($"{block} is not in the song any more.");
        if (NotesInput(spec, node.Type) is not { } input) return SongEditResult.Refuse($"{block} plays no notes.");
        string clip = made = BlockMentions.FreeName(block + "_n", new HashSet<string>(doc.Blocks.Select(b => b.Name), StringComparer.Ordinal));
        string place = string.Empty;
        int bars = NewNoteBars;
        if (node.Parts.Count > 0)
        {
            int from = node.Parts.Min(p => p.At), end = node.Parts.Max(p => p.At + p.Length);
            place = $" at {from} for {end - from}";
            bars = Math.Min(bars, end - from);
        }

        EditResult added = Edits.InsertBlocks(doc, $"midi-clip {clip}{place} {{\n  bars {bars}\n  loop on\n}}");
        if (!added.Ok) return SongEditResult.Refuse(added.Error ?? "The notes could not be added.");
        string next = Edits.Apply(text, added.Edits);
        EditResult wired = Edits.Connect(context.Parse(next), spec, clip, "notes", block, input);
        return wired.Ok ? SongEditResult.Of(Edits.Apply(next, wired.Edits)) : SongEditResult.Refuse(wired.Error ?? "The notes could not be connected.");
    }

    /// <summary>The input a block type reads its notes from.</summary>
    /// <param name="spec">The templates.</param>
    /// <param name="type">The type.</param>
    /// <returns>Its name, or null when the type plays no notes.</returns>
    internal static string? NotesInput(SpecData spec, string type) => spec.Templates.GetValueOrDefault(type)?.Inputs.FirstOrDefault(p => p.Type == "midi")?.Name;

    private static string Shown(string pattern, string block) => pattern == DrumPatternSet.Main ? block : pattern;

    private static string? PatternWord(BlockNode node, string name) =>
        node.Parameters.LastOrDefault(p => p.Name == name) is { } p ? Comments.WithoutTrailing(p.Value).Trim().Trim('"') : null;

    // a value that became empty is a line that goes
    private static SongEditResult Set(AmpleDocument doc, string text, SongEditContext context, string block, IReadOnlyList<(string Name, string Value)> values)
    {
        string now = text;
        AmpleDocument model = doc;
        foreach ((string name, string value) in values)
        {
            EditResult made = value.Length == 0 ? Edits.RemoveParameter(model, block, name) : Edits.SetParameter(model, block, name, value, context.Spec);
            if (!made.Ok) return SongEditResult.Refuse(made.Error ?? "The pattern could not be written.");
            now = Edits.Apply(now, made.Edits);
            model = context.Parse(now);
        }

        return SongEditResult.Of(now);
    }
}
