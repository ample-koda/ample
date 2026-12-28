using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity.Tests;

/// <summary>The menu bar: its menus, one access key per item, the Edit menu in the view that has the keyboard, and what the palette offers for what is chosen.</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class MenuBarTests
{
    [Fact]
    public void The_menus_are_there_and_no_access_key_is_used_twice() => MainWindowRig.Check(
        rig =>
        {
            Menu bar = rig.Window.MainMenu;
            Assert.Equal(["File", "Edit", "View", "Play", "Build", "Project", "Tools", "Options", "Assistance", "»"], bar.Items.OfType<MenuItem>().Skip(1).Select(Text));
            Assert.Empty(rig.Window.AmpleMenu.Items);   // the badge opens About
            List<string> twice = [.. Twice("the bar", bar)];
            Assert.True(twice.Count == 0, string.Join("; ", twice));
            Assert.Equal(["Get sound packs…", "Choose a sample…", "Linked folders and bundles…", "Plugins…"], rig.Window.ToolsMenu.Items.OfType<MenuItem>().TakeLast(4).Select(Text));
        },
        sourceControl: false,
        history: false);

    [Fact]
    public void Edit_works_on_the_board_and_in_the_source() => MainWindowRig.Check(
        rig =>
        {
            MainWindow window = rig.Window;
            rig.Song.RestoreText(MainWindowRig.One + "\nsynth lead {\n  notes \"C4:1\"\n}\n\nmaster out {\n}\nfrom lead.audio -> out.audio\n", "typed");
            WpfThread.PumpUntilChecked(rig.Song);
            rig.Song.ViewIndex = 0;
            WpfThread.PumpUntil(() => Named(window, "Block board") is { IsVisible: true });
            BlockGraphView board = (BlockGraphView)Named(window, "Block board")!;
            EditFocus.Note(board);
            Assert.Same(board, window.EditTarget());
            EditFocus.Note(new TextBox());   // a box that is gone: the view that is shown
            Assert.Same(board, window.EditTarget());
            WpfThread.PumpUntil(() =>
            {
                Open(window.EditMenu);
                return Item(window, "Select all").IsEnabled;   // the graph of the song came
            }, limitMs: 20_000);
            Assert.True(Item(window, "Select all").IsEnabled);
            Assert.False(Item(window, "Cut").IsEnabled);
            Click(Item(window, "Select all"));
            Assert.NotEmpty(board.SelectedBlocks);
            Open(window.EditMenu);
            Assert.True(Item(window, "Delete").IsEnabled);
            Assert.Equal("Ctrl+D", Item(window, "Duplicate").InputGestureText);
            Click(Item(window, "Deselect"));
            Assert.Empty(board.SelectedBlocks);

            rig.Song.ViewIndex = 1;
            WpfThread.PumpUntil(() => window.EditTarget() is TextEditView);   // the board is not shown any more
            string before = rig.Song.Text;
            Click(Item(window, "Select all"));
            Open(window.EditMenu);
            Assert.True(Item(window, "Delete").IsEnabled);
            Assert.False(Item(window, "Duplicate").IsEnabled);
            Click(Item(window, "Delete"));
            Assert.Equal(string.Empty, rig.Song.Text);
            rig.Song.Undo();
            Assert.Equal(before, rig.Song.Text);
        },
        sourceControl: false,
        history: false);

    [Fact]
    public void The_palette_names_the_chosen_file_and_puts_it_first_while_the_Project_panel_has_the_keyboard() => MainWindowRig.Check(
        rig =>
        {
            MainWindow window = rig.Window;
            window.Explorer.ChooseOnly([]);
            Assert.DoesNotContain(window.PaletteEntries(), e => e.Title.StartsWith("Rename ", StringComparison.Ordinal) && e.Group == "Project");
            window.Explorer.ChooseOnly([rig.File("song.amplet")]);
            IReadOnlyList<PaletteEntry> entries = window.PaletteEntries();
            PaletteEntry rename = entries.Single(e => e.FullTitle == "Project > Rename song.amplet…");
            Assert.NotSame(rename, entries[0]);
            Assert.Equal("Give it another name; the songs follow", MainWindow.HintOf(rename));
            Assert.DoesNotContain(entries, e => e.Title == "Play song.amplet");   // no sound
            Assert.DoesNotContain(MainWindow.ItemsUnder(window.MainMenu), i => Text(i) == "Rename…");
        },
        sourceControl: false,
        history: false);

    [Fact]
    public void The_Koda_menu_follows_Koda_and_the_guide_names_the_view() => MainWindowRig.Check(
        rig =>
        {
            MainWindow window = rig.Window;
            rig.Song.ViewIndex = 3;
            Open(window.AssistanceMenu);
            Assert.Equal("Guide: Piano roll", Text(window.GuideForViewItem));
            bool muted = window.KodaHelper.Muted;
            Click(window.KodaMuteItem);
            Assert.Equal(!muted, window.KodaHelper.Muted);
            Assert.Equal(!muted, window.KodaMuteItem.IsChecked);
            Click(window.KodaMuteItem);
            Assert.Equal(muted, window.KodaHelper.Muted);
        },
        sourceControl: false,
        history: false);

    [Fact]
    public void What_a_menu_takes_does_not_change_the_place_that_Edit_works_in() => WpfThread.Run(() =>
    {
        TextBox box = new();
        EditFocus.Note(box);
        MenuItem item = new();
        _ = new ContextMenu { Items = { item } };
        EditFocus.Note(item);
        Assert.IsType<TextEditView>(EditFocus.ViewAt(box));
        Assert.Null(EditFocus.ViewAt(item));
        Assert.Null(EditFocus.Last);   // the box is in no window: not on the screen
    });

    private static string Text(MenuItem item) => CommandPalette.Plain(item.Header as string);

    private static MenuItem Item(MainWindow window, string title) => window.EditMenu.Items.OfType<MenuItem>().Single(i => Text(i) == title);

    private static void Open(MenuItem menu) => menu.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, menu));

    private static void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));

    private static FrameworkElement? Named(DependencyObject root, string name) =>
        DialogParts.All<FrameworkElement>(root).FirstOrDefault(e => System.Windows.Automation.AutomationProperties.GetName(e) == name);

    private static IEnumerable<string> Twice(string place, ItemsControl menu)
    {
        MenuItem[] items = [.. menu.Items.OfType<MenuItem>()];
        foreach (IGrouping<char, MenuItem> same in items.Where(i => Key(i) != '\0').GroupBy(Key).Where(g => g.Count() > 1))
        {
            yield return place + ": " + string.Join(" and ", same.Select(i => i.Header));
        }

        foreach (string inside in items.SelectMany(i => Twice(Text(i), i))) yield return inside;
    }

    private static char Key(MenuItem item)
    {
        string header = (item.Header as string ?? string.Empty).Replace("__", string.Empty, StringComparison.Ordinal);
        int at = header.IndexOf('_', StringComparison.Ordinal);
        return at >= 0 && at + 1 < header.Length ? char.ToUpperInvariant(header[at + 1]) : '\0';
    }
}
