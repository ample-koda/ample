using System.Windows;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The row above the mixer: a double click opens the block that the first click was on, and the hint says what that shows.</summary>
public sealed class SoundPathRowTests
{
    private static readonly SoundStep[] Way =
        [new("cat_n", "midi-clip", 0, []), new("cat", "miauw", 0, ["echo"]), new("stereo_mix", "mixer", 7, []), new("output", "master", 0, [])];

    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip n at 1 for 4 {\n  notes 1:1 C4 1/4\n}\nsynth a at 1 for 4 {\n  from n.notes -> notes\n}\n"
        + "synth b at 1 for 4 {\n  from n.notes -> notes\n}\nmixer side {\n  gains 0 0\n  from a.audio -> audio1\n  from b.audio -> audio2\n}\n"
        + "mixer all {\n  gains 0 0 0\n  from a.audio -> audio1\n  from b.audio -> audio2\n  from side.audio -> audio3\n}\nmaster out {\n  from all.audio -> audio\n}\n";

    private static Point Plate(int index) => new(124 + (index * 112) + 20, 20);

    [Fact]
    public void A_double_click_opens_the_block_of_the_first_click_also_when_the_row_changed_in_between() => WpfThread.Run(() =>
    {
        SoundPathRow row = new();
        row.Show(Way, "cat", GroupColours.None);
        row.Measure(new Size(800, 100));
        row.Arrange(new Rect(0, 0, 800, 100));
        List<string> chosen = [];
        List<(string Name, string? Before)> opened = [];
        row.Chosen += name =>
        {
            chosen.Add(name);
            row.Show([Way[2], Way[3]], name, GroupColours.None);   // as the song does: the way of a mixer starts at the mixer
        };
        row.Opened += (step, before) => opened.Add((step.Name, before));
        row.Click(Plate(2), 1);
        Assert.Empty(opened);
        row.Click(Plate(2), 2);
        Assert.Equal(["stereo_mix"], chosen);
        Assert.Equal([("stereo_mix", "cat")], opened);
        row.Click(Plate(2), 3);
        Assert.Single(opened);
    });

    [Fact]
    public void A_double_click_beside_the_blocks_opens_nothing() => WpfThread.Run(() =>
    {
        SoundPathRow row = new();
        row.Show(Way, "cat", GroupColours.None);
        row.Measure(new Size(800, 100));
        row.Arrange(new Rect(0, 0, 800, 100));
        bool opened = false;
        row.Opened += (_, _) => opened = true;
        row.Click(new Point(20, 20), 1);
        row.Click(new Point(20, 20), 2);
        Assert.False(opened);
    });

    [Fact]
    public void The_hint_says_what_a_block_is_and_what_a_double_click_shows()
    {
        Assert.Equal("cat_n · notes · double-click: piano roll", SoundPathRow.Tip(Way[0], null, "piano roll"));
        Assert.Equal("cat · miauw · also into echo · double-click: instrument", SoundPathRow.Tip(Way[1], "cat_n", "instrument"));
        Assert.Equal("stereo_mix · mixer · 8 inputs · double-click: input of cat", SoundPathRow.Tip(Way[2], "cat", "input of cat"));
        Assert.Equal("stereo_mix · mixer · 7 inputs", SoundPathRow.Tip(Way[2], null, null));
    }

    [Fact]
    public void The_mixer_shows_the_input_of_the_mixer_that_was_asked_for() => WpfThread.Run(() =>
    {
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        MixerView view = new();
        view.Show(Parser.Parse(Song, spec, new ParseOptions()));
        view.ShowStrip("a", "all");
        Assert.Equal(("a", "all"), (view.ChosenStrip, view.ChosenMixer));
        view.ShowStrip("a", "side");
        Assert.Equal(("a", "side"), (view.ChosenStrip, view.ChosenMixer));
    });
}
