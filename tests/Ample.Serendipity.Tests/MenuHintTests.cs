using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity.Tests;

/// <summary>Every item of the menus says what it does in the hint panel: under the mouse, under the arrow keys and as a row of the command palette.</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class MenuHintTests
{
    [Fact]
    public void Every_menu_item_and_every_palette_row_has_a_hint() => MainWindowRig.Check(
        rig =>
        {
            Menu menu = (Menu)rig.Window.FindName("MainMenu");
            IReadOnlyList<PaletteEntry> entries = rig.Window.PaletteEntries();   // brings the menus up to date
            List<string> without = [];
            List<string> tooLong = [];
            int seen = 0;
            foreach ((MenuItem item, string place) in menu.Items.OfType<MenuItem>().SelectMany(m => All(m, string.Empty)))
            {
                seen++;
                string hint = OwnHint(item);
                if (hint.Length == 0) without.Add(place);
                if (Hint.GetText(item) is { Length: > 70 }) tooLong.Add(place);
            }

            Assert.True(seen > 150, "menu items seen: " + seen);
            Assert.True(without.Count == 0, "Without a hint: " + string.Join("; ", without));
            Assert.True(tooLong.Count == 0, "Longer than 70: " + string.Join("; ", tooLong));
            Assert.True(entries.Count > 100, "palette rows: " + entries.Count);
            Assert.DoesNotContain(entries, e => MainWindow.HintOf(e).Length == 0);
            Assert.Equal("Build the whole song first, then play it", MainWindow.HintOf(entries.Single(e => e.FullTitle.StartsWith("Play > Play mode > Build", StringComparison.Ordinal))));
        },
        sourceControl: false,
        history: false);

    [Fact]
    public void A_folded_menu_keeps_the_hints() => WpfThread.Run(() =>
    {
        MenuItem item = new() { Header = "Wave" };
        Hint.SetText(item, "The waveform");
        Assert.Equal("The waveform", Hint.Find(MenuMirror.Mirror(item)));
    });

    [Fact]
    public void The_box_carries_the_hint_of_the_chosen_row() => WpfThread.Run(() =>
    {
        List<string?> shown = [];
        Border owner = new();
        QuickPickItem[] rows = [new("One", string.Empty, 1) { Hint = "The first" }, new("Two", string.Empty, 2) { Hint = "The second" }];
        System.Windows.Controls.Primitives.Popup popup =
            QuickPick.Make(owner, "Box", "List", _ => rows, _ => { }, at => shown.Add(at is null ? null : Hint.Find(at))).Popup;   // never opened: it would lie on the real screen
        ListBox list = ((StackPanel)((Border)popup.Child).Child).Children.OfType<ListBox>().Single();
        Assert.Equal("The first", shown[^1]);
        list.SelectedIndex = 1;
        Assert.Equal("The second", shown[^1]);
        Assert.Equal("The first", Hint.Find((DependencyObject)list.Items[0]!));   // the row under the mouse
    });

    [Fact]
    public void The_arrow_keys_show_the_hint_of_a_menu_item_and_leaving_the_menu_ends_it() => WpfThread.Run(() =>
    {
        HintPanel panel = new() { RestText = "Ready" };
        MenuItem item = new() { Header = "Wave" };
        Hint.SetText(item, "The waveform");
        panel.FocusOn(item);
        Assert.Equal("The waveform", panel.ShownText);
        panel.FocusOn(new TextBox());
        Assert.Equal("Ready", panel.ShownText);
    });

    [Fact]
    public void An_item_that_is_off_has_its_hint_under_the_mouse() => WpfThread.Run(() =>
    {
        MenuItem on = new() { Header = "On" }, off = new() { Header = "Off", IsEnabled = false };
        Hint.SetText(on, "Works");
        Hint.SetText(off, "Not now");
        ContextMenu menu = new() { Items = { on, off } };
        menu.Measure(new Size(400, 400));
        menu.Arrange(new Rect(menu.DesiredSize));
        UIElement rows = (UIElement)System.Windows.Media.VisualTreeHelper.GetParent(off);   // what WPF names for a mouse over an item that is off
        Point Middle(IInputElement area) => off.TranslatePoint(new Point(off.ActualWidth / 2, off.ActualHeight / 2), (UIElement)area);
        Assert.Equal(string.Empty, Hint.Find(rows));
        Assert.Equal("Not now", Hint.Find(Hint.InMenu(rows, Middle)));
        Assert.Same(on, Hint.InMenu(on, Middle));
    });

    private static IEnumerable<(MenuItem Item, string Place)> All(MenuItem item, string above)
    {
        string place = above + "/" + (item.Header as string ?? item.Name);
        yield return (item, place);
        if (item.Name is "RecentMenu" or "WaveStyleItem" || item.Header is "Slo_w down a block") yield break;   // filled when they open; the menu around them has the hint
        foreach (MenuItem child in item.Items.OfType<MenuItem>())
        {
            foreach ((MenuItem Item, string Place) found in All(child, place)) yield return found;
        }
    }

    // its own, not the one of the menu it is in
    private static string OwnHint(MenuItem item) => Hint.GetText(item) ?? item.ToolTip as string ?? string.Empty;
}
