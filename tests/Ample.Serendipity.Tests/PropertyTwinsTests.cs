using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity.Tests;

/// <summary>A value that stands more than once in the Properties panel is the same everywhere while it is turned, and is written once.</summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class PropertyTwinsTests
{
    private const string Song = "composition \"twins\" { ample 4  tempo 120  master-seed 1 }\n\nsynth s at 1 for 4 {\n}\n\n"
        + "filter f {\n  cutoff 2600 Hz\n  resonance 30 %\n  from s.audio -> audio\n}\n";

    private const string Equalizers = "composition \"twins\" { ample 4  tempo 120  master-seed 1 }\n\nsynth s at 1 for 4 {\n}\n\n"
        + "eq e {\n  low {\n    gain 3 dB\n  }\n  mid {\n    gain 2 dB\n    hz 900 Hz\n  }\n  from s.audio -> audio\n}\n\n"
        + "peq p {\n  band 1 {\n    hz 300 Hz\n    gain 6 dB\n  }\n  from e.audio -> audio\n}\n\n"
        + "peq q {\n  band1_hz 300 Hz\n  band 2 {\n    gain 6 dB\n  }\n  from p.audio -> audio\n}\n";

    private static async Task With(Action<SongDocument, PropertiesPanel> test, string song = Song, string block = "f")
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-twins-" + Guid.NewGuid().ToString("N")[..8]);
        using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
        WpfThread.Run(() =>
        {
            using InTheme _ = new(StudioTheme.Metal);
            SongDocument doc = new(session, Path.Combine(project, "twins.amplet"), song);
            WpfThread.PumpUntilChecked(doc);
            PropertiesPanel panel = new();
            Window window = new() { Width = 400, Height = 900, Content = panel, ShowActivated = false };
            window.Show();
            try
            {
                panel.ShowChecked(doc.Parsed!.Blocks.First(b => b.Name == block), doc.Spec, doc);
                test(doc, panel);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static IEnumerable<T> Find<T>(DependencyObject root)
        where T : DependencyObject =>
        LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().SelectMany(c => (c is T t ? new[] { t } : []).Concat(Find<T>(c)));

    private static Slider Row(PropertiesPanel panel, double value) => Find<Slider>(panel).First(s => s.Value == value);

    private static Knob InPanel(PropertiesPanel panel, string label) => Find<Knob>(panel).First(k => k.Label == label);

    [Fact]
    public Task The_effect_panel_follows_the_list_while_it_is_turned_and_goes_back_with_it() => With((doc, panel) =>
    {
        Slider cutoff = Row(panel, 2600);
        Knob small = InPanel(panel, "Cutoff");
        string text = doc.Text;
        int heard = 0, written = 0;
        small.Previewed += _ => heard++;
        small.Committed += _ => written++;
        cutoff.Value = 9022;   // the knob on the plate moves this slider
        Assert.Equal(9022, small.Value);
        Assert.Equal(30, InPanel(panel, "Resonance").Value);
        cutoff.Value = 2600;   // Esc
        Assert.Equal(2600, small.Value);
        Assert.Equal((0, 0), (heard, written));   // the one that is turned is heard and writes
        Assert.Equal(text, doc.Text);
    });

    [Fact]
    public Task The_list_follows_the_effect_panel_and_the_turn_is_still_written_once() => With((doc, panel) =>
    {
        Slider cutoff = Row(panel, 2600);
        Knob small = InPanel(panel, "Cutoff");
        int written = 0;
        small.Committed += _ => written++;
        small.Drive(EffectMath.Normalize(5000, small.Min, small.Max, small.Log));   // as the wheel and a MIDI controller: written when it rests
        Assert.Equal(5000, cutoff.Value, 0);
        Assert.Equal(0, written);
        cutoff.Value = 100;   // another control must not take a turn away that still has to be written
        Assert.Equal(5000, small.Value, 0);
        small.Land();
        Assert.Equal(1, written);
        WpfThread.PumpUntil(() => doc.Text.Contains("cutoff 5000", StringComparison.Ordinal));
    });

    private static string Shown(PropertiesPanel panel, string name) =>
        Find<TextBox>(panel).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == name).Text;

    private static void Press(UIElement on, System.Windows.Input.Key key) =>
        on.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(Window.GetWindow(on))!, 0, key)
        {
            RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent,
        });

    [Fact]
    public Task The_cards_of_an_eq_follow_its_panel_and_the_panel_follows_the_cards() => With(
        (_, panel) =>
        {
            Knob mid = InPanel(panel, "Mid freq");
            mid.Drive(EffectMath.Normalize(1200, mid.Min, mid.Max, mid.Log));
            Assert.Equal("1200 Hz", Shown(panel, "hz of mid"));
            Assert.Equal("2 dB", Shown(panel, "gain of mid"));   // the others stay
            Knob high = InPanel(panel, "High");
            KnobControl card = Find<KnobControl>(panel).First(k => System.Windows.Automation.AutomationProperties.GetName(k) == "high knob");
            Press(card, System.Windows.Input.Key.Up);
            Assert.True(high.Value > 0);
            high.SetAndCommit(-6);
            Assert.Equal("-6 dB", Shown(panel, "high"));
            Assert.Equal(0.25, card.Position, 2);
        },
        Equalizers,
        "e");

    [Fact]
    public Task The_card_of_a_peq_band_follows_its_handle() => With(
        (_, panel) =>
        {
            EffectPlot plot = Find<EffectPlot>(panel).First(p => p.Handles.Count > 0);
            Press(plot, System.Windows.Input.Key.Up);   // the first band
            Assert.Equal("6.5 dB", Shown(panel, "gain of band1"));
            Press(plot, System.Windows.Input.Key.Right);
            Assert.Equal("318 Hz", Shown(panel, "hz of band1"));
        },
        Equalizers,
        "p");

    [Fact]
    public Task The_card_of_a_peq_band_without_a_section_follows_too() => With(
        (_, panel) =>
        {
            Assert.Equal("300 Hz", Shown(panel, "hz of band1"));   // the flat option, in the row of the band
            Press(Find<EffectPlot>(panel).First(p => p.Handles.Count > 0), System.Windows.Input.Key.Right);
            Assert.Equal("318 Hz", Shown(panel, "hz of band1"));
        },
        Equalizers,
        "q");

    [Fact]
    public void A_text_that_does_not_shrink_exactly_with_its_size_still_fits()
    {
        static double Wide(double size) => 9 * Math.Ceiling(size * 0.6);   // whole pixels for every letter
        double size = Knob.FitSize(58, 11, 8, Wide);
        Assert.True(Wide(size) <= 58);
        Assert.Equal(11, Knob.FitSize(63, 11, 8, Wide));
        Assert.Equal(8, Knob.FitSize(10, 11, 8, Wide));
    }

    [Fact]
    public async Task A_sound_without_a_clip_says_what_it_is_in_a_few_words()
    {
        const string Rows = "composition \"rows\" { ample 4  tempo 120  master-seed 1 }\n\nsynth silent at 1 for 4 {\n}\n\nmidi-clip c at 1 for 4 {\n  chords Am\n}\n\n"
            + "synth fed at 1 for 4 {\n  from c.notes -> notes\n}\n\nwav own at 1 for 4 {\n}\n";
        string project = Path.Combine(Path.GetTempPath(), "ample-rows-" + Guid.NewGuid().ToString("N")[..8]);
        using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
        WpfThread.Run(() =>
        {
            SongDocument doc = new(session, Path.Combine(project, "rows.amplet"), Rows);
            WpfThread.PumpUntilChecked(doc);
            string Says(string block) => ChannelRackSong.WithoutClip(doc.Parsed!.Blocks.First(b => b.Name == block), doc.Spec);
            Assert.Equal(["No notes yet", "Notes from c", "Makes its own sound"], new[] { Says("silent"), Says("fed"), Says("own") });
        });
    }
}
