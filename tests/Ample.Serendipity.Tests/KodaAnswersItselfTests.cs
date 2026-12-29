using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>What Koda says without a model: what a thing does, what it is now and what it belongs to, never only its name again; and what it can be pointed at in the arrangement.</summary>
public sealed class KodaAnswersItselfTests
{
    private const string Text = """
        composition "t" { ample 4 tempo 100 master-seed 1 }

        midi-clip riff at 1 for 8 {
          notes "C4:1/4 E4:1/4 G4:1/4 C5:1/4"
        }

        synth lead {
          from riff.midi -> midi
        }

        reverb room {
          from lead.audio -> audio
          mix 25
        }

        drums groove at 1 for 8 {
          pattern "kick:x...x...x...x..."
          swing 8
        }

        mixer blend {
          from room.audio -> audio1
          from groove.audio -> audio2
        }
        """;

    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private static readonly AmpleDocument Song = Parser.Parse(Text, Spec, new ParseOptions { RequireProjectLine = false });

    private static KodaLocalAnswer? Say(KodaItem item) => KodaExplain.Local(KodaSubject.Of("a.amplet", [item], pointed: true), Song, Spec);

    [Fact]
    public void A_knob_tells_what_it_does_its_value_its_range_and_its_block()
    {
        KodaLocalAnswer steps = Say(KodaItems.Field("groove", string.Empty, "steps", "16"))!;
        Assert.StartsWith("Steps in a bar (1 to 64).", steps.Text, StringComparison.Ordinal);
        Assert.Contains("It is 16 now. It goes from 1 to 64.", steps.Text, StringComparison.Ordinal);
        Assert.Contains("groove is a", steps.More, StringComparison.Ordinal);
        Assert.Contains("The usual value is 0.", Say(KodaItems.Field("groove", "drums", "swing", "8 %"))!.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_option_of_a_section_tells_its_documentation()
    {
        (TemplateSpec type, SectionSpec section, SectionOption option) = Spec.Templates.Values.Where(t => t.Id == "synth")
            .SelectMany(t => t.Sections.SelectMany(s => (s.Options ?? []).Where(o => o.Doc.Length > 0 && !t.ParameterSpecs.ContainsKey(o.Name)).Select(o => (t, s, o)))).First();
        Assert.StartsWith(option.Doc, Say(KodaItems.Field("lead", type.Id, $"{section.Kind}1.{option.Name}", string.Empty))!.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_button_tells_its_tip_and_a_value_alone_is_no_answer()
    {
        KodaLocalAnswer copy = Say(KodaItems.Part("the Properties panel", "Duplicate pattern", "A copy of the pattern that is shown"))!;
        Assert.Equal("A copy of the pattern that is shown", copy.Text);
        Assert.Null(Say(KodaItems.Part("the Properties panel", "Something", value: "3")));
        Assert.Null(Say(KodaItems.Part("the Properties panel", "Something")));
    }

    [Theory]
    [InlineData("strip")]
    [InlineData("port")]
    [InlineData("wire")]
    [InlineData("clip")]
    [InlineData("lane")]
    public void Everything_says_more_than_its_name(string what)
    {
        KodaItem item = what switch
        {
            "strip" => KodaItems.Part("the mixer", "the strip room", "One input of the mixer.", "gain -3 dB", block: "blend"),
            "port" => KodaItems.Port("room", output: true, "audio", "audio"),
            "wire" => KodaItems.Wire("lead", "audio", "room", "audio"),
            "clip" => KodaItems.Bar("riff", 1, 8),
            _ => KodaItems.Lane("room", ["riff", "lead", "room"], "riff bars 1 to 8", "blend", "lead"),
        };
        KodaLocalAnswer answer = Say(item)!;
        Assert.True(answer.Text.Length > item.Name.Length, answer.Text);
        Assert.NotEqual(answer.Title, answer.Text, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(" is a", answer.More, StringComparison.Ordinal);
    }

    [Fact]
    public void A_control_that_writes_a_field_is_that_field_for_Koda() => WpfThread.Run(() =>
    {
        KnobControl knob = new() { Width = 60, Height = 60, ToolTip = "steps: 1 to 64" };
        KnobLearnAttach(knob);
        Border around = new() { Child = knob };
        KodaPick pick = KodaTargets.From(knob, around, default)!;
        Assert.Equal(("field", "groove", "steps", "16"), (pick.Item.Kind, pick.Item.Block, pick.Item.Field, pick.Item.Value));
    });

    private static void KnobLearnAttach(KnobControl knob) =>
        KnobLearn.Attach(knob, new LearnTarget("groove", "steps"), new LearnValue(() => 0.2, _ => { }, () => { }) { Text = () => "16" });

    [Fact]
    public void The_bubble_shows_the_answer_also_after_a_cleared_question_and_no_title_that_repeats_the_chip() => WpfThread.Run(() =>
    {
        KodaLayer layer = new() { ReducedMotion = () => true, Knowledge = () => (Song, Spec) };
        Grid area = new() { Width = 700, Height = 720, Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x24)) };
        area.Children.Add(layer);
        layer.SetShown(true);
        KodaSubject subject = KodaSubject.Of("a.amplet", [KodaItems.Field("groove", "drums", "steps", "16")], pointed: true);
        layer.ExplainForPicture(subject);
        Lay(area);
        string first = layer.AnswerShown;
        layer.HideAnswerForTest();
        layer.ExplainForPicture(subject);
        Lay(area);
        Assert.Equal((first, true, string.Empty), (layer.AnswerShown, layer.AnswerVisible, layer.TitleShown));
        Picture(area, "koda-steps.png");
        layer.ShowForPicture(
            subject,
            "All in `stereo_mix`, a limiter at **-2 dB**. Agjpqy ÉÅ\n\n"
            + "- a *soft* item that is long enough to go on over the next line of the bubble\n- two\n\n```\ngain -3 dB\n```",
            KodaEmotion.Happy);
        Lay(area);
        Picture(area, "koda-markdown.png");
    });

    [Fact]
    public void A_lane_a_clip_and_the_ruler_can_be_pointed_at() => WpfThread.Run(() =>
    {
        PlaylistView view = new() { Width = 900, Height = 400 };
        view.Show(Song, Spec, []);
        view.Measure(new Size(900, 400));
        view.Arrange(new Rect(0, 0, 900, 400));
        view.UpdateLayout();
        view.Derive();
        List<KodaItem> names = [], bars = [];
        for (double y = 4; y < 400; y += 6)
        {
            if (view.KodaAt(new Point(60, y)) is { } name)
            {
                names.Add(name.Item);
                Assert.True(name.Bounds() is { Width: > 40 and < 500 }, name.Item.Name);   // its name: the line of Koda ends there
            }

            if (view.KodaAt(new Point(260, y)) is { } bar) bars.Add(bar.Item);
        }

        string said = string.Join("\n", names.Select(n => n.Says).Distinct());
        Assert.True(said.Contains("lead → room → blend", StringComparison.Ordinal), said);
        KodaItem lane = names.First(n => n.Says.Contains("lead → room → blend", StringComparison.Ordinal));
        Assert.StartsWith("the lane ", lane.Name, StringComparison.Ordinal);
        Assert.Contains("lead bars 1 to 8", lane.Says, StringComparison.Ordinal);
        Assert.Contains(bars, b => b.Key == "bar lead|1|8");
        Assert.Contains(bars, b => b.Key == "bar groove|1|8");
        Assert.Contains(bars, b => b.Kind == "arrangement");
        Assert.Contains(view.KodaAt(new Point(880, 0 + Enumerable.Range(1, 390).First(y => view.KodaAt(new Point(60, y))?.Item.Key == lane.Key)))!.Item.Key, new[] { lane.Key, "bar lead|1|8" });
    });

    [Fact]
    public void Shift_that_comes_during_the_aim_adds_too() => WpfThread.Run(() =>
    {
        KodaLayer koda = new();
        koda.DragStart(new Point(10, 10), aim: true);
        koda.AlsoWhen(System.Windows.Input.ModifierKeys.Control);
        Assert.False(koda.Adds);
        koda.AlsoWhen(System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift);
        koda.AlsoWhen(System.Windows.Input.ModifierKeys.None);   // the keys go up before the button
        Assert.True(koda.Adds);
    });

    [Fact]
    public void The_tail_hangs_as_before_while_Koda_is_carried_to_the_edge_and_back() => WpfThread.Run(() =>
    {
        KodaView koda = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        TranslateTransform shift = new();
        koda.RenderTransform = shift;
        Window window = new() { Left = -9000, Top = -9000, Width = 900, Height = 400, ShowActivated = false, ShowInTaskbar = false, Content = new Grid { Children = { koda } } };
        try
        {
            window.Show();
            Assert.True(Off(koda) < 25, "it does not hang when Koda comes in");
            double Worst(bool moves, bool carried)
            {
                double worst = 0;
                for (int i = 0; i < 12; i++)
                {
                    double at = koda.EmotionSeconds;
                    if (moves) shift.X = i % 2 == 0 ? 60 : 0;
                    if (carried) koda.Carried();
                    WpfThread.PumpUntil(() => koda.EmotionSeconds > at + 0.03, leastMs: 0, limitMs: 5000);
                    worst = Math.Max(worst, Off(koda));
                }

                return worst;
            }

            double still = Worst(moves: false, carried: false), way = Worst(moves: true, carried: true), pulled = Worst(moves: true, carried: false);
            Assert.True(way < still + 12, $"the tail is {way:0} away on the way, {still:0} while Koda stands still");
            Assert.True(pulled > still + 20, $"a drag still pulls at it: {pulled:0}, {still:0} while Koda stands still");
        }
        finally
        {
            window.Close();
        }
    });

    // how far the tip is from where a tail at rest hangs
    private static double Off(KodaView koda)
    {
        (double x, double y) = koda.Tail.Points[^1];
        return Math.Sqrt(((x - 181) * (x - 181)) + ((y - 104) * (y - 104)));
    }

    private static void Lay(Grid area)
    {
        for (int i = 0; i < 3; i++)
        {
            area.Measure(new Size(area.Width, area.Height));
            area.Arrange(new Rect(0, 0, area.Width, area.Height));
            area.UpdateLayout();
        }
    }

    private static void Picture(Grid area, string file)
    {
        if (Environment.GetEnvironmentVariable("KODA_SHOTS") is not { Length: > 0 } folder) return;
        RenderTargetBitmap picture = new((int)area.Width * 2, (int)area.Height * 2, 192, 192, PixelFormats.Pbgra32);
        picture.Render(area);
        PngBitmapEncoder png = new();
        png.Frames.Add(BitmapFrame.Create(picture));
        using FileStream to = File.Create(Path.Combine(folder, file));
        png.Save(to);
    }
}
