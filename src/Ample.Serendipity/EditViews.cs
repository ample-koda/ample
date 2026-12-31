using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;
using ICSharpCode.AvalonEdit.Editing;

namespace Ample.Serendipity;

/// <summary>What the Edit menu does with what is chosen.</summary>
internal enum EditAct
{
    /// <summary>Takes it out, to paste it elsewhere.</summary>
    Cut,

    /// <summary>Copies it.</summary>
    Copy,

    /// <summary>Puts in what was cut or copied.</summary>
    Paste,

    /// <summary>Copies it next to itself.</summary>
    Duplicate,

    /// <summary>Deletes it.</summary>
    Delete,

    /// <summary>Chooses everything.</summary>
    SelectAll,

    /// <summary>Chooses nothing.</summary>
    Deselect,
}

/// <summary>A view the Edit menu works in: each act does what the key of the view does.</summary>
internal interface IEditView
{
    /// <summary>Gets what the ids of its commands in the key map begin with ("roll" for roll-copy), or empty for a text.</summary>
    string CommandPrefix { get; }

    /// <summary>Whether an act does something now.</summary>
    /// <param name="act">The act.</param>
    /// <returns>True when it does.</returns>
    bool CanEdit(EditAct act);

    /// <summary>Does it.</summary>
    /// <param name="act">The act.</param>
    void Edit(EditAct act);
}

/// <summary>Where the keyboard was before a menu, a context menu or the palette took it: the place the Edit menu works in.</summary>
internal static class EditFocus
{
    private static readonly WeakReference<UIElement?> Kept = new(null);
    private static bool watching;

    /// <summary>Gets that place, or null.</summary>
    public static UIElement? Last => Kept.TryGetTarget(out UIElement? at) && at.CheckAccess() && at.IsVisible ? at : null;

    /// <summary>Follows the keyboard in every window of the Studio.</summary>
    public static void Watch()
    {
        if (watching) return;
        watching = true;
        EventManager.RegisterClassHandler(typeof(Window), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) => Note(e.NewFocus)), handledEventsToo: true);
    }

    /// <summary>Notes the place that has the keyboard; a menu is no such place.</summary>
    /// <param name="at">The place.</param>
    internal static void Note(IInputElement? at)
    {
        if (at is UIElement place and not (MenuBase or MenuItem or Window) && Up(place).All(d => d is not MenuBase)) Kept.SetTarget(place);
    }

    /// <summary>The view around a place that the Edit menu works in, or null.</summary>
    /// <param name="at">The place.</param>
    /// <returns>The view.</returns>
    public static IEditView? ViewAt(DependencyObject? at)
    {
        foreach (DependencyObject d in Up(at))
        {
            if (d is TextArea or TextBoxBase) return new TextEditView((UIElement)d);
            if (d is IEditView view) return view;
        }

        return null;
    }

    /// <summary>A place and everything it is in.</summary>
    /// <param name="at">The place.</param>
    /// <returns>From the inside out.</returns>
    public static IEnumerable<DependencyObject> Up(DependencyObject? at)
    {
        for (DependencyObject? d = at; d is not null; d = (d is Visual ? VisualTreeHelper.GetParent(d) : null) ?? LogicalTreeHelper.GetParent(d)) yield return d;
    }
}

/// <summary>A text: the source of a song, a text file or a box. The commands of the text itself do the work.</summary>
/// <param name="text">The text area or the box.</param>
internal sealed class TextEditView(UIElement text) : IEditView
{
    /// <inheritdoc/>
    public string CommandPrefix => string.Empty;

    /// <inheritdoc/>
    public bool CanEdit(EditAct act) => act == EditAct.Deselect || (CommandOf(act) is { } command && command.CanExecute(null, text));

    /// <inheritdoc/>
    public void Edit(EditAct act)
    {
        if (act == EditAct.Deselect)
        {
            if (text is TextArea area) area.ClearSelection();
            else if (text is TextBox box) box.Select(box.CaretIndex, 0);
        }
        else
        {
            CommandOf(act)?.Execute(null, text);
        }
    }

