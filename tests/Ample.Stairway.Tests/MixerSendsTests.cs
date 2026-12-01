using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Stairway.Tests;

/// <summary>The sends of a mixer lane (plan/native-studio-gaps.md E4, spec gui-4-mixer-sends): a send block, a shared bus and its reverb, written as one change.</summary>
public sealed class MixerSendsTests
{
    private static readonly SpecData Spec = LoadSpec();

    private const string Song = "composition \"mix\" { ample 1  tempo 100  master-seed 1 }\n\n"
        + "drums beat at 1 for 4 {\n  pattern kick:x...x...x...x...\n}\n\n"
        + "drums bass at 1 for 4 {\n  pattern hat:x.x.x.x.x.x.x.x.\n}\n\n"
        + "mixer mix {\n  inputs 2\n  gains \"0 -3\"\n  from beat.audio -> audio1\n  from bass.audio -> audio2\n}\n\n"
        + "master out {\n  from mix.audio -> audio\n}\n";

    [Fact]
    public void A_reverb_send_makes_a_send_a_bus_and_its_return_and_a_second_lane_shares_the_bus()
    {
        string first = Set(Song, 1, "reverb", -12);
        AmpleDocument doc = Parse(first);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Contains(doc.Blocks, b => b.Name == "bass-send-reverb");
        Assert.Equal("100%", doc.Blocks.Single(b => b.Name == "reverb-return").Parameters.Last(p => p.Name == "mix").Value);
        BlockNode mix = doc.Blocks.Single(b => b.Name == "mix");
        Assert.Equal("3", mix.Parameters.Last(p => p.Name == "inputs").Value);                  // the mixer grew for the return
        Assert.Equal("\"0 -3 0\"", mix.Parameters.Last(p => p.Name == "gains").Value);
        MixerLane lane = EffectChain.LaneOf(doc, Spec, "mix", 1)!;
        Assert.Equal("bass", lane.Source);                                                      // the strip is still the instrument
        Assert.Equal(["bass-send-reverb"], lane.Sends);
        Assert.Equal(("bass-send-reverb", -12), MixerSends.SendOf(doc, lane, "reverb"));
        Assert.Equal("reverb-bus", EffectChain.LaneOf(doc, Spec, "mix", 2)!.Source);           // the return lane is named after the bus

        string second = Set(first, 0, "reverb", -6);
        AmpleDocument both = Parse(second);
        Assert.Single(both.Blocks, b => b.Type == "bus");                                         // one shared bus
        Assert.Contains(both.Blocks, b => b.Name == "beat-send-reverb");
        Assert.DoesNotContain(both.Diagnostics, d => d.Severity == Severity.Error);

        string louder = Set(second, 1, "reverb", -3);
        Assert.Equal("\"-3 -60 -60 -60\"", Parse(louder).Blocks.Single(b => b.Name == "bass-send-reverb").Parameters.Last(p => p.Name == "levels").Value);
        Assert.Equal(Song, Set(Song, 1, "delay", MixerSends.OffDb));                           // off with no send: nothing to write
    }

    [Fact]
    public void An_effect_added_after_a_send_goes_in_front_of_the_send()
    {
        string sent = Set(Song, 1, "reverb", -12);
        AmpleDocument doc = Parse(sent);
        (string? next, string? error) = EffectChain.Edit(doc, Spec, sent, EffectChain.LaneOf(doc, Spec, "mix", 1)!, ChainAction.Add, "compressor", 0, Parse);
        Assert.Null(error);
        MixerLane lane = EffectChain.LaneOf(Parse(next!), Spec, "mix", 1)!;
        Assert.Equal(["bass-compressor"], lane.Effects);
        Assert.Equal(["bass-send-reverb"], lane.Sends);
        Assert.DoesNotContain(Parse(next!).Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void The_row_under_the_strips_has_a_send_knob_per_kind_that_tells_its_level_and_chips_for_the_effects()
    {
        string sent = Set(Song, 1, "reverb", -12);
        List<(string, int, string, int)> told = [];
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                MixerView mixer = new() { Spec = Spec };
                AmpleDocument doc = Parse(sent);
                mixer.Show(doc);
                MixerFxRow row = new(mixer);
                row.SendChanged += (m, l, k, v) => told.Add((m, l, k, v));
                row.Show(() => doc, Spec);
                List<Knob> knobs = [.. Find<Knob>(row)];
                Assert.Equal(4, knobs.Count);   // reverb and delay on beat and bass; none on the reverb return or on the input of the bus (no loops)
                Knob bassReverb = knobs.Single(k => System.Windows.Automation.AutomationProperties.GetName(k) == "mix input 2 reverb send");
                Assert.Equal(-12, bassReverb.Value);
                bassReverb.SetAndCommit(-20);
                Assert.Equal([("mix", 1, "reverb", -20)], told);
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

    private static string Set(string text, int lane, string kind, int level)
    {
        AmpleDocument doc = Parse(text);
        (string? next, string? error) = MixerSends.SetLevel(doc, Spec, text, EffectChain.LaneOf(doc, Spec, "mix", lane)!, kind, level, Parse);
        Assert.Null(error);
        return next!;
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec);

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }
}
