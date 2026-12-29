using System.IO;
using System.Windows;
using System.Windows.Controls;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Koda looks at a stretch of bars, at levels, at revisions and branches, and at things in other windows.</summary>
public sealed class KodaMoreTests
{
    private static readonly string Web = File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "web", "lib", "koda-context.mjs"));
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static AmpleDocument Song(string head, string rest = "") => Parser.Parse($"composition \"t\" {{ ample 4 {head} master-seed 1 }}\n{rest}", Spec, new ParseOptions());

    private static PlaylistClip Clip(string block, int at, int length) => new(block, 0, at, length, false, string.Empty, false);

    [Fact]
    public void Bars_say_what_is_placed_in_them_and_nothing_outside()
    {
        AmpleDocument song = Song("tempo 100", "\nview {\n  section \"verse\" at 1 for 8\n  section \"drop\" at 9 for 8\n  marker \"hit\" at 9\n}\n");
        PlaylistClip[] clips =
        [
            Clip("before", 1, 4), Clip("into", 1, 5), Clip("in", 6, 1), Clip("after", 9, 4), Clip("in", 7, 1),
            Clip("half", 8, 2) with { Start = 8.5, Span = 1 }, Clip("notes", 5, 4) with { Source = "lead" },
        ];
        KodaItem item = KodaSpan.Of(song, clips, new LoopRange(5, 8));
        Assert.Equal(("arrangement", "bars 5 to 8"), (item.Kind, item.Name));
        Assert.Contains("Placed there: into, in, half, notes (played by lead).", item.Says, StringComparison.Ordinal);
        Assert.Contains("verse (bars 1 to 8)", item.Says, StringComparison.Ordinal);
        Assert.DoesNotContain("drop", item.Says, StringComparison.Ordinal);
        Assert.DoesNotContain("hit", item.Says, StringComparison.Ordinal);
        Assert.Contains("hit at bar 9", KodaSpan.Of(song, clips, new LoopRange(9, 9)).Says, StringComparison.Ordinal);
        Assert.Contains("Nothing is placed there.", KodaSpan.Of(song, clips, new LoopRange(40, 41)).Says, StringComparison.Ordinal);
        Assert.NotEqual(item.Key, KodaItems.Arrangement(5).Key);
    }

    [Theory]
    [InlineData("tempo 100", "100 BPM in 4/4")]
    [InlineData("tempo 92.5 meter 7/8", "92.5 BPM in 7/8")]
    [InlineData("tempo 100 meter 3/4", "100 BPM in 3/4")]
    public void The_tempo_and_the_meter_are_those_of_the_song(string head, string clock) =>
        Assert.Contains(clock, KodaSpan.Of(Song(head), [], new LoopRange(1, 2)).Says, StringComparison.Ordinal);

    [Theory]
    [InlineData(0f, "no signal")]
    [InlineData(float.NaN, "no signal")]
    [InlineData(0.0001f, "no signal")]
    [InlineData(0.5f, "-6.0 dBFS")]
    [InlineData(0.1f, "-20.0 dBFS")]
    [InlineData(1f, "0 dBFS or over (it clips)")]
    public void A_level_is_said_as_measured_and_silence_is_never_a_number(float peak, string words) => Assert.Equal(words, KodaLevels.Say(peak));

    [Fact]
    public void A_meter_says_the_level_of_the_moment_of_the_question() => WpfThread.Run(() =>
    {
        StereoMeter meter = new() { Width = 100, Height = 12 };
        Grid area = new();
        area.Children.Add(meter);
        area.Measure(new Size(100, 12));
        area.Arrange(new Rect(0, 0, 100, 12));
        area.UpdateLayout();
        KodaPick pick = KodaTargets.At(area, new Point(50, 5))!;
        Assert.Contains("no signal", pick.Current.Says, StringComparison.Ordinal);
        meter.Set(0.5f, 0.1f);
        Assert.Contains("left -6.0 dBFS, right -20.0 dBFS", pick.Current.Says, StringComparison.Ordinal);
        Assert.Equal(pick.Item.Key, pick.Current.Key);
    });

    [Fact]
    public void Another_thing_in_the_same_place_is_not_taken_for_the_one_Koda_looks_at() => WpfThread.Run(() =>
    {
        KodaItem now = KodaItems.Block("a", "synth");
        KodaPick pick = new(now, new Border(), () => null) { Now = () => now };
        now = KodaItems.Block("b", "synth");
        Assert.Equal("a", pick.Current.Block);
    });

    [Fact]
    public void A_revision_and_a_branch_are_said_with_the_sentence_of_the_web()
    {
        Assert.Contains("The branch name is not a block of the song. To see what that checkpoint changed use "
            + "ample_revision with id=${subject.id} (add path=<file> for a file's diff);", Web, StringComparison.Ordinal);
        Assert.Equal(
            "The user points at one checkpoint (a saved point) of the project history, AR-12 (id 3fa9c1), message \"Louder bass\", on the branch \"garage\", made 2026-12-28. "
            + "The branch name is not a block of the song. To see what that checkpoint changed use ample_revision with id=3fa9c1 (add path=<file> for a file's diff); "
            + "ample_history is only the list of earlier AI requests.",
            KodaItems.Revision("3fa9c1", "Louder bass", "garage", "AR-12", "2026-12-28").Says);
        Assert.Contains("`The user is looking at the branch ${subject.name}${subject.current ? ' (the one they are on)' : ''}"
            + "${subject.studio ? ' (the main branch)' : ''}. ample_history can tell more about it.`", Web, StringComparison.Ordinal);
        Assert.Equal("The user is looking at the branch studio (the one they are on) (the main branch). ample_history can tell more about it.", KodaItems.Branch("studio", true, true).Says);
        Assert.Equal(("the checkpoint AR-12", "the checkpoint 3fa9c1", "the branch x"),
            (KodaItems.Revision("3fa9c1", "m", "b", "AR-12").Name, KodaItems.Revision("3fa9c1", "m", "b").Name, KodaItems.Branch("x").Name));
    }

    [Fact]
    public void A_thing_in_another_window_names_its_window_has_no_line_and_keeps_its_secret() => WpfThread.Run(() =>
    {
        Window other = new() { Title = "Synth lead", Left = -9000, Top = -9000, Width = 300, Height = 200, ShowActivated = false, ShowInTaskbar = false };
        Window here = new() { Left = -9000, Top = -9000, Width = 300, Height = 200, ShowActivated = false, ShowInTaskbar = false };
        Window? main = Application.Current.MainWindow;
        Application.Current.MainWindow = here;   // the first window of a test run is taken for the main window otherwise
        try
        {
            Button knob = new() { Content = "Detune", Width = 80, Height = 24 };
            PasswordLike(out TextBox secret);
            StackPanel both = new();
            both.Children.Add(knob);
            both.Children.Add(secret);
            other.Content = both;
            Border layer = new();
            here.Content = layer;
            other.Show();
            here.Show();
            KodaPick pick = KodaTargets.From(knob, other, default)!;
            Assert.Contains("\"Detune\" in the window Synth lead", pick.Item.Says, StringComparison.Ordinal);
            Assert.Null(pick.In(layer));
            Assert.True(pick.Lives);
            Assert.DoesNotContain("hunter2", KodaTargets.From(secret, other, default)!.Item.Says, StringComparison.Ordinal);
        }
        finally
        {
            Application.Current.MainWindow = main;
            other.Close();
            here.Close();
        }
    });

    private static void PasswordLike(out TextBox box)
    {
        box = new TextBox { Text = "hunter2", Width = 80, Height = 24 };
        System.Windows.Automation.AutomationProperties.SetName(box, "API key");
    }
}