    private static RoutedUICommand? CommandOf(EditAct act) => act switch
    {
        EditAct.Cut => ApplicationCommands.Cut,
        EditAct.Copy => ApplicationCommands.Copy,
        EditAct.Paste => ApplicationCommands.Paste,
        EditAct.Delete => EditingCommands.Delete,
        EditAct.SelectAll => ApplicationCommands.SelectAll,
        _ => null,
    };
}

/// <summary>The board in the Edit menu.</summary>
public sealed partial class BlockGraphView : IEditView
{
    /// <inheritdoc/>
    string IEditView.CommandPrefix => "board";

    /// <inheritdoc/>
    bool IEditView.CanEdit(EditAct act) => act switch
    {
        EditAct.Paste => true,
        EditAct.SelectAll => graph.Nodes.Count > 0,
        EditAct.Delete or EditAct.Deselect => SelectedLink is not null || SelectedBlocks.Count > 0,
        _ => SelectedBlocks.Count > 0,
    };

    /// <inheritdoc/>
    void IEditView.Edit(EditAct act)
    {
        switch (act)
        {
            case EditAct.SelectAll: SelectAll(); break;
            case EditAct.Delete: DeleteChosen(); break;
            case EditAct.Cut: BoardCommandRequested?.Invoke("board-cut"); break;
            case EditAct.Copy: BoardCommandRequested?.Invoke("board-copy"); break;
            case EditAct.Paste: BoardCommandRequested?.Invoke("board-paste"); break;
            case EditAct.Duplicate: BoardCommandRequested?.Invoke("board-duplicate"); break;
            case EditAct.Deselect: BoardCommandRequested?.Invoke("board-deselect"); break;
        }
    }

    // the Delete key: the chosen link, else the chosen blocks
    private bool DeleteChosen()
    {
        if (SelectedLink is { } link) LinkRemoveRequested?.Invoke(link);
        else if (selected.Count > 0) RemoveSelected();
        else if (SelectedBlock is { } chosen) BlockRemoveRequested?.Invoke(chosen);
        else return false;
        return true;
    }
}

/// <summary>The piano roll in the Edit menu.</summary>
public sealed partial class PianoRollView : IEditView
{
    /// <inheritdoc/>
    string IEditView.CommandPrefix => "roll";

    /// <inheritdoc/>
    bool IEditView.CanEdit(EditAct act) => act == EditAct.Paste || (act == EditAct.SelectAll ? notes.Count > 0 : notes.Any(n => n.Selected));

    /// <inheritdoc/>
    void IEditView.Edit(EditAct act)
    {
        switch (act)
        {
            case EditAct.SelectAll: SelectAll(); break;
            case EditAct.Delete: DeleteNotes([.. notes.Where(n => n.Selected)]); break;
            case EditAct.Cut: RunCommand("roll-cut"); break;
            case EditAct.Copy: RunCommand("roll-copy"); break;
            case EditAct.Paste: RunCommand("roll-paste"); break;
            case EditAct.Duplicate: RunCommand("roll-duplicate"); break;
            case EditAct.Deselect: RunCommand("roll-deselect"); break;
        }
    }

    private void DeleteNotes(List<EditNote> chosen)
    {
        foreach (EditNote n in chosen) notes.Remove(n);
        RaiseChanged();
    }
}

/// <summary>The arrangement in the Edit menu.</summary>
public sealed partial class TimelineView : IEditView
{
    /// <inheritdoc/>
    string IEditView.CommandPrefix => "arr";

    private Part? ChosenPart =>
        SelectedBlock is { } block && lanes.FirstOrDefault(l => l.Name == block) is { } lane && selectedPart >= 0 && selectedPart < lane.Parts.Count
            ? lane.Parts[selectedPart] : null;

