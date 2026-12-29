namespace Ample.Serendipity.Tests;

/// <summary>The command palette (U1) and the shortcut overview (U2): what they list, how they search, and the text they print.</summary>
public sealed class CommandPaletteTests
{
    private static readonly object Item = new();

    [Theory]
    [InlineData("_Save", "Save")]
    [InlineData("Save _all", "Save all")]
    [InlineData("Co_ntrols of the chosen block", "Controls of the chosen block")]
    [InlineData("a__b", "a_b")]
    [InlineData("Command _palette…", "Command palette…")]
    [InlineData(null, "")]
    public void Menu_headers_lose_their_access_keys(string? header, string plain) => Assert.Equal(plain, CommandPalette.Plain(header));

    [Fact]
    public void A_command_with_a_menu_item_shows_once_and_view_commands_are_left_out()
    {
        (PaletteEntry, string?)[] menu =
        [
            (new PaletteEntry("Save", "File", "Ctrl+S", Item), "save"),
            (new PaletteEntry("Exit", "File", "Alt+F4", Item), null),
        ];
        IReadOnlyList<PaletteEntry> entries = CommandPalette.Entries(menu, id => KeyMap.DefaultFor(KeyMap.ProfileVisualStudio, id));
        Assert.Single(entries, e => e.Title == "Save");
        Assert.Contains(entries, e => e.Target is "go-definition" && e.Keys == "F12");   // an editor command without a menu item comes from the key map
        Assert.DoesNotContain(entries, e => e.Target is "roll-copy" or "board-copy");   // they run from their own view
        Assert.Equal("File > Save", entries[0].FullTitle);
    }

    [Fact]
    public void A_command_whose_menu_item_is_off_is_not_offered_as_a_key() =>
        Assert.DoesNotContain(CommandPalette.Entries([], _ => string.Empty, ["go-definition"]), e => e.Target is "go-definition");

    [Fact]
    public void Typing_finds_a_command_by_a_few_letters_and_by_its_group()
    {
        PaletteEntry[] entries =
        [
            new("Save a copy…", "File", string.Empty, Item),
            new("Save", "File", "Ctrl+S", Item),
            new("Project", "View > Panels", "Ctrl+Alt+L", Item),
            new("Settings…", "Options", "Ctrl+,", Item),
        ];
        Assert.Equal("Save", CommandPalette.Rank(entries, "save")[0].Title);
        Assert.Equal("Project", CommandPalette.Rank(entries, "proj")[0].Title);
        Assert.Equal(["Project"], CommandPalette.Rank(entries, "view proj").Select(e => e.Title));
        // the old name still finds it
        Assert.Equal("Project", CommandPalette.Rank(entries, "solex")[0].Title);
        Assert.Equal(["Project"], CommandPalette.Rank(entries, "view sol").Select(e => e.Title));
        Assert.Equal("Project", CommandPalette.Rank(entries, "solution explorer")[0].Title);
        Assert.Empty(CommandPalette.Rank(entries, "zzz"));
        Assert.Equal(4, CommandPalette.Rank(entries, " ").Count);
    }

    [Fact]
    public void The_overview_lists_the_active_profile_with_the_own_keys_on_top()
    {
        Dictionary<string, string> own = new(StringComparer.Ordinal) { ["save"] = "Ctrl+Alt+S", ["build"] = string.Empty };
        IReadOnlyList<ShortcutLine> fl = ShortcutSheet.Lines(own, KeyMap.ProfileFlStudio);
        Assert.Contains(fl, l => l.Keys == "F5" && l.Title.StartsWith("Show the playlist", StringComparison.Ordinal));
        Assert.Contains(fl, l => l.Keys == "Ctrl+Alt+S" && l.Own);
        Assert.DoesNotContain(fl, l => l.Title == "Build");   // the person took its keys away
        IReadOnlyList<ShortcutLine> vs = ShortcutSheet.Lines(null, KeyMap.ProfileVisualStudio);
        Assert.Contains(vs, l => l.Keys == "F5" && l.Title.StartsWith("Build and play", StringComparison.Ordinal) && !l.Own);
        Assert.Contains(vs, l => l.Keys == "Ctrl+C" && l.Where == "Piano roll");
        Assert.Contains(vs, l => l.Keys == "F12" && l.Where == "Code editor");
        Assert.Contains(vs, l => l.Keys == "Ctrl+Shift+P");
    }

    [Fact]
    public void The_overview_filters_on_every_word_and_prints_as_columns()
    {
        IReadOnlyList<ShortcutLine> lines = ShortcutSheet.Lines(null, KeyMap.ProfileVisualStudio);
        IReadOnlyList<ShortcutLine> roll = ShortcutSheet.Filter(lines, "piano ctrl+v");
        Assert.NotEmpty(roll);
        Assert.All(roll, l => Assert.Equal("Piano roll", l.Where));
        string text = ShortcutSheet.Text([new ShortcutLine("Save", "Ctrl+S", "Everywhere", true), new ShortcutLine("Rename", "F2", "Code editor", false)], "Visual Studio");
        string[] rows = text.Split('\n');
        Assert.Equal("AMPLE Studio keyboard shortcuts (Visual Studio)", rows[0]);
        Assert.Equal("Ctrl+S  Everywhere   Save (own keys)", rows[3]);
        Assert.Equal("F2      Code editor  Rename", rows[4]);
        Assert.DoesNotContain('\r', text);
    }
}
