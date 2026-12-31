using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ample.Serendipity.Tests;

/// <summary>The zoom of the channel rack, the one scale of its drawings of notes, and the row of the chosen sound.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class SongRackZoomTests : IDisposable
{
    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip c at 1 for 4 {\n  chords Am F C G\n}\n\n"
        + "synth pad at 1 for 4 {\n  from c.notes -> notes\n}\n\nsynth bass at 1 for 4 {\n  from c.notes -> notes\n}\n\n"
        + "mixer mix {\n  from pad.audio -> audio1\n  from bass.audio -> audio2\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    public void Dispose() => (SongRackView.RowHeightChoice, SongRackView.BarsChoice) = (null, null);

    private static byte[] Drawn(SongRackView view)
    {
        view.Measure(new Size(600, 200));
        view.Arrange(new Rect(0, 0, 600, 200));
        view.UpdateLayout();
        RenderTargetBitmap picture = new(600, 200, 96, 96, PixelFormats.Pbgra32);
        picture.Render(view);
        byte[] pixels = new byte[600 * 200 * 4];
        picture.CopyPixels(pixels, 600 * 4, 0);
        return pixels;
    }

    private static int[] NoteColumns(byte[] pixels, int row)
    {
        int from = (int)(row * SongRackView.RowHeight), to = (int)((row + 1) * SongRackView.RowHeight);
        return [.. Enumerable.Range((int)SongRackView.StepsX, 600 - (int)SongRackView.StepsX - 4).Where(x => Enumerable.Range(from, to - from).Any(y =>
        {
            int at = ((y * 600) + x) * 4;
            return pixels[at + 2] > 150 && pixels[at + 2] - pixels[at + 1] > 60;
        }))];
    }

    [Fact]
    public void Koda_looks_at_a_row_of_the_channel_rack() => WpfThread.Run(() =>
    {
        SongRackView view = Rack(new Host());
        _ = Drawn(view);
        KodaPick first = view.KodaAt(new Point(SongRackView.StepsX - 4, SongRackView.RowHeight / 2))!;
        KodaPick second = view.KodaAt(new Point(SongRackView.StepsX - 4, SongRackView.RowHeight * 1.5))!;
        Assert.Contains("short", first.Item.Says, StringComparison.Ordinal);
        Assert.Contains("long", second.Item.Says, StringComparison.Ordinal);
        Assert.Null(view.KodaAt(new Point(20, SongRackView.RowHeight * 3)));   // under the last row
    });

    private static SongRackView Rack(Host host)
    {
        SongRackView view = new(host);
        view.Show([new(RackRowKind.Sound, "short", "short", "synth"), new(RackRowKind.Sound, "long", "long", "synth")], 4, false);
        return view;
    }

    [Fact]
    public void The_middle_button_scrolls_the_rack_with_the_mouse() => WpfThread.Run(() =>
    {
        SongRackView view = new(new Host());
        view.Show([.. Enumerable.Range(0, 30).Select(i => new RackRow(RackRowKind.Sound, "s" + i, "s" + i, "synth"))], 4, false);
        System.Windows.Controls.ScrollViewer scroller = new()
        {
            Content = view,
            HorizontalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto,
            Width = 300,
            Height = 200,
        };
        scroller.Measure(new Size(300, 200));
        scroller.Arrange(new Rect(0, 0, 300, 200));
        scroller.UpdateLayout();
        view.TakeHand(new Point(200, 150));
        view.HandTo(new Point(170, 90));
        scroller.UpdateLayout();
        Assert.Equal((30.0, 60.0), (scroller.HorizontalOffset, scroller.VerticalOffset));
        view.HandTo(new Point(190, 140));   // from where it was taken, not from the last place
        scroller.UpdateLayout();
        Assert.Equal((10.0, 10.0), (scroller.HorizontalOffset, scroller.VerticalOffset));
    });

    [Fact]
    public void The_choice_goes_along_with_a_row_that_is_moved() => WpfThread.Run(() =>
    {
        static RackRow Row(string name, int index) => new(RackRowKind.Voice, "beat", name, "drums") { Index = index, Pattern = "main", Steps = [new RackCell(0, 0, 'x')] };
        SongRackView view = new(new Host());
        view.Show([Row("kick", 0), Row("hat", 1)], 4, false);
        view.Focus(1);
        view.Do("rack-up");
        view.Show([Row("hat", 0), Row("kick", 1)], 4, false);
        Assert.Equal("hat", view.Rows[view.FocusedRow].Name);
        view.Show([Row("kick", 0), Row("hat", 1)], 4, false);   // another change: the place stays
        Assert.Equal("kick", view.Rows[view.FocusedRow].Name);
    });

    [Fact]
    public void A_step_is_shown_before_the_song_is_read_again_and_only_in_its_own_row() => WpfThread.Run(() =>
    {
        static RackRow Row(string name, int index) =>
            new(RackRowKind.Voice, "beat", name, "drums") { Index = index, Pattern = "main", Steps = [.. "x...".Select((c, i) => new RackCell(0, i, c))] };
        static string Steps(RackRow row) => string.Concat(row.Steps!.Select(c => c.Value));
        SongRackView view = new(new Host());
        view.Show([Row("kick", 0), Row("hat", 1)], 4, false);
        view.Put(view.Rows[0], [view.Rows[0].Steps![2]], 'x');
        Assert.Equal(["x.x.", "x..."], view.Rows.Select(Steps));
        view.Put(view.Rows[0], [view.Rows[0].Steps![0]], '.');   // a second click counts from what is shown
        Assert.Equal(["..x.", "x..."], view.Rows.Select(Steps));
    });

    [Fact]
    public void A_bar_is_as_wide_in_a_short_part_as_in_a_long_one() => WpfThread.Run(() =>
    {
        using InTheme metal = new(StudioTheme.Metal);
        SongRackView view = Rack(new Host());
        byte[] first = Drawn(view);
        int[] brief = NoteColumns(first, 0), lengthy = NoteColumns(first, 1);
        Assert.NotEmpty(brief);
        Assert.Equal(brief, lengthy);
        view.ZoomBars(1);
        int[] wider = NoteColumns(Drawn(view), 1);
        Assert.InRange(wider.Length, (brief.Length * 2) - 3, (brief.Length * 2) + 3);
    });

    [Fact]
    public void The_zoom_stays_between_its_ends_and_tells_a_change_only() => WpfThread.Run(() =>
    {
        using InTheme metal = new(StudioTheme.Metal);
        SongRackView view = Rack(new Host());
        int told = 0;
        void Count() => told++;
        SongRackView.ZoomChosen += Count;
        try
        {
            view.ZoomRows(-3);
            Assert.Equal((StudioSizes.RackRow, 0), (SongRackView.RowHeight, told));
            view.ZoomRows(2);
            Assert.Equal(36, SongRackView.RowHeight);
            view.ZoomRows(50);
            Assert.Equal((SongRackView.MostRow, 2), (SongRackView.RowHeight, told));
            Assert.Equal(StudioSizes.RackBars, SongRackView.BarsShown);
            view.ZoomBars(0.5);
            Assert.Equal((StudioSizes.RackBars, 2), (SongRackView.BarsShown, told));
            view.ZoomBars(0.5);   // a touchpad: two halves are one step
            Assert.Equal((2, 3), (SongRackView.BarsShown, told));
            view.ZoomBars(9);
            Assert.Equal(1, SongRackView.BarsShown);
            view.ZoomBars(-40);
            Assert.Equal(SongRackView.MostBars, SongRackView.BarsShown);
        }
        finally
        {
            SongRackView.ZoomChosen -= Count;
        }
    });

    [Fact]
    public void The_chosen_sound_looks_different_from_the_others() => WpfThread.Run(() =>
    {
        using InTheme metal = new(StudioTheme.Metal);
        byte[] none = Drawn(Rack(new Host())), one = Drawn(Rack(new Host { Pick = "long" }));
        int row = (int)SongRackView.RowHeight * 600 * 4;
        Assert.Equal(none[..row], one[..row]);
        Assert.NotEqual(none[row..(2 * row)], one[row..(2 * row)]);
    });

    [Fact]
    public async Task A_sound_or_its_clip_that_is_chosen_in_the_song_is_chosen_in_the_rack()
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-rackzoom-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(project, "t.amplet"), Song);
                Window window = new() { Width = 900, Height = 600, Content = doc, ShowActivated = false };
                window.Show();
                try
                {
                    WpfThread.PumpUntilChecked(doc);
                    SongDocument.SongRackPanel rack = new(doc);
                    rack.Draw();
                    string[] Chosen() => [.. rack.View.Rows.Where(rack.Chosen).Select(r => r.Block)];
                    doc.SelectBlock("bass");
                    Assert.Equal(["bass"], Chosen());
                    doc.SelectBlock("out");
                    Assert.Empty(Chosen());
                }
                finally
                {
                    window.Close();
                }
            });
        }
        finally
        {
            try { Directory.Delete(project, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Steps_that_come_after_the_view_has_its_width_fill_it_too() => WpfThread.Run(() =>
    {
        using InTheme _ = new(StudioTheme.Metal);
        RackRow row = new(RackRowKind.Voice, "beat", "kick", "drums") { Steps = [.. Enumerable.Range(0, 16).Select(i => new RackCell(0, i, '.'))], Width = 16 };
        double Step(bool rowsFirst)
        {
            SongRackView view = new(null!);
            Window window = new() { Width = 900, Height = 300, Content = new System.Windows.Controls.ScrollViewer { Content = view }, ShowActivated = false };
            if (rowsFirst) view.Show([row], 4, false);
            window.Show();
            window.UpdateLayout();
            if (!rowsFirst) view.Show([row], 4, false);
            double step = view.StepLeft(row, 1) - view.StepLeft(row, 0);
            window.Close();
            return step;
        }

        Assert.Equal(Step(rowsFirst: true), Step(rowsFirst: false), 3);
    });

    [Fact]
    public void Find_keeps_an_instrument_whole()
    {
        RackRow[] rows =
        [
            new(RackRowKind.Group, string.Empty, "Drums", string.Empty),
            new(RackRowKind.Block, "beat", "beat", "drums"),
            new(RackRowKind.Voice, "beat", "kick", "drums"),
            new(RackRowKind.Notes, "bass", "bass", "synth") { Clip = "low-notes" },
        ];
        Assert.Equal(["beat", "kick"], SongRackView.Found(rows, "KIC").Select(r => r.Name));
        Assert.Equal(["bass"], SongRackView.Found(rows, "low").Select(r => r.Name));
        Assert.Empty(SongRackView.Found(rows, "drums"));
        Assert.Same(rows, SongRackView.Found(rows, string.Empty));
    }

    [Fact]
    public void The_strength_of_a_step_is_its_height_and_an_empty_step_stays_empty()
    {
        double height = SongRackView.RowHeight;
        Assert.Equal(9, SongRackView.StrengthAt(100, 100));
        Assert.Equal(1, SongRackView.StrengthAt(100 + height, 100));
        Assert.Equal(5, SongRackView.StrengthAt(100 + (height / 2), 100));
        DrumVoice[] voices = [new("kick", "x...X...", 8)];
        Assert.Equal("3...9...", ChannelRackSong.WithStrengths(voices, 0, [(0, 3), (1, 5), (4, 9), (40, 2)], 8)[0].Steps);
        Assert.Equal("x...X...", ChannelRackSong.WithStrengths(voices, 1, [(0, 3)], 8)[0].Steps);
    }

    [Fact]
    public void A_zoom_from_a_damaged_settings_file_is_put_aside()
    {
        PanelLayout layout = new() { RackRowHeight = double.NaN, RackBars = 0 };
        layout.Normalize(0, 0, 1920, 1080);
        Assert.Equal((null, null), (layout.RackRowHeight, layout.RackBars));
        layout = new() { RackRowHeight = 40, RackBars = 8 };
        layout.Normalize(0, 0, 1920, 1080);
        Assert.Equal((40.0, 8), (layout.RackRowHeight, layout.RackBars));
    }

    private sealed class Host : ISongRackHost
    {
        public string? Pick { get; init; }

        public NoteArt? ArtOf(RackRow row) => new(4, row.Block == "short" ? 2 : 8, [new NoteMark(1, 1, 0.5)]);

        public bool Chosen(RackRow row) => row.Block == Pick;

        public string NotesOf(RackRow row) => string.Empty;

        public string About(RackRow row) => string.Empty;

        public bool Heard(RackRow row) => true;

        public int Swing(RackRow row) => 0;

        public (double? Level, int? Pan) Strip(RackRow row) => (0, 0);

        public (string? Why, string Said) DropSays(string path, RackRow? row) => (null, string.Empty);

        public void SetSteps(RackRow row, IReadOnlyList<RackCell> cells, char value, bool painted) => throw new NotSupportedException();

        public void Light(RackRow row, bool solo) => throw new NotSupportedException();

        public void SetStrip(RackRow row, bool pan, double value) => throw new NotSupportedException();

        public void ResetStrip(RackRow row, bool pan) => throw new NotSupportedException();

        public void MoveStrip(RackRow row, int to) => throw new NotSupportedException();

        public void Connect(RackRow row) => throw new NotSupportedException();

        public void Open(RackRow row, bool notes) => throw new NotSupportedException();

        public void FillMenu(RackRow row, System.Windows.Controls.ContextMenu menu) => throw new NotSupportedException();

        public void Rename(RackRow row) => throw new NotSupportedException();

        public void Remove(RackRow row) => throw new NotSupportedException();

        public void Duplicate(RackRow row) => throw new NotSupportedException();

        public void Head(RackRow row, RackHead part, UIElement at) => throw new NotSupportedException();

        public void SetOwnSwing(RackRow row, int? percent) => throw new NotSupportedException();

        public void DropSound(string path, RackRow? row) => throw new NotSupportedException();
    }
}
