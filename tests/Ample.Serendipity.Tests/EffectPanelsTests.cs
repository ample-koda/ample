using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The effect panels in Properties (plan/native-studio-gaps.md F4): the display models agree with the web's studio-math, knobs and handles write once per gesture.</summary>
public sealed class EffectPanelsTests
{
    private static readonly SpecData Spec = LoadSpec();
    private static readonly string[] Common = ["eq", "peq", "filter", "compressor", "duck", "delay", "reverb", "distortion"];

    [Fact]
    public void The_models_match_the_web_formulas()
    {
        Dictionary<string, string> flat = new() { ["low"] = "0 dB", ["mid"] = "0 dB", ["high"] = "0 dB" };
        Assert.InRange(EffectMath.EqualizerResponse(1000, flat), -0.01, 0.01);
        Dictionary<string, string> boosted = new() { ["low"] = "12 dB", ["low_hz"] = "250 Hz" };
        Assert.InRange(EffectMath.EqualizerResponse(30, boosted), 11, 12.5);
        Assert.InRange(EffectMath.EqualizerResponse(15000, boosted), -0.5, 0.5);
        Assert.True(EffectMath.FilterResponse(10000, new Dictionary<string, string> { ["cutoff"] = "1000 Hz" }) < -30);
        Assert.True(EffectMath.FilterResponse(10000, new Dictionary<string, string> { ["cutoff"] = "1000 Hz", ["slope"] = "24" })
            < EffectMath.FilterResponse(10000, new Dictionary<string, string> { ["cutoff"] = "1000 Hz" }) - 30);
        Assert.True(EffectMath.FilterResponse(100, new Dictionary<string, string> { ["cutoff"] = "1000 Hz", ["type"] = "highpass" }) < -30);
        Assert.Equal(-30, EffectMath.CompressorOutput(-30, -18, 4));
        Assert.InRange(EffectMath.CompressorOutput(0, -20, 4), -9.77, -9.75);   // 20 log10(0.1 + 0.9 / 4)
        Assert.Equal(1, EffectMath.DuckGain(2.5, "x...............", 10, 2));
        Assert.InRange(EffectMath.DuckGain(0, "x...............", 20, 2), 0.099, 0.101);
        Assert.Equal(1, EffectMath.DuckGain(3, "....x...........", 20, 2));
        Assert.Equal(4, EffectMath.ReleaseInSteps(500, 120, 4));   // a step of a 4/4 bar at 120 BPM is 125 ms
        Assert.Equal(0.25, EffectMath.DelayTapGain(50, 2));
        Assert.Equal(0.6, Math.Round(EffectMath.EstimatedRt60(100, 0) * 10) / 10);   // (0.2 + 2.8) * 0.2
        Assert.Equal(-6, EffectMath.Number(new Dictionary<string, string> { ["x"] = "-6 dB" }, "x", 0));
        Assert.Equal(7, EffectMath.Number(new Dictionary<string, string> { ["x"] = "auto(1:0, 4:3)" }, "x", 7));   // an automation is no number
        Assert.True(EffectMath.PeqResponse(250, new Dictionary<string, string> { ["band2_gain"] = "6 dB" }) > 5);
    }

    [Fact]
    public void The_gate_curve_is_the_function_the_engine_reduces_with()
    {
        Ample.Audio.Voice.GatePatch patch = new() { Ratio = 4, KneeDb = 0, RangeDb = 80 };
        Assert.Equal(-10, Ample.Audio.Voice.GateTransfer.OutputDb(-10, -30, patch));   // over the threshold: unchanged
        Assert.Equal(-70, Ample.Audio.Voice.GateTransfer.OutputDb(-40, -30, patch), 6);   // 10 dB under, three times as far down
        Assert.Equal(-52, Ample.Audio.Voice.GateTransfer.OutputDb(-40, -30, patch with { RangeDb = 12 }), 6);   // the range holds it
        Assert.Equal(-40, Ample.Audio.Voice.GateTransfer.OutputDb(-40, -30, patch with { Ratio = 1 }), 6);   // ratio 1: nothing
        Assert.True(Ample.Audio.Voice.GateTransfer.OutputDb(-31, -30, null) < -45);   // the 1.x block: near a hard gate
    }

