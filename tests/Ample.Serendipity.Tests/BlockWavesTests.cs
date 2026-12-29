using System.Windows;
using System.Windows.Media;
using Ample.Docs;
using Ample.Language;
using Ample.Storage.Projects;

namespace Ample.Serendipity.Tests;

/// <summary>The waveform on a card without a row for it: where it stands, what it looks like, and that the choice of the project decides.</summary>
[Collection(ManyLinesViewTests.Name)]
public sealed class BlockWavesTests
{
    private const string Song = "composition \"t\" { ample 4 tempo 100 master-seed 1 }\n\nsynth lead at 1 for 2 {\n  wave saw\n}\n";

    private static readonly WavePeaks Peaks = Wave(0.2f);

    private static WavePeaks Wave(float most)
    {
        float[] up = [.. Enumerable.Range(0, 200).Select(i => i is >= 90 and < 110 ? 0 : most * (1 + (i % 7)) / 7)];
        return new WavePeaks([.. up.Select(v => -v)], up, 4);
    }

    private static BlockGraphView Board()
    {
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        BlockGraphView board = new();
        board.Show(BlockGraph.From(Parser.Parse(Song, spec), spec));
        board.SetWaveforms(new Dictionary<string, WavePeaks> { ["lead"] = Peaks });
        board.Measure(new Size(800, 600));
        board.Arrange(new Rect(0, 0, 800, 600));
        return board;
    }

    [Fact]
    public void A_group_shows_the_waveform_of_the_block_its_sound_comes_from() => WpfThread.Run(() =>
    {
        const string Text = Song + "\nreverb room {\n  from lead.audio -> audio\n}\n\nmixer mix {\n  from room.audio -> audio1\n}\n\nlimiter loud {\n  from mix.audio -> audio\n}\n";
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        BlockGraph graph = BlockGroups.Shown(
            BlockGraph.From(Parser.Parse(Text, spec), spec), [new BoardGroup("g1", "Lead", ["lead", "room"]), new BoardGroup("g2", "Master", ["mix", "loud"])], null);
        Assert.Equal(["room"], graph.Nodes.Single(n => n.Name == "g1").Heard);
        Assert.Equal(["loud"], graph.Nodes.Single(n => n.Name == "g2").Heard);   // nothing leaves the master: its last block
        BlockGraphView board = new();
        board.Show(graph);
        board.SetWaveforms(new Dictionary<string, WavePeaks> { ["lead"] = Peaks });
        Assert.Null(board.WaveOnCard("g1"));   // the block that is heard has no sound yet
        board.SetWaveforms(new Dictionary<string, WavePeaks> { ["lead"] = Peaks, ["room"] = Wave(0.5f) });
        Assert.False(board.WaveOnCard("g1")!.Value.Shape.Bounds.IsEmpty);
        Assert.Null(board.WaveOnCard("g2"));
        try
        {
            BlockWaves.Use(ProjectBlockWaves.Row);   // a group has no row for it: its head has it
            Assert.InRange(board.WaveOnCard("g1")!.Value.Shape.Bounds.Bottom, 1, BlockGraph.HeadHeight);
        }
        finally
        {
            BlockWaves.Use(null);
        }
    });

    [Fact]
    public void Sounds_that_play_together_have_one_waveform_on_the_time_of_the_song()
    {
        WavePeaks near = new([-0.5f, -0.1f], [0.5f, 0.1f], 2), far = new([0, 0, 0, -0.9f], [0, 0, 0, 0.9f], 4);
        WavePeaks both = WavePeaks.Together([near, far]);
        Assert.Equal(4, both.Seconds);
        Assert.Equal([0.5f, 0.1f, 0, 0.9f], both.Max);
        Assert.Equal([-0.5f, -0.1f, 0, -0.9f], both.Min);
        Assert.Same(near, WavePeaks.Together([near]));
    }

