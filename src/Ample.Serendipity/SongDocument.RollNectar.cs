using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// What stands around the piano rolls of a song: the snap button, the menu of the layers (notes of other clips, the scale), the frame that offers to turn chords or a
/// formula into notes, and the one that makes a clip longer. The tab and the roll window share it.
/// </summary>
public sealed partial class SongDocument
{
    private readonly HashSet<string> notAskedAgain = new(StringComparer.Ordinal);   // the clips somebody said "Not now" for, in this session
    private readonly List<(PianoRollView View, RollPrompt Prompt)> dressed = [];
    private ClipNotesSource rollSource;
    private string? rollShown;   // the block the rolls show, whatever its notes are made by
    private long ghostTicket;
    private string ghostKey = string.Empty;

    // a roll with its frame over it
    private Grid DressRoll(PianoRollView view)
    {
        RollPrompt prompt = new();
        view.UseSnap(PianoRollView.SnapDefault);
        view.FullGestures = StudioBehaviour.Of("roll.gestures") == "full";
        view.EditWanted += () => OfferNotes(prompt);
        view.ClipEndReached += () => OfferLonger(prompt);
        view.GhostsToggled += () => ToggleBehaviour("roll.ghosts");
        view.GhostOpened += OpenGhostClip;
        dressed.Add((view, prompt));
        ghostKey = string.Empty;   // the new roll gets the grey notes too
        return new Grid { Children = { view, prompt } };
    }

    // the roll window closed
    private void UndressRoll(PianoRollView view) => dressed.RemoveAll(d => ReferenceEquals(d.View, view));

    /// <summary>Shows the rolls again after a choice of the person changed (the names of the notes, the layers).</summary>
    internal void RollChoicesChanged()
    {
        ShowLayers();
        foreach ((PianoRollView view, _) in dressed)
        {
            view.FullGestures = StudioBehaviour.Of("roll.gestures") == "full";
            view.InvalidateVisual();
        }
    }

    // ShowRoll calls this: another clip takes the frame away, and the layers follow
    private void DressRolls(string? block, ClipNotesSource source)
    {
        if (rollShown != block)
        {
            foreach ((_, RollPrompt prompt) in dressed) prompt.Hide();
        }

        rollShown = block;
        rollSource = source;
        foreach ((PianoRollView view, _) in dressed) view.UseSnap(PianoRollView.SnapDefault);
        ShowLayers();
    }

    // ---------- the snap ----------

    private Button SnapButton() => RollSnapButton.Make(ChooseSnap);

    // the choice of the person, for every roll; the song does not change
    private void ChooseSnap(string id)
    {
        PianoRollView.ChooseSnap(id);
        foreach ((PianoRollView view, _) in dressed) view.UseSnap(id);
        StatusChanged?.Invoke("Snap of the piano roll: " + RollSnap.Of(id).Value + ".");
    }

    // ---------- notes that are made by something else ----------

    // somebody clicked in a roll that only shows its notes
    private void OfferNotes(RollPrompt prompt)
    {
        if (rollFile is { } file)
        {
            Ask(file.Block, "These notes are of a MIDI file.", [new PromptChoice("Make an editable copy", CopyMidiFileToClip)]);
            return;
        }

        if (rollShown is not { } block || rollSource == ClipNotesSource.None || Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return;
        PromptChoice notes = new("Turn into notes and edit", () => TurnIntoNotes(block));
        if (rollSource == ClipNotesSource.Pipeline)
        {
            Ask(block, "These notes are made by a formula.", [notes, new PromptChoice("Show the formula", () => GoToLine(node.Line + 1, 1))]);
            return;
        }

        string line = RollBake.WrittenLine(node) ?? "melody";
        string value = Comments.WithoutTrailing(node.Parameters.LastOrDefault(p => p.Name == line)?.Value ?? string.Empty).Trim().Trim('"');
        if (value.Length > 40) value = value[..39] + "…";
        Ask(
            block,
            line == "chords" ? $"These notes are written as chords ({value})." : $"These notes are written as a melody ({value}).",
            [notes, new PromptChoice(line == "chords" ? "Edit the chords" : "Edit the melody", () => OpenMelodyOf(block))]);

        void Ask(string clip, string text, PromptChoice[] choices)
        {
            if (prompt.IsOpen) return;
            if (notAskedAgain.Contains(clip))
            {
                StatusChanged?.Invoke(text + " The roll only shows them; the buttons above it change that.");
                return;
            }

            // a song that can only be looked at: the frame says what the notes are, without a way to change them
            prompt.Show(text, editor.IsReadOnly ? [] : choices, () => notAskedAgain.Add(clip));
        }
    }

    // the same road as "Write as notes" and "Make editable", without the second question: the frame asked already
    private void TurnIntoNotes(string block)
    {
        string? line = Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is { } node ? RollBake.WrittenLine(node) : null;
        MakeNotesEditable(block, rollSource, ask: false);
        if (line is not null) StatusChanged?.Invoke($"{block} is written as notes now and no longer follows its {line} line; Undo brings the line back.");
    }

    // ---------- the end of the clip ----------

    private void OfferLonger(RollPrompt prompt)
    {
        if (rollBlock is not { } block || prompt.IsOpen) return;
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { Type: "midi-clip" })
        {
            StatusChanged?.Invoke("The clip ends here.");
            return;
        }

        prompt.Show("The clip ends here.", editor.IsReadOnly ? [] : [new PromptChoice("Make it longer", () => MakeLonger(block))]);
    }