    /// <inheritdoc/>
    bool IEditView.CanEdit(EditAct act) => act is EditAct.Duplicate or EditAct.Delete or EditAct.Deselect && ChosenPart is not null;

    /// <inheritdoc/>
    void IEditView.Edit(EditAct act)
    {
        if (ChosenPart is not { } part || SelectedBlock is not { } block) return;
        if (act == EditAct.Delete) PartRemoveRequested?.Invoke(block, selectedPart);
        else if (act == EditAct.Duplicate) RunClipCommand("arr-copy", block, part);
        else if (act == EditAct.Deselect) RunClipCommand("arr-deselect", block, part);
    }
}

/// <summary>The lines of the playlist in the Edit menu.</summary>
public sealed partial class PlaylistView : IEditView
{
    /// <inheritdoc/>
    string IEditView.CommandPrefix => "pl";

    /// <inheritdoc/>
    bool IEditView.CanEdit(EditAct act) => act switch
    {
        EditAct.Paste => copiedClip is not null && LineByKey(selectedLine) is { } line && ClipBlock(line) is not null,
        EditAct.Cut => SelectedClip() is { } clip && CanCut(clip),
        EditAct.Copy or EditAct.Duplicate or EditAct.Delete or EditAct.Deselect => SelectedClip() is not null,
        _ => false,
    };

    /// <inheritdoc/>
    void IEditView.Edit(EditAct act)
    {
        if (act == EditAct.Paste) LineKeys(Key.V, ModifierKeys.Control);
        else if (act == EditAct.Copy) LineKeys(Key.C, ModifierKeys.Control);
        else if (act == EditAct.Cut) LineKeys(Key.X, ModifierKeys.Control);
        else if (act == EditAct.Deselect) Choose(null, null, null);
        else if (SelectedClip() is not { } clip) return;
        else if (act == EditAct.Delete) RemoveClip(clip.Block, clip.Index);
        else if (act == EditAct.Duplicate) ClipCopyRequested?.Invoke(clip.Block, clip.Index);
    }
}

/// <summary>The tracks of the playlist in the Edit menu.</summary>
internal sealed partial class TracksView : IEditView
{
    /// <inheritdoc/>
    string IEditView.CommandPrefix => "pl";

    /// <inheritdoc/>
    bool IEditView.CanEdit(EditAct act) => act switch
    {
        EditAct.SelectAll => clips.Count > 0,
        EditAct.Deselect => Picked.Count > 0,
        EditAct.Duplicate => !host.Locked && Picked.Any(c => !c.Whole),
        EditAct.Delete => !host.Locked && Picked.Count > 0,
        _ => false,
    };

    /// <inheritdoc/>
    void IEditView.Edit(EditAct act)
    {
        if (act == EditAct.SelectAll) PickAll();
        else if (act == EditAct.Deselect) Unpick();
        else if (act == EditAct.Delete) host.Remove(Picked);
        else if (act == EditAct.Duplicate && !ManyKey("pl-duplicate", Key.None) && Picked is [{ } one]) Do("pl-duplicate", one);
    }
}

/// <summary>The channel rack in the Edit menu.</summary>
internal sealed partial class SongRackView : IEditView
{
    /// <inheritdoc/>
    string IEditView.CommandPrefix => "rack";

    // the row that has the keys is drawn only while the rack has the keyboard: without it, only rows that were picked count as chosen
    private bool HasChoice => focusRow < rows.Count && (picked.Count > 0 || EditFocus.Up(EditFocus.Last).Any(d => ReferenceEquals(d, this)));

    /// <inheritdoc/>
    bool IEditView.CanEdit(EditAct act) => HasChoice && act switch
    {
        EditAct.Copy => rows[focusRow].Steps is { Count: > 0 },
        EditAct.Cut or EditAct.Paste => !locked && rows[focusRow].Steps is { Count: > 0 },
        EditAct.Duplicate => !locked,
        EditAct.Delete => !locked && focusCell < 0,
        EditAct.Deselect => true,
        _ => false,
    };

