using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The menus of the lists that draw their own rows: they are about the row that was clicked.</summary>
public sealed class ListMenuTests
{
    private static Diagnostic Problem(string message, int line) => new("AMP2001", Severity.Warning, line, 1, 4, message, string.Empty, null, null);

    private static TextBlock Says(DependencyObject from, string text)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(from, i);
            if (child is TextBlock block && block.Text == text) return block;
            if (child is not TextBlock && Find(child, text) is { } found) return found;
        }

        throw new InvalidOperationException("no text " + text);
    }

    private static TextBlock? Find(DependencyObject from, string text)
    {
        try { return Says(from, text); } catch (InvalidOperationException) { return null; }
    }

    private static void Laid(FrameworkElement view)
    {
        view.Measure(new Size(700, 400));
        view.Arrange(new Rect(0, 0, 700, 400));
        view.UpdateLayout();
    }

    [Fact]
    public void The_menu_of_the_Error_List_goes_to_the_row_that_was_clicked() => WpfThread.Run(() =>
    {
        ErrorListPanel list = new();
        list.Show([Problem("first", 3), Problem("second", 7), Problem("no line", 0)]);
        Laid(list);
        List<int> lines = [];
        int helped = 0;
        list.GoToRequested += (line, _) => lines.Add(line);
        list.HelpRequested += () => helped++;

        IReadOnlyList<ListMenuLine> menu = list.MenuFor(Says(list, "second"));
        Assert.Equal(["Go to line", "Help for AMP2001", "Copy", "Copy all"], menu.Select(m => m.Text));
        Assert.Equal("second", list.SelectedDiagnostic?.Message);
        menu[0].Run();
        menu[1].Run();
        Assert.Equal((7, 1), (Assert.Single(lines), helped));
        Assert.False(list.MenuFor(Says(list, "no line"))[0].Enabled);
        Assert.Equal("no line", list.SelectedDiagnostic?.Message);
        Assert.Equal(4, list.MenuFor(null).Count);   // the menu key: the chosen row
        Assert.Equal(["Copy all"], list.MenuFor(list).Select(m => m.Text));   // below the rows
    });

    [Fact]
    public async Task The_Outline_asks_for_the_block_and_a_song_that_is_only_read_keeps_its_blocks()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-list-menu-" + Guid.NewGuid().ToString("N"));
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot());
            WpfThread.Run(() =>
            {
                SongDocument song = new(session, Path.Combine(folder, "a.amplet"), "ample 4\nsong \"a\"\n\nsynth lead {\n}\n");
                WpfThread.PumpUntilChecked(song);
                OutlinePanel outline = new();
                Assert.Empty(outline.MenuFor(new("lead", "lead", "synth", "stable", false, 3)));   // no song, no menu
                outline.Show(song);
                List<string> asked = [];
                outline.BlockActionRequested += (path, block, action) => asked.Add($"{Path.GetFileName(path)} {block} {action}");
                IReadOnlyList<ListMenuLine> menu = outline.MenuFor(new("lead", "lead", "synth", "stable", false, 3));
                Assert.All(menu, line => Assert.True(line.Enabled));
                foreach (ListMenuLine line in menu.Where(l => l.Text is "Open" or "Show in the rack" or "Duplicate" or "Delete")) line.Run();
                Assert.Equal(["a.amplet lead open", "a.amplet lead rack", "a.amplet lead duplicate", "a.amplet lead delete"], asked);
                Assert.Equal(["Open"], outline.MenuFor(new("g1", "Drums", "group", "stable", true, 0)).Select(l => l.Text));
                outline.Show(null);
            });
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void A_card_of_the_Templates_is_deleted_only_when_it_is_of_the_project() => WpfThread.Run(() =>
    {
        TemplatesPanel panel = new();
        ProjectTemplate own = new("own", "Own", "", "synth a {\n}\n", [], "templates/own.amplet");
        Assert.Equal(["Add to the song...", "Delete..."], panel.MenuFor(own).Select(m => m.Text));
        Assert.All(panel.MenuFor(own), line => Assert.False(line.Enabled));   // no song is open
        Assert.Equal(["Add to the song..."], panel.MenuFor("a beat").Select(m => m.Text));
    });

    [Fact]
    public void The_Toolbox_offers_a_layer_only_where_there_are_notes_and_folds_its_groups() => WpfThread.Run(() =>
    {
        ToolboxPanel box = new() { LayerOf = type => type == "synth" ? "lead" : null };
        box.Show([new("synth", "Synth", "Instruments", "a"), new("reverb", "Reverb", "Effects", "b")]);
        Laid(box);
        List<string> asked = [];
        box.AddRequested += type => asked.Add("add " + type);
        box.LayerRequested += type => asked.Add("layer " + type);

        IReadOnlyList<ListMenuLine> menu = box.MenuFor(Says(box, "Synth"));
        Assert.Equal(["Add to the song", "Add as a layer of lead", "", "Open all groups", "Close all groups"], menu.Select(m => m.Text));
        menu[0].Run();
        menu[1].Run();
        Assert.Equal(["add synth", "layer synth"], asked);
        Assert.Equal(["Add to the song", "", "Open all groups", "Close all groups"], box.MenuFor(Says(box, "Reverb")).Select(m => m.Text));

        box.MenuFor(null)[^1].Run();
        Laid(box);
        Assert.Null(Find(box, "Reverb"));
        box.MenuFor(null)[^2].Run();
        Laid(box);
        Assert.NotNull(Find(box, "Reverb"));
    });
}
