using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Stairway.Tests;

/// <summary>The effect chips under a fader of the mixer (plan/native-studio-gaps.md E3, spec gui-4-mixer-fx): the chain of a lane and its edits.</summary>
public sealed class EffectChainTests
{
    private static readonly SpecData Spec = LoadSpec();

    private const string Song = "composition \"mix\" { ample 1  tempo 100  master-seed 1 }\n\n"
        + "drums beat at 1 for 4 {\n  pattern kick:x...x...x...x...\n}\n\n"
        + "drums bass at 1 for 4 {\n  pattern hat:x.x.x.x.x.x.x.x.\n}\n\n"
        + "mixer mix {\n  inputs 2\n  from beat.audio -> audio1\n  from bass.audio -> audio2\n}\n\n"
        + "master out {\n  from mix.audio -> audio\n}\n";

    [Fact]
    public void An_effect_is_added_before_the_mixer_moved_bypassed_and_removed_and_the_lane_keeps_its_source()
    {
        MixerLane lane = EffectChain.LaneOf(Parse(Song), Spec, "mix", 1)!;
        Assert.Equal(("mix", "audio2", "bass", "mix", "audio2"), (lane.Mixer, lane.Input, lane.Source, lane.Into, lane.IntoInput));
        Assert.Empty(lane.Sends);
        Assert.Empty(lane.Effects);

        string one = Apply(Song, 1, ChainAction.Add, "compressor");
        MixerLane withOne = EffectChain.LaneOf(Parse(one), Spec, "mix", 1)!;
        Assert.Equal("bass", withOne.Source);   // the lane is still the instrument, not the effect
        Assert.Equal(["bass-compressor"], withOne.Effects);
        Assert.Contains("ratio 1", one, StringComparison.Ordinal);   // a new effect starts neutral

        string two = Apply(one, 1, ChainAction.Add, "reverb");
        Assert.Equal(["bass-compressor", "bass-reverb"], EffectChain.LaneOf(Parse(two), Spec, "mix", 1)!.Effects);
        string moved = Apply(two, 1, ChainAction.Move, "bass-reverb", -1);
        Assert.Equal(["bass-reverb", "bass-compressor"], EffectChain.LaneOf(Parse(moved), Spec, "mix", 1)!.Effects);
        string off = Apply(moved, 1, ChainAction.Bypass, "bass-compressor", 0);
        Assert.Equal("off", Parse(off).Blocks.Single(b => b.Name == "bass-compressor").Parameters.Last(p => p.Name == "enabled").Value);
        string on = Apply(off, 1, ChainAction.Bypass, "bass-compressor", 1);
        Assert.DoesNotContain(Parse(on).Blocks.Single(b => b.Name == "bass-compressor").Parameters, p => p.Name == "enabled");
        string removed = Apply(on, 1, ChainAction.Remove, "bass-reverb");
        Assert.Equal(["bass-compressor"], EffectChain.LaneOf(Parse(removed), Spec, "mix", 1)!.Effects);
        Assert.DoesNotContain(Parse(removed).Blocks, b => b.Name == "bass-reverb");
        Assert.Equal(string.Empty, string.Join(" | ", Parse(removed).Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message)));
        Assert.Empty(EffectChain.LaneOf(Parse(removed), Spec, "mix", 0)!.Effects);   // the other lane is untouched
    }

    [Fact]
    public void A_move_past_the_end_an_unknown_effect_and_a_chain_with_a_second_listener_are_refused()
    {
        string one = Apply(Song, 1, ChainAction.Add, "compressor");
        AmpleDocument doc = Parse(one);
        MixerLane lane = EffectChain.LaneOf(doc, Spec, "mix", 1)!;
        Assert.NotNull(EffectChain.Edit(doc, Spec, one, lane, ChainAction.Move, "bass-compressor", 1, Parse).Error);
        Assert.NotNull(EffectChain.Edit(doc, Spec, one, lane, ChainAction.Add, "mixer", 0, Parse).Error);
        string split = one.Replace("master out {", "mixer other {\n  from bass-compressor.audio -> audio1\n}\n\nmaster out {", StringComparison.Ordinal);
        AmpleDocument splitDoc = Parse(split);
        Assert.NotNull(EffectChain.Edit(splitDoc, Spec, split, EffectChain.LaneOf(splitDoc, Spec, "mix", 1)!, ChainAction.Remove, "bass-compressor", 0, Parse).Error);
    }

    [Fact]
    public void A_lane_strip_is_named_after_its_source_and_its_column_is_told_to_the_chips()
    {
        string one = Apply(Song, 1, ChainAction.Add, "compressor");
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                MixerView mixer = new() { Spec = Spec };
                mixer.Show(Parse(one));
                Assert.Contains(mixer.StripStates, s => s.Name.StartsWith("bass", StringComparison.Ordinal) && !s.Name.Contains("compressor", StringComparison.Ordinal));
                Assert.Equal([("mix", 0), ("mix", 1)], mixer.LaneColumns.Select(c => (c.Mixer, c.Index)));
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

    private static string Apply(string text, int lane, ChainAction action, string target, int delta = 0)
    {
        AmpleDocument doc = Parse(text);
        (string? next, string? error) = EffectChain.Edit(doc, Spec, text, EffectChain.LaneOf(doc, Spec, "mix", lane)!, action, target, delta, Parse);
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