    /// <inheritdoc/>
    void IEditView.Edit(EditAct act)
    {
        if (act == EditAct.Delete) DeleteRow();
        else Do("rack-" + act.ToString().ToLowerInvariant());
        InvalidateVisual();
    }

    private void DeleteRow()
    {
        if (Picked is { Count: > 1 } many) host.Many(many, RackMany.Delete);
        else host.Remove(Picked.Count == 1 ? Picked[0] : rows[focusRow]);
    }
}

/// <summary>The Project panel in the Edit menu.</summary>
public sealed partial class SolutionExplorerPanel : IEditView
{
    /// <inheritdoc/>
    string IEditView.CommandPrefix => string.Empty;

    /// <inheritdoc/>
    bool IEditView.CanEdit(EditAct act) => act switch
    {
        EditAct.SelectAll => rows.Count > 1,
        EditAct.Delete or EditAct.Deselect => SelectedPaths.Count > 0,
        EditAct.Duplicate => SelectedPaths.Count == 1,
        _ => false,
    };

    /// <inheritdoc/>
    void IEditView.Edit(EditAct act)
    {
        if (act == EditAct.SelectAll) ChooseAll();
        else if (act == EditAct.Deselect) ChooseOnly([]);
        else if (act == EditAct.Delete) Run("delete");
        else if (act == EditAct.Duplicate) Run("duplicate");
    }

    private void ChooseAll() => SetSelection(rows.Where(r => !r.Node.IsRoot).Select(r => r.Node.FullPath));

    /// <summary>What can be done with the chosen rows, for the command palette: the action (<see cref="Run"/>), its title with the name in it, its key and what it does.</summary>
    /// <returns>The actions; none when nothing is chosen.</returns>
    internal IReadOnlyList<(string Action, string Title, string Keys, string Hint)> ChosenActions()
    {
        IReadOnlyList<string> chosen = SelectedPaths;
        if (chosen.Count == 0) return [];
        if (chosen.Count > 1)
        {
            return
            [
                ("move", $"Move {chosen.Count} items to folder…", string.Empty, "Move the chosen files to another folder"),
                ("delete", $"Delete {chosen.Count} items", "Del", "Delete the chosen files"),
            ];
        }

        if (Find(chosen[0]) is not { IsRoot: false, IsOutline: false } node) return [];
        string name = node.Name;
        List<(string, string, string, string)> found = [("rename", $"Rename {name}…", "F2", "Give it another name; the songs follow")];
        if (Playback.SoundFiles.IsSound(node.FullPath)) found.Add(("play", "Play " + name, string.Empty, "Hear this sound"));
        if (!node.IsFolder) found.Add(("use", $"Use {name} in the song", string.Empty, "Add this file to the open song"));
        if (!node.IsFolder) found.Add(("where-used", $"Show where {name} is used", string.Empty, "Find the songs that use this file"));
        if (IsMidi(node.FullPath)) found.Add(("midi-details", "Details of " + name, string.Empty, "The tracks and notes of this MIDI file"));
        found.Add(("duplicate", "Duplicate " + name, string.Empty, "Copy it next to itself"));
        found.Add(("move", $"Move {name} to folder…", string.Empty, "Move it to another folder of the project"));
        found.Add(("delete", "Delete " + name, "Del", "Delete it"));
        found.Add(("reveal", $"Show {name} in File Explorer", string.Empty, "Open the File Explorer of Windows at this file"));
        found.Add(("copy-name", "Copy the name of " + name, string.Empty, "Copy the file name"));
        found.Add(("copy-relative", $"Copy the path of {name} in the project", string.Empty, "Copy where the file is in the project"));
        found.Add(("copy-full", "Copy the full path of " + name, string.Empty, "Copy where the file is on this computer"));
        return found;
    }
}
