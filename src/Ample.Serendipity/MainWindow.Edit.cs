using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Editing;

namespace Ample.Serendipity;

/// <summary>
/// The Edit menu: cut, copy, paste, duplicate, delete, select all and deselect work in the view or the text that had the keyboard (<see cref="EditFocus"/>), else in the view that is shown.
/// </summary>
public partial class MainWindow
{
    private static readonly Dictionary<EditAct, string> EditKeys = new()
    {
        [EditAct.Cut] = "Ctrl+X",
        [EditAct.Copy] = "Ctrl+C",
        [EditAct.Paste] = "Ctrl+V",
        [EditAct.Delete] = "Del",
        [EditAct.SelectAll] = "Ctrl+A",
    };

    /// <summary>Every item of a menu, also those in its submenus.</summary>
    /// <param name="menu">The menu.</param>
    /// <returns>The items.</returns>
    internal static IEnumerable<MenuItem> ItemsUnder(ItemsControl menu) => menu.Items.OfType<MenuItem>().SelectMany(i => ItemsUnder(i).Prepend(i));

    /// <summary>The view or the text that the Edit menu works in now.</summary>
    /// <returns>It, or null.</returns>
    internal IEditView? EditTarget() => EditFocus.ViewAt(EditFocus.Last) ?? ((ActiveDocument as DependencyObject) is { } shown ? ShownEditView(shown) : null);

    private static EditAct? ActOf(MenuItem item) =>
        item.Tag is string tag && tag.StartsWith("edit:", StringComparison.Ordinal) && Enum.TryParse(tag["edit:".Length..], out EditAct act) ? act : null;

    // the first view on the screen that has something to edit; next to the rack, the playlist or the mixer that is chosen decides
    private IEditView? ShownEditView(DependencyObject at)
    {
        if (at is UIElement { IsVisible: false }) return null;
        if (at is TextArea) return EditFocus.ViewAt(at);
        if (at is IEditView view && !(ActiveSong?.ActiveLane is { } lane && (lane != LanePart.Rack) == (at is SongRackView))) return view;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
        {
            if (ShownEditView(VisualTreeHelper.GetChild(at, i)) is { } found) return found;
        }

        return null;
    }

    private void EditMenuOpened(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, EditMenu)) return;
        IEditView? view = EditTarget();
        foreach (MenuItem item in EditMenu.Items.OfType<MenuItem>())
        {
            if (ActOf(item) is not { } act) continue;
            item.IsEnabled = view?.CanEdit(act) == true;
            string id = CommandOf(view, act);
            item.InputGestureText = KeyMap.Find(id) is null ? EditKeys.GetValueOrDefault(act, string.Empty) : KeyMap.KeysOf(settings.Shortcuts.Keys, id);
        }
    }

    // the command of the key map that is this act in the view
    private static string CommandOf(IEditView? view, EditAct act) => act switch
    {
        _ when view is null => string.Empty,
        EditAct.Duplicate when view is TimelineView => "arr-copy",
        EditAct.SelectAll => view.CommandPrefix + "-select-all",
        _ => view.CommandPrefix + "-" + act.ToString().ToLowerInvariant(),
    };

    private void EditActClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item || ActOf(item) is not { } act) return;
        string name = CommandPalette.Plain(item.Header as string);
        if (act is not (EditAct.Copy or EditAct.SelectAll or EditAct.Deselect) && RefusedInLook(name)) return;
        if (EditTarget() is { } view && view.CanEdit(act)) view.Edit(act);
        else Status.Text = name + ": nothing is chosen.";
    }
}