    // one bar more: the number of bars of the clip, and the longest place where it plays
    private void MakeLonger(string block)
    {
        int bars = ClipBarsShown(Parsed?.Blocks.FirstOrDefault(b => b.Name == block)) + 1;
        ApplyEdit(
            (doc, text) =>
            {
                if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return (null, $"The clip {block} is not in the song any more.");
                EditResult set = Edits.SetParameter(doc, block, "bars", bars.ToString(CultureInfo.InvariantCulture));
                if (!set.Ok) return (null, set.Error);
                string next = Edits.Apply(text, set.Edits);
                if (node.Parts.Count == 0) return (next, null);
                int longest = Enumerable.Range(0, node.Parts.Count).MaxBy(i => node.Parts[i].Length);
                return TimelineEdits.WithPart(session.Parse(next), next, block, longest, node.Parts[longest].At, bars);
            },
            $"{block} is {bars} bars long now.");
    }

    /// <summary>The bars a roll shows of a clip: at least four, its longest place in the song, and the number of bars it is written with.</summary>
    /// <param name="node">The clip, or null.</param>
    /// <returns>The bars.</returns>
    internal static int ClipBarsShown(BlockNode? node)
    {
        int placed = node?.Parts.Select(p => p.Length).DefaultIfEmpty(4).Max() ?? 4;
        string? text = node?.Parameters.LastOrDefault(p => p.Name == "bars")?.Value.Trim();
        bool read = int.TryParse(UnitValues.Bare(Comments.WithoutTrailing(text ?? string.Empty), "bars"), NumberStyles.None, CultureInfo.InvariantCulture, out int written);
        return Math.Max(4, Math.Max(placed, read ? Math.Min(written, 512) : 0));
    }

    // ---------- the layers: notes of other clips and the scale ----------

    private void ToggleBehaviour(string key)
    {
        StudioBehaviour.Set(key, StudioBehaviour.Of(key) == "on" ? "off" : "on");
        ShowLayers();
    }

    private RollScale? RollScaleNow() => RollScale.Parse(Parsed?.Blocks.FirstOrDefault(b => b.Name == rollShown)?.Parameters.LastOrDefault(p => p.Name == "scale")?.Value);

    private void ShowLayers()
    {
        RollScale? scale = StudioBehaviour.Of("roll.scale") == "on" ? RollScaleNow() : null;
        foreach ((PianoRollView view, _) in dressed) view.Scale = scale;
        ShowGhosts();
    }

    // the notes of the other clips, worked out off the window's thread from the song of the last check; a newer song or clip wins
    private async void ShowGhosts()
    {
        long mine = ++ghostTicket;
        if (StudioBehaviour.Of("roll.ghosts") != "on" || Parsed is not { } doc || rollShown is not { } clip || rollFile is not null)
        {
            GiveGhosts([]);
            ghostKey = string.Empty;
            return;
        }

        string text = checkedText ?? editor.Text, key = clip + "\n" + text;
        if (key == ghostKey) return;
        SpecData spec = Spec;
        ParseOptions options = session.NoteOptions();
        IReadOnlyList<GhostNote> found;
        try
        {
            found = await Task.Run(() => RollGhosts.Of(doc, clip, node => NotesOf(doc, node, text, spec, options)));
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or ArgumentException or InvalidOperationException)
        {
            found = [];   // a clip that cannot be read has no grey notes; the song itself says what is wrong
        }

        if (mine != ghostTicket || closed) return;
        ghostKey = key;
        GiveGhosts(found);
    }

