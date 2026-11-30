using Ample.Audio.Engine;

namespace Ample.Stairway.Tests;

/// <summary>The variations of a sequencer pattern (plan/native-studio-gaps.md I1, the twin of addVariation and flattenVariations in web/lib/seq-model.mjs).</summary>
public sealed class SequencerVariationsTests
{
    private const string File = "sequencer 1\nchannel kick drum sample=samples/kick.wav\nchannel hat drum sample=samples/hat.wav\n"
        + "pattern verse bars=2\n  kick x...x...x...x...\n  hat ..x...x...x...x.\n";

    [Fact]
    public void A_variation_starts_from_its_base_and_flattening_keeps_what_it_plays()
    {
        SequenceFile seq = SequenceFile.Parse(File);
        (SequenceFile withVariation, string name) = SequenceEdits.AddVariation(seq, "verse");
        Assert.Equal("verse-b", name);
        SeqPattern variation = withVariation.Patterns.Single(p => p.Name == name);
        Assert.Equal(("verse", 2), (variation.From, variation.Bars));
        Assert.Empty(variation.Rows);
        Assert.Equal("x...x...x...x...", withVariation.RowsOf(variation)["kick"]);   // it plays its base's rows
        (SequenceFile again, string second) = SequenceEdits.AddVariation(withVariation, name);   // a variation of a variation is a variation of the base
        Assert.Equal("verse-b-2", second);
        Assert.Equal("verse", again.Patterns.Single(p => p.Name == second).From);
        SequenceFile own = SequenceEdits.SetRow(again, name, "kick", "xxxxxxxxxxxxxxxx");
        Assert.Equal(["verse-b", "verse-b-2"], SequenceEdits.VariationsOf(own, "verse"));
        SequenceFile flat = SequenceEdits.FlattenVariations(own, "verse");
        Assert.Empty(SequenceEdits.VariationsOf(flat, "verse"));
        SeqPattern freed = flat.Patterns.Single(p => p.Name == name);
        Assert.Equal(string.Empty, freed.From);
        Assert.Equal("xxxxxxxxxxxxxxxx", freed.Rows["kick"]);
        Assert.Equal("..x...x...x...x.", freed.Rows["hat"]);   // the row it took from its base is its own now
        SequenceFile back = SequenceFile.Parse(flat.Format());
        Assert.DoesNotContain(back.Patterns, p => p.From.Length > 0);
        Assert.Same(seq, SequenceEdits.AddVariation(seq, "none").Seq);
    }
}

/// <summary>The play bar of the special panels (F9): the block on its own, only for the special effects and only when the panel can play it.</summary>
public sealed class SpecialPlayBarTests
{
    [Fact]
    public void A_special_panel_has_a_play_bar_that_plays_the_block()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir, "spec"))) dir = System.IO.Path.GetDirectoryName(dir);
        Ample.Language.SpecData spec = Ample.Docs.SpecRoot.At(dir!).LoadSpecData();
        int played = 0;
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                EffectPanelContext rewind = new("rewind", new Dictionary<string, string>(), spec.Templates["rewind"].ParameterSpecs, 120, 4, _ => { }) { PlayBlock = () => played++ };
                System.Windows.FrameworkElement panel = EffectPanels.Build(rewind)!;
                System.Windows.Controls.Button play = Find<System.Windows.Controls.Button>(panel).Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Play the block");
                play.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                EffectPanelContext eq = new("eq", new Dictionary<string, string>(), spec.Templates["eq"].ParameterSpecs, 120, 4, _ => { }) { PlayBlock = () => played++ };
                Assert.DoesNotContain(Find<System.Windows.Controls.Button>(EffectPanels.Build(eq)!), b => System.Windows.Automation.AutomationProperties.GetName(b) == "Play the block");
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
        Assert.Equal(1, played);
    }

    private static IEnumerable<T> Find<T>(System.Windows.DependencyObject root)
        where T : System.Windows.DependencyObject
    {
        foreach (object child in System.Windows.LogicalTreeHelper.GetChildren(root))
        {
            if (child is not System.Windows.DependencyObject d) continue;
            if (d is T t) yield return t;
            foreach (T inner in Find<T>(d)) yield return inner;
        }
    }
}
