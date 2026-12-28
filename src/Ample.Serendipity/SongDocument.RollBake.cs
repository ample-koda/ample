using System.Windows;
using System.Windows.Controls;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// Making computed notes editable, as the web does: the strip above the piano roll (in the tab and in the roll window) and the quick actions of the code offer
/// Make editable and Bake resulting notes for a pipeline, and Write as notes (after a question that says how many notes) and the melody editor for a melody or chords.
/// </summary>
public sealed partial class SongDocument
{
    private RollBakeBar? rollBake;
    private RollBakeBar? floatBake;

    private RollBakeBar BakeBar()
    {
        RollBakeBar bar = new();
        bar.MakeEditable += (block, source) => MakeNotesEditable(block, source, Window.GetWindow(bar));
        bar.Bake += block => BakeNotes(block, false);
        bar.MelodyEditor += OpenMelodyOf;
        return bar;
    }

    // the roll window: the strip above its roll
    private DockPanel FloatRollHost(PianoRollView view)
    {
        floatBake = BakeBar();
        DockPanel host = new() { LastChildFill = true };
        DockPanel top = new() { LastChildFill = false, Margin = new Thickness(6, 4, 6, 4) };
        Button play = PreviewButton();
        DockPanel.SetDock(play, Dock.Left);
        top.Children.Add(play);
        DockPanel.SetDock(top, Dock.Top);
        Button snap = SnapButton();
        DockPanel.SetDock(snap, Dock.Left);
        top.Children.Insert(0, snap);
        StackPanel strip = RollToolStrip.Make();
        DockPanel.SetDock(strip, Dock.Left);
        top.Children.Add(strip);
        Button tools = ToolsButton(() => view);
        tools.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(tools, Dock.Left);
        top.Children.Add(tools);
        host.Children.Add(top);
        RollOverview overview = new(view) { Margin = new Thickness(0, 0, RowScrollBar.BarWidth, 0) };
        DockPanel.SetDock(overview, Dock.Top);
        host.Children.Add(overview);
        DockPanel.SetDock(floatBake, Dock.Top);
        host.Children.Add(floatBake);
        host.Children.Add(DressRoll(view));
        return host;
    }

    private void OpenMelodyOf(string block)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is { } node && RollBake.WrittenLine(node) is { } line) OpenMelodyEditor(block, line);
    }

    /// <summary>Makes the computed notes of a clip editable: a pipeline becomes plain notes, a melody or chords is written out as notes after a question.</summary>
    /// <param name="block">The clip.</param>
    /// <param name="source">Where its notes come from.</param>
    /// <param name="owner">The window the question belongs to, or null for the main window.</param>
    /// <param name="ask">Whether a melody or chords is written out only after a question; the frame over the roll asked already.</param>
    public void MakeNotesEditable(string block, ClipNotesSource source, Window? owner = null, bool ask = true)
    {
        if (source == ClipNotesSource.Pipeline)
        {
            BakeNotes(block, true);
            return;
        }

        if (source != ClipNotesSource.Written || Parsed is not { } doc) return;
        if (RollBake.WrittenNotes(doc, block) is not { } made || doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node)
        {
            StatusChanged?.Invoke($"{block} has no melody or chords to write out.");
            return;
        }

        string line = RollBake.WrittenLine(node) ?? "melody";
        if (!ask)
        {
            // no second question
        }
        else if (WriteOutAsk is { } answer)
        {
            if (!answer(block, made.Count)) return;
        }
        else if ((owner ?? Window.GetWindow(this)) is { } asker)
        {
            string message = $"{block} is written with {line}. The roll edits notes, so the clip is written out as {made.Count} notes and the {line} line is removed. "
                + $"This is one change: Undo brings the {line} back.";
            if (ChoiceDialog.Ask(asker, "Write the clip as notes?", message, [$"Write {made.Count} notes", "Cancel"]) != 0) return;
        }

        int count = 0;
        ApplyEdit((d, text) => RollBake.WriteOut(text, d.Spec ?? session.Spec, block, out count), $"{block} is written as notes now.");
        if (count > 0) StatusChanged?.Invoke($"{block} is written as {count} notes now; Undo brings the {line} back.");
    }

    /// <summary>Gets or sets what answers the question before a write-out instead of the dialog (a test), or null for the dialog.</summary>
    internal Func<string, int, bool>? WriteOutAsk { get; set; }

    /// <summary>The actions of the code for a line (1 first) in a clip with computed notes: the same as the strip above the roll.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The actions.</returns>
    internal IReadOnlyList<(string Title, Action Run)> NotesActionsAt(int line)
    {
        int at = line - 1;
        BlockNode? node = Parsed?.Blocks.Where(b => b.Line <= at && (b.CloseLine >= at || b.Line == at)).OrderByDescending(b => b.Line).FirstOrDefault();
        if (node is null || editor.IsReadOnly) return [];
        string name = node.Name;
        return RollBake.SourceOf(node) switch
        {
            ClipNotesSource.Pipeline =>
            [
                ($"Make {name} editable (plain notes)", () => MakeNotesEditable(name, ClipNotesSource.Pipeline)),
                ($"Bake the resulting notes of {name}", () => BakeNotes(name, false)),
            ],
            ClipNotesSource.Written => [($"Write {name} as notes", () => MakeNotesEditable(name, ClipNotesSource.Written))],
            _ => [],
        };
    }
}
