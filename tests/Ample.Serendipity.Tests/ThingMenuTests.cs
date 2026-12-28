using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Ample.Serendipity.Tests;

/// <summary>The right-click menus: one order, submenus, rows of icon buttons, the colour, the help of every item, the search and the keys.</summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class ThingMenuTests
{
    private const string Song = "composition \"n\" { ample 4  tempo 120  master-seed 1 }\n\n"
        + "drums beat at 1 for 4 {\n  pattern kick:x...x...x...x... snare:....x.......x... hat:x.x.x.x.x.x.x.x.\n}\n\n"
        + "midi-clip tune at 1 for 4 {\n  notes C4:1/4 E4:1/4\n}\n\nsynth lead {\n  from tune.notes -> notes\n}\n\n"
        + "compressor squash {\n  from lead.audio -> audio\n}\n\n"
        + "mixer console {\n  inputs 4\n  from beat.audio -> audio1\n  from squash.audio -> audio2\n}\n\nmaster out {\n  from console.audio -> audio\n}\n";

    private static MenuItem Item(string name, List<string>? did = null, bool enabled = true)
    {
        MenuItem item = new() { Header = name, IsEnabled = enabled };
        item.Click += (_, _) => did?.Add(name);
        return item;
    }

    private static ContextMenu Menu(params object[] items)
    {
        ContextMenu menu = new();
        foreach (object item in items) menu.Items.Add(item);
        return menu;
    }

    private static string[] Rows(ItemsControl menu) =>
        [.. menu.Items.Cast<object>().Select(i => i switch
        {
            MenuSearch => "(find)",
            Separator => "-",
            MenuIconRow row => $"{row.Label}: {string.Join(' ', row.Buttons.Select(b => b.Says))}".TrimStart(':', ' '),
            MenuItem { Items.Count: > 0 } sub => $"{ThingMenu.NameOf(sub)} > {string.Join(", ", Rows(sub))}",
            MenuItem item => ThingMenu.NameOf(item),
            _ => "?",
        })];

    private static async Task WithSong(Action<SongDocument> body)
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-thing-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(project, "t.amplet"), Song);
                try
                {
                    WpfThread.PumpUntilChecked(doc);
                    body(doc);
                }
                finally
                {
                    doc.Close();
                }
            });
        }
        finally
        {
            try { Directory.Delete(project, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void The_plan_gives_the_order_the_names_the_submenus_and_the_buttons() => WpfThread.Run(() =>
    {
        List<string> did = [];
        ContextMenu menu = Menu(
            Item("Delete", did), Item("Hear it (Ctrl+click)", did), Item("Duplicate", did), Item("Show in the text", did), Item("Rename... (F2)", did), Item("Open", did), Item("Something new", did));
        ThingMenu.Arrange(menu, "rack-row");
        Assert.Equal(["Open", "Play on its own Duplicate", "-", "Rename…", "-", "Show in Source", "Something new", "-", "Delete"], Rows(menu));
        MenuItem rename = menu.Items.OfType<MenuItem>().First(i => ThingMenu.NameOf(i) == "Rename…");
        Assert.Equal("F2", rename.InputGestureText);
        Assert.Equal(["Something new"], ThingMenu.Unplanned(menu));
        MenuIconRow row = Assert.Single(menu.Items.OfType<MenuIconRow>());
        Assert.Equal("Ctrl+click", System.Windows.Automation.AutomationProperties.GetAcceleratorKey(row.Buttons[0]));
        row.Press(row.Buttons[1]);
        WpfThread.PumpUntil(() => did.Count > 0, 0, 5_000);
        Assert.Equal(["Duplicate"], did);
    });

    [Fact]
    public void One_button_alone_is_an_item_and_a_submenu_never_has_one_row() => WpfThread.Run(() =>
    {
        ContextMenu menu = Menu(Item("Open"), Item("Duplicate"), Item("Rack"), Item("Show in the text"));
        ThingMenu.Arrange(menu, "rack-row");
        Assert.Equal(["Open", "Duplicate", "-", "Show in Source", "Rack"], Rows(menu));   // Rack is no view of this plan: it is not lost
    });

    [Fact]
    public void A_menu_that_stays_gives_the_view_its_own_items_back() => WpfThread.Run(() =>
    {
        MenuItem sub = Item("Fill steps");
        sub.Items.Add(Item("Every 2 steps"));
        sub.Items.Add(Item("None"));
        ContextMenu menu = Menu(Item("Rename... (F2)"), sub, Item("Open"));
        string[] before = Rows(menu);
        ThingMenu.Arrange(menu, "rack-row");
        Assert.Contains("Fill steps: Every 2 steps No steps", Rows(menu));
        ThingMenu.Arrange(menu, "rack-row");   // again: the same, nothing twice
        Assert.Equal(["Open", "Rename…", "-", "Fill steps: Every 2 steps No steps"], Rows(menu).Where((r, i) => r != "-" || i > 1));
        ThingMenu.PutBack(menu);
        Assert.Equal(before, Rows(menu));
    });

    [Fact]
    public void A_long_menu_has_a_field_that_finds_what_is_in_the_submenus_too() => WpfThread.Run(() =>
    {
        string[] short8 = ["Open", "Duplicate", "Rename…", "Piano roll", "Replace the sound…", "Show in the text", "Help for synth", "Delete"];
        ContextMenu eight = Menu([.. short8.Select(n => (object)Item(n))]);
        ThingMenu.Arrange(eight, "rack-row");
        Assert.Null(ThingMenu.SearchOf(eight));

        List<string> did = [];
        ContextMenu nine = Menu([.. short8.Append("Board").Select(n => (object)Item(n, did)), new MenuColourItem(Colors.Red, true, c => did.Add(c ?? "none"))]);
        ThingMenu.Arrange(nine, "rack-row");
        MenuSearch search = ThingMenu.SearchOf(nine)!;
        string[] whole = Rows(nine);
        search.Text = "show";
        Assert.Equal(["Source", "Board"], [.. nine.Items.OfType<MenuItem>().Where(i => i.Visibility == Visibility.Visible).Select(ThingMenu.NameOf)]);
        search.Text = "color";
        Assert.Equal(["Colour…", "Reset colour"], [.. nine.Items.OfType<MenuItem>().Where(i => i.Visibility == Visibility.Visible).Select(ThingMenu.NameOf)]);
        nine.Items.OfType<MenuItem>().Last().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(["none"], did);
        search.Text = "zzz";
        Assert.Equal("No action found", ThingMenu.NameOf(nine.Items.OfType<MenuItem>().Single(i => i.Visibility == Visibility.Visible)));
        search.Text = string.Empty;
        Assert.Equal(whole, Rows(nine));
        Assert.All(nine.Items.OfType<Control>(), i => Assert.Equal(Visibility.Visible, i.Visibility));
    });

    [Fact]
    public void A_colour_goes_back_only_when_the_thing_has_one_of_its_own() => WpfThread.Run(() =>
    {
        Assert.False(new MenuColourItem(null, false, _ => { }).Row().Buttons[1].Source.IsEnabled);
        Assert.True(new MenuColourItem(Colors.Red, true, _ => { }).Row().Buttons[1].Source.IsEnabled);
        Assert.False(new MenuColourItem(Colors.Red, true, _ => { }) { IsEnabled = false }.Row().Buttons[1].Source.IsEnabled);
    });

    [Fact]
    public void Left_and_right_go_along_the_buttons_that_are_on() => WpfThread.Run(() =>
    {
        ContextMenu menu = Menu(Item("Open"), Item("Hear it"), Item("Mute", enabled: false), Item("Duplicate"));
        ThingMenu.Arrange(menu, "rack-row");
        MenuIconRow row = menu.Items.OfType<MenuIconRow>().Single();
        row.Go(1);
        Assert.Equal("Play on its own", row.Chosen!.Says);
        row.Go(1);
        Assert.Equal("Duplicate", row.Chosen!.Says);
        Assert.Contains("Duplicate", Hint.GetText(row), StringComparison.Ordinal);
        row.Go(1);
        Assert.Equal("Play on its own", row.Chosen!.Says);
    });

    [Fact]
    public void Every_name_in_the_plans_has_a_help_line()
    {
        List<string> without = [];
        void Look(IEnumerable<PlanLine> lines)
        {
            foreach (PlanLine line in lines)
            {
                if (line.Kind is PlanKind.Item or PlanKind.Submenu && MenuPlan.HintOf(line.To.Replace("*", "x", StringComparison.Ordinal)) is null) without.Add(line.To);
                if (line.Alone is { } alone && MenuPlan.HintOf(alone.Replace("*", "x", StringComparison.Ordinal)) is null) without.Add(alone);
                if (line.Inside is { } inside) Look(inside);
            }
        }

        foreach (IReadOnlyList<PlanLine> plan in MenuPlan.All.Values) Look(plan);
        Assert.True(without.Count == 0, string.Join('\n', without.Distinct()));
    }

    [Fact]
    public void Every_icon_of_the_plans_is_drawn() => WpfThread.Run(() =>
        Assert.All(MenuPlan.All.Values.SelectMany(p => p).Where(l => l.Kind == PlanKind.Icons).SelectMany(l => l.Inside!), b =>
            Assert.True(b.Icon is { } icon && (icon.StartsWith('"') || MenuIcons.Named(icon) is not null), b.To)));

    [Theory]
    [InlineData("beat", "rack-row")]
    [InlineData("kick", "rack-row")]
    [InlineData("lead", "rack-row")]
    public Task Every_item_of_a_row_of_the_rack_has_a_place(string name, string plan) => WithSong(doc =>
    {
        SongDocument.SongRackPanel rack = new(doc);
        rack.Draw();
        ContextMenu menu = new();
        rack.FillMenu(rack.View.Rows.First(r => r.Name == name), menu);
        Check(menu, plan);
        Assert.Equal("Delete", Rows(menu)[^1]);
        Assert.Contains("Colour: Colour… Reset colour", Rows(menu));
    });

    [Theory]
    [InlineData("beat")]
    [InlineData("lead")]
    [InlineData("squash")]
    [InlineData("tune")]
    public Task Every_item_of_a_card_of_the_board_has_a_place(string name) => WithSong(doc =>
    {
        Assert.NotNull(doc.ShownBoard);
        ContextMenu menu = doc.Board.MenuOf(name)!;
        Check(menu, "board-block");
        Assert.Equal(["Delete", "Delete and disconnect"], Rows(menu)[^2..]);
    });

    private static void Check(ContextMenu menu, string plan)
    {
        int before = ThingMenu.Actions(menu).Count();
        ThingMenu.Arrange(menu, plan);
        Assert.Empty(ThingMenu.Unplanned(menu));
        IReadOnlyList<MenuAction> all = [.. ThingMenu.Actions(menu)];
        Assert.True(all.Count >= before, "an action is lost");
        Assert.Empty(menu.Items.OfType<MenuItem>().Where(i => i.Items.Count == 1).Select(ThingMenu.NameOf));
        // the choices of a list of blocks, sounds or strips say what they are; every other action has a line of help
        Assert.Empty(all.Where(a => a.Hint.Length == 0 && a.Inside is not ("Add a layer" or "Add a sound" or "Mixer strip" or "Add effect")).Select(a => $"{a.Inside}/{a.Name}"));
    }

    [Fact]
    public void Typing_choosing_and_closing_with_the_keys() => WpfThread.Run(() =>
    {
        List<string> did = [];
        TextBox field = new();
        Window window = new() { Content = field, Left = -9000, Top = -9000, Width = 300, Height = 200, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        window.Show();
        try
        {
            string[] names = ["Open", "Piano roll", "Rename…", "Replace the sound…", "Show in the text", "Board", "Playlist", "Mixer", "Help for synth", "Delete"];
            ContextMenu menu = Menu([.. names.Select(n => (object)Item(n, did))]);
            menu.PlacementTarget = window;
            menu.Placement = PlacementMode.Absolute;
            (menu.HorizontalOffset, menu.VerticalOffset) = (-9000, -9000);
            ThingMenu.Arrange(menu, "rack-row");
            MenuItem[] on = [.. menu.Items.OfType<MenuItem>()];
            Assert.Equal("Open", ThingMenu.NameOf(ThingMenu.FirstOf(menu)!));
            ThingMenu.Type(menu, "m");
            ThingMenu.Type(menu, "i");
            Assert.Equal("mi", ThingMenu.SearchOf(menu)!.Text);
            Assert.Equal("Mixer", ThingMenu.NameOf(ThingMenu.FirstOf(menu)!));
            ThingMenu.Back(menu, all: true);
            Assert.Equal("Open", ThingMenu.NameOf(ThingMenu.FirstOf(menu)!));
            Assert.Equal(on, menu.Items.OfType<MenuItem>());
        }
        finally
        {
            window.Close();
        }
    });
}
