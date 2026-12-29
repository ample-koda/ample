using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>
/// The command palette (plan U1, Ctrl+Shift+P) and the shortcut overview (U2, Options > Keyboard shortcuts). The palette reads the menu bar as it is
/// (so a new menu item is in it at once), what can be done with the file, the block and the problem that are chosen, and the commands of the key map
/// that have no menu item; it runs the chosen one as a click on the item, or through the key map.
/// </summary>
public partial class MainWindow
{
    private Popup? palette;

    private void CommandPaletteClick(object sender, RoutedEventArgs e) => ShowCommandPalette();

    private void KeyboardShortcutsClick(object sender, RoutedEventArgs e) => ShowShortcuts();

    /// <summary>Opens the command palette.</summary>
    private void ShowCommandPalette()
    {
        if (palette is { IsOpen: true }) return;
        IReadOnlyList<PaletteEntry> entries = PaletteEntries();
        palette = QuickPick.Show(
            this,
            "Type a command",
            "Commands",
            typed => [.. CommandPalette.Rank(entries, typed).Select(e => new QuickPickItem(e.FullTitle, e.Keys, e) { Hint = HintOf(e) })],
            row => { if (row.Value is PaletteEntry entry) _ = Dispatcher.InvokeAsync(() => RunPaletteEntry(entry)); },   // after the box gave the focus back
            Hints.ShowFor);
    }

    /// <summary>What an entry does, for the hint panel: the hint of its menu item, else the title of the key map.</summary>
    /// <param name="entry">The entry.</param>
    /// <returns>The hint.</returns>
    internal static string HintOf(PaletteEntry entry) => entry.Hint.Length > 0 ? entry.Hint : entry.Target is MenuItem item ? Hint.Find(item) : entry.Title;

    /// <summary>Everything the palette offers now.</summary>
    /// <returns>The entries, in the order of the menu; what is chosen in the Project panel comes first while the panel has the keyboard, else last.</returns>
    internal IReadOnlyList<PaletteEntry> PaletteEntries()
    {
        HashSet<string> off = new(StringComparer.Ordinal);
        IEnumerable<PaletteEntry> menu = CommandPalette.Entries(MenuEntries(off), id => KeyMap.KeysOf(settings.Shortcuts.Keys, id), off)
            .Where(e => SourceControlModel.Offers(e.Target as string, SourceState));   // what the menu leaves out is not offered here either
        PaletteEntry[] files = LookOnly || session is null ? [] :
            [.. Explorer.ChosenActions().Select(a => new PaletteEntry(a.Title, "Project", a.Keys, (Action)(() => Explorer.Run(a.Action))) { Hint = a.Hint })];
        PaletteEntry[] block = LookOnly ? [] : [.. ChosenBlockActions()];
        bool first = EditFocus.Up(EditFocus.Last).Any(d => ReferenceEquals(d, Explorer));
        return [.. first ? files : [], .. menu, .. block, .. ChosenHelp(), .. first ? [] : files];
    }

    // what the right-click menu of the chosen block offers, with the same names
    private IEnumerable<PaletteEntry> ChosenBlockActions()
    {
        if (ActiveSong is not { SelectedNode: { } block } song || song.Board.MenuOf(block.Name) is not { } menu) yield break;
        ThingMenu.Arrange(menu, "board-block");
        foreach (MenuAction action in ThingMenu.Actions(menu))
        {
            if (!action.Item.IsEnabled || action.Name.StartsWith("Help for ", StringComparison.Ordinal)) continue;   // the help is there already
            string group = action.Inside.Length > 0 ? block.Name + " > " + action.Inside : block.Name;
            yield return new PaletteEntry(action.Name, group, action.Keys, action.Item) { Hint = action.Hint };
        }
    }

    // the help for the chosen block and the chosen problem
    private IEnumerable<PaletteEntry> ChosenHelp()
    {
        if (ActiveSong?.SelectedNode is { } block && HelpAnchors.ForBlock(block.Type) is not null)
        {
            yield return new PaletteEntry($"Help for {block.Name} ({block.Type})", "Assistance", string.Empty, (Action)(() => HelpForBlockClick(this, new RoutedEventArgs())))
            {
                Hint = "What this block does",
            };
        }

        if (ErrorList.SelectedDiagnostic is { } problem && HelpAnchors.ForCode(problem.Code) is not null)
        {
            yield return new PaletteEntry("Help for problem " + problem.Code, "Assistance", string.Empty, (Action)(() => HelpForProblemClick(this, new RoutedEventArgs())))
            {
                Hint = "What the chosen problem means and how to fix it",
            };
        }
    }

    /// <summary>Collects the menu items that run something, with their place in the menu and the key map id they name.</summary>
    private List<(PaletteEntry Entry, string? CommandId)> MenuEntries(HashSet<string> off)
    {
        List<(PaletteEntry, string?)> found = [];
        foreach (MenuItem top in MainMenu.Items.OfType<MenuItem>())
        {
            if (ReferenceEquals(top, MenuMore)) continue;   // it holds copies of the menus that do not fit
            // the handlers of a menu that opens bring its check marks and enabled states up to date (the View menu reads the panels)
            top.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, top));
            Collect(top, CommandPalette.Plain(top.Header as string), found, off);
        }

        return found;
    }

    private void Collect(MenuItem parent, string group, List<(PaletteEntry, string?)> found, HashSet<string> off)
    {
        foreach (MenuItem item in parent.Items.OfType<MenuItem>())
        {
            if (ReferenceEquals(item, RecentMenu)) continue;   // the recent projects are filled when that menu opens
            string title = CommandPalette.Plain(item.Header as string);
            if (title.Length == 0) continue;
            if (item.Items.OfType<MenuItem>().Any())
            {
                Collect(item, group + " > " + title, found, off);
                continue;
            }

            string? id = item.Tag is string tag && tag.StartsWith("keys:", StringComparison.Ordinal) ? tag[5..] : null;
            if (!item.IsEnabled || item.Visibility != Visibility.Visible)
            {
                if (id is not null && !item.IsEnabled) off.Add(id);
                continue;
            }

            if (item.IsCheckable) title += item.IsChecked ? " (on)" : " (off)";
            found.Add((new PaletteEntry(title, group, item.InputGestureText ?? string.Empty, item), id));
        }
    }

    /// <summary>Runs a palette entry: a menu item as a click (a check item flips first, as a click does), a key map command through the key map.</summary>
    private void RunPaletteEntry(PaletteEntry entry)
    {
        switch (entry.Target)
        {
            case MenuItem item:
                if (!item.IsEnabled) { Status.Text = entry.Title + " is not available now."; return; }
                if (item.IsCheckable) item.IsChecked = !item.IsChecked;
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
                if (item.Command is RoutedCommand routed) routed.Execute(item.CommandParameter, item.CommandTarget ?? this);
                else if (item.Command is { } command && command.CanExecute(item.CommandParameter)) command.Execute(item.CommandParameter);
                return;
            case Action run: run(); return;
            case string id:
                if (!Run(id)) Status.Text = entry.Title + ": nothing to do here (open a song or put the cursor in its source first).";
                return;
        }
    }

    /// <summary>Opens the shortcut overview of the active key profile with the person's own keys.</summary>
    private void ShowShortcuts()
    {
        string profile = KeyMap.ActiveProfile;   // the one that holds now, also when the project chose it
        string title = KeyMap.Profiles.First(p => p.Id == profile).Title;
        ShortcutsWindow window = new(ShortcutSheet.Lines(settings.Shortcuts.Keys, profile), title) { Owner = this };
        window.Show();
    }
}