    [Theory]
    [InlineData(ProjectBlockWaves.Head)]
    [InlineData(ProjectBlockWaves.Bars)]
    [InlineData(ProjectBlockWaves.Hills)]
    [InlineData(ProjectBlockWaves.Leds)]
    public void The_waveform_stays_inside_its_place_and_reaches_up(string choice)
    {
        Rect place = BlockWaves.Area(choice, new Rect(10, 20, BlockGraph.NodeWidth, 90));
        Rect drawn = BlockWaves.Shape(choice, Peaks, place.Size).Bounds;
        Assert.True(drawn.X >= 3 && drawn.Y >= 2 && drawn.Right <= place.Width - 3 && drawn.Bottom <= place.Height - 2, drawn.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.True(drawn.Height > (place.Height * 0.6), "the loudest moment has the full height, also of a soft block: " + drawn);
        Assert.Equal(drawn, BlockWaves.Shape(choice, Wave(0.9f), place.Size).Bounds);
    }

    [Theory]
    [InlineData(ProjectBlockWaves.Head)]
    [InlineData(ProjectBlockWaves.Bars)]
    [InlineData(ProjectBlockWaves.Hills)]
    [InlineData(ProjectBlockWaves.Leds)]
    public void Silence_has_no_waveform(string choice) =>
        Assert.True(BlockWaves.Shape(choice, new WavePeaks(new float[50], new float[50], 1), new Size(220, 60)).Bounds is { IsEmpty: true } or { Height: 0 });

    [Fact]
    public void The_choice_of_the_project_decides_and_a_word_it_does_not_know_is_the_default() => WpfThread.Run(() =>
    {
        try
        {
            BlockWaves.Use("a word of a newer version");
            Assert.Equal(ProjectBlockWaves.Head, BlockWaves.Choice);
            BlockGraphView board = Board();
            Rect head = board.WaveWellRect("lead")!.Value;
            Assert.Equal(BlockGraph.HeadHeight, head.Height);
            BlockWaves.Use(ProjectBlockWaves.Bars);
            Rect body = board.WaveWellRect("lead")!.Value;
            Assert.Equal(head.Bottom, body.Top);
            Assert.NotNull(board.WaveOnCard("lead"));
            board.ShowWaveforms = false;
            Assert.Null(board.WaveOnCard("lead"));
            BlockWaves.Use(ProjectBlockWaves.Row);
            Assert.Equal(body.Bottom + BlockGraph.FooterHeight, board.WaveWellRect("lead")!.Value.Bottom + 6);
        }
        finally
        {
            BlockWaves.Use(null);
        }
    });

    [Theory]
    [InlineData(0x7E, 0xD5, 0x6F)]   // an instrument
    [InlineData(0x4E, 0xC9, 0xB0)]   // an effect
    [InlineData(0xD7, 0xBA, 0x7D)]   // a mixer
    public void The_text_on_a_waveform_that_plays_is_easy_to_read(byte r, byte g, byte b)
    {
        Color card = Color.FromRgb(0x4A, 0x45, 0x52);   // the light part of a card of AMPLE Metal
        double part = BlockGraphView.LitAlpha / 255.0;
        static double Light(double c) => (c /= 255) <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        static double Level(double red, double green, double blue) => (0.2126 * Light(red)) + (0.7152 * Light(green)) + (0.0722 * Light(blue));
        double Mix(byte under, byte over) => (under * (1 - part)) + (over * part);
        double back = Level(Mix(card.R, r), Mix(card.G, g), Mix(card.B, b)), ink = Level(StudioMaterials.LightInk.R, StudioMaterials.LightInk.G, StudioMaterials.LightInk.B);
        Assert.True((ink + 0.05) / (back + 0.05) >= 5, $"{(ink + 0.05) / (back + 0.05):0.00}");   // 4.5 is the least for small text
    }

    [Fact]
    public void A_click_jumps_only_in_the_block_that_plays() => WpfThread.Run(() =>
    {
        BlockGraphView board = Board();
        Rect head = board.WaveWellRect("lead")!.Value;
        Matrix view = board.BoardTransform;
        Point middle = view.Transform(new Point(head.X + (head.Width / 2), head.Y + 15)), under = view.Transform(new Point(head.X + (head.Width / 2), head.Bottom + 15));
        Assert.Null(board.JumpAt("lead", middle));
        board.SetSoloBlock("lead");
        Assert.Equal(0.5, board.JumpAt("lead", middle)!.Value.Part, 6);
        Assert.Null(board.JumpAt("lead", under));   // the waveform is in the head
        Assert.Null(board.JumpAt("other", middle));
    });

    [Fact]
    public void The_play_position_colours_the_waveform_behind_the_name_without_a_new_draw() => WpfThread.Run(() =>
    {
        BlockGraphView board = Board();
        board.SetSoloBlock("lead");
        board.UpdateLayout();
        int draws = 0;
        board.Drawn += () => draws++;
        Rect head = board.WaveWellRect("lead")!.Value;
        byte[] Look(double part)
        {
            board.SoloPart = part;
            System.Windows.Media.Imaging.RenderTargetBitmap picture = new(800, 600, 96, 96, PixelFormats.Pbgra32);
            picture.Render(board);
            Rect at = new MatrixTransform(board.BoardTransform).TransformBounds(new Rect(head.X + (head.Width * 0.75), head.Y + 4, head.Width * 0.1, head.Height - 8));
            Int32Rect area = new((int)at.X, (int)at.Y, (int)at.Width, (int)at.Height);
            byte[] pixels = new byte[area.Width * area.Height * 4];
            picture.CopyPixels(area, pixels, area.Width * 4, 0);
            return pixels;
        }

        byte[] before = Look(0.5);   // three quarters along the name
        Assert.Equal(before, Look(0.2));
        Assert.NotEqual(before, Look(0.95));
        Assert.Equal(0, draws);
        Assert.False(head.IntersectsWith(BlockGraphView.PowerRect(head.TopLeft - new Vector(26, 0))));
    });

    [Fact]
    public void The_play_button_in_the_head_is_clear_of_the_name_and_the_power_light()
    {
        Rect play = BlockGraphView.PlayRect(new GraphNode("a", "synth", 0, 0, 0, true, [], ["audio"], []) { OutputTypes = ["audio"] }, new Point(100, 50));
        Assert.True(play.Left >= 104 && play.Right <= 100 + 30 && play.Top >= 50 && play.Bottom <= 50 + BlockGraph.HeadHeight);
        Assert.False(play.IntersectsWith(BlockGraphView.PowerRect(new Point(100, 50))));
    }
}