    [Fact]
    public void The_delay_sentence_is_the_one_of_the_web()
    {
        Assert.Equal("250 ms · 0.5 quarter notes at 120 BPM", EffectMath.DelayTiming(250, "off", 120));
        Assert.Equal("500 ms · 1 quarter note at 120 BPM", EffectMath.DelayTiming(500, null, 120));
        Assert.Equal("167 ms · 0.33 quarter notes at 120 BPM · Sync 1/8t decides, Time is not used", EffectMath.DelayTiming(900, "\"1/8t\"", 120));
    }

    [Fact]
    public void Values_are_written_with_the_decimals_and_units_of_the_properties_grid()
    {
        Assert.Equal(1, EffectPanels.Decimals("eq", "low", "dB", -12, null));          // levels keep their decimals
        Assert.Equal(1, EffectPanels.Decimals("distortion", "level", "dB", -24, null));
        Assert.Equal(1, EffectPanels.Decimals("filter", "lfo_depth", "oct", 0, null));
        Assert.Equal(2, EffectPanels.Decimals("x", "y", "s", 0.5, null));
        Assert.Equal(1, EffectPanels.Decimals("delay", "time", "ms", 1, null));
        Assert.Equal(0, EffectPanels.Decimals("bitcrusher", "bits", string.Empty, 2, null));
        Assert.Equal("-6 dB", EffectPanels.Written(-6.04, 0, "dB"));
        Assert.Equal("50%", EffectPanels.Written(50, 0, "%"));
        Assert.Equal("4", EffectPanels.Written(4, 0, string.Empty));
        Assert.Equal("0 dB", EffectPanels.Written(-0.2, 0, "dB"));
        Assert.Equal("x...x...........", StepRow.Clean("\"x...X.\"", 16));
    }

    [Fact]
    public void Every_common_effect_has_a_panel_and_a_knob_writes_once_when_its_gesture_ends()
    {
        RunSta(() =>
        {
            foreach (string type in Common)
            {
                Assert.True(EffectPanels.Has(type));
                Assert.NotNull(EffectPanels.Build(Context(type, new Dictionary<string, string>(), _ => { })));
            }

            Assert.False(EffectPanels.Has("master"));
            List<IReadOnlyList<(string Name, string Value)>> writes = [];
            FrameworkElement panel = EffectPanels.Build(Context("compressor", new Dictionary<string, string> { ["threshold"] = "-18 dB" }, writes.Add))!;
            Knob threshold = Find<Knob>(panel).First(k => k.Label == "Threshold");
            Assert.Equal(-18, threshold.Value);
            IRangeValueProvider range = (IRangeValueProvider)UIElementAutomationPeer.CreatePeerForElement(threshold).GetPattern(PatternInterface.RangeValue);
            range.SetValue(-24.4);
            range.SetValue(-24.4);   // the same value again is no new change
            Assert.Equal([("threshold", "-24.4 dB")], Assert.Single(writes));
        });
    }

    [Fact]
    public void A_band_handle_of_the_eq_writes_its_gain_and_corner_as_one_change()
    {
        RunSta(() =>
        {
            List<IReadOnlyList<(string Name, string Value)>> writes = [];
            FrameworkElement panel = EffectPanels.Build(Context("eq", new Dictionary<string, string>(), writes.Add))!;
            EffectPlot plot = Find<EffectPlot>(panel).Single();
            PlotHandle low = plot.Handles.Single(h => h.Name == "low");
            low.Commit();
            Assert.Empty(writes);   // nothing moved
            low.Nudge(12, 3);       // an octave up, 3 dB up
            low.Commit();
            Assert.Equal([("low", "3 dB"), ("low_hz", "500 Hz")], Assert.Single(writes));
        });
    }

    private static EffectPanelContext Context(string type, Dictionary<string, string> values, Action<IReadOnlyList<(string Name, string Value)>> commit) =>
        new(type, values, Spec.Templates[type].ParameterSpecs, 120, 4, commit);

    private static IEnumerable<T> Find<T>(DependencyObject root)
        where T : DependencyObject
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject d) continue;
            if (d is T t) yield return t;
            foreach (T inner in Find<T>(d)) yield return inner;
        }
    }

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static void RunSta(Action body)
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try { body(); }
            catch (Exception exception) { failure = exception; }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }
}