    private void GiveGhosts(IReadOnlyList<GhostNote> found)
    {
        foreach ((PianoRollView view, _) in dressed) view.Ghosts = found;
    }

    // what a clip plays: its notes, what its pipeline makes, or what its melody or chords give
    private static string? NotesOf(AmpleDocument doc, BlockNode node, string text, SpecData spec, ParseOptions options) => RollBake.SourceOf(node) switch
    {
        ClipNotesSource.Pipeline => NoteBake.Made(text, spec, node.Name, options)?.Text,
        ClipNotesSource.Written => RollBake.WrittenNotes(doc, node.Name)?.Text,
        // notes in ticks (ppq) are not drawn: the roll reads beats
        _ => node.Parameters.Any(p => p.Name == "ppq" && Comments.WithoutTrailing(p.Value).Trim() != "1000000") ? null
            : node.Parameters.LastOrDefault(p => p.Name == "notes")?.Value,
    };

    private void OpenGhostClip(string clip, bool takeBack)
    {
        if (takeBack) Undo();   // the first click of the two drew a note over the grey one
        if (pinnedRoll is not null) pinnedRoll = clip;
        board.SelectBlock(clip);
        ShowRoll();
        StatusChanged?.Invoke($"The piano roll shows {clip}.");
    }

    // the part of the menu Tools for what the roll shows; it works for every clip, also one that cannot be edited here
    private void AddLayerItems(ItemsControl menu)
    {
        MenuItem Check(string header, string key, string gesture)
        {
            MenuItem item = new() { Header = header, InputGestureText = gesture, IsCheckable = true, IsChecked = StudioBehaviour.Of(key) == "on" };
            item.Click += (_, _) => ToggleBehaviour(key);
            menu.Items.Add(item);
            return item;
        }

        menu.Items.Add(new Separator());
        Check("Ghost notes of other clips", "roll.ghosts", KeyMap.ActiveProfile == KeyMap.ProfileFlStudio ? "Alt+V" : string.Empty);
        Check("Lighter rows for the scale", "roll.scale", string.Empty);
        RollScale? now = RollScaleNow();
        MenuItem scales = new() { Header = "Scale: " + (now?.Name ?? "none"), IsEnabled = rollShown is not null && rollFile is null && !editor.IsReadOnly };
        MenuItem none = new() { Header = "None", IsCheckable = true, IsChecked = now is null };
        none.Click += (_, _) => WriteScale(null);
        scales.Items.Add(none);
        scales.Items.Add(new Separator());
        for (int root = 0; root < RollScale.Roots.Count; root++)
        {
            MenuItem of = new() { Header = RollScale.Roots[root].ToUpperInvariant(), FontWeight = now?.Root == root ? FontWeights.SemiBold : FontWeights.Normal };
            foreach (string id in RollScale.Ids)
            {
                RollScale choice = new(root, id);
                MenuItem item = new() { Header = id.Replace('-', ' '), IsCheckable = true, IsChecked = choice == now };
                item.Click += (_, _) => WriteScale(choice);
                of.Items.Add(item);
            }

            scales.Items.Add(of);
        }

        menu.Items.Add(scales);
        MenuItem snap = new() { Header = "Snap" };
        RollSnapButton.AddItems(snap, ChooseSnap);
        menu.Items.Add(snap);
    }

    // the scale stands in the song (it does not change the sound); choosing one shows its rows
    private void WriteScale(RollScale? choice)
    {
        if (rollShown is not { } block) return;
        SetParameter(block, "scale", choice is null ? RollScale.None : "\"" + choice.Text + "\"");
        if (choice is not null && StudioBehaviour.Of("roll.scale") != "on") StudioBehaviour.Set("roll.scale", "on");
        ShowLayers();
    }
}
