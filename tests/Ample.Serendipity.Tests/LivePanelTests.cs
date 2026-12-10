using System.IO;
using System.Windows;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The live row of the effect panels and the controls (plan/native-studio-gaps.md F4, F5): meters of the live chain and a knob heard while it turns.</summary>
public sealed class LivePanelTests
{
    private static readonly SpecData Spec = LoadSpec();

    [Fact]
    public void The_levels_are_decibels_with_a_floor_and_the_reduction_is_what_the_block_takes_away()
    {
        Assert.Equal(0, LiveLevels.Db(1f), 6);
        Assert.Equal(-6.02, LiveLevels.Db(0.5f), 2);
        Assert.Equal(LiveLevels.Floor, LiveLevels.Db(0f));
        Assert.Equal(LiveLevels.Floor, LiveLevels.Db(float.NaN));
        Assert.Equal(1, LiveLevels.Fill(3));
        Assert.Equal(0, LiveLevels.Fill(-90));
        Assert.Equal(0.5, LiveLevels.Fill(-30), 6);
        Assert.Equal(6.02, LiveLevels.Reduction(1f, 0.5f), 2);
        Assert.Equal(0, LiveLevels.Reduction(0.5f, 1f));   // louder out: no reduction
        Assert.Equal(0, LiveLevels.Reduction(0f, 0f));     // silence in: no reduction
        Assert.Equal("-inf", LiveLevels.Text(LiveLevels.Floor));
        Assert.Equal("-6.0 dB", LiveLevels.Text(-6.02));
    }

    [Fact]
    public void A_knob_is_heard_while_it_turns_and_written_once_and_the_meter_row_follows_the_chain()
    {
        List<(string Name, string Value)> heard = [];
        List<IReadOnlyList<(string Name, string Value)>> writes = [];
        BlockMeter meter = new();
        BlockMeter? playing = null;
        RunSta(() =>
        {
            EffectPanelContext context = new("compressor", new Dictionary<string, string>(), Spec.Templates["compressor"].ParameterSpecs, 120, 4, writes.Add)
            {
                Audition = (name, value) =>
                {
                    heard.Add((name, value));
                    return true;
                },
                LiveMeter = () => playing,
            };
            FrameworkElement panel = EffectPanels.Build(context)!;
            Knob threshold = Find<Knob>(panel).First(k => k.Label == "Threshold");
            threshold.SetAndCommit(-30);
            LiveMeterStrip strip = Find<LiveMeterStrip>(panel).Single();
            Assert.False(strip.IsLive);
            Assert.Equal("not live", System.Windows.Automation.AutomationProperties.GetItemStatus(strip));
            playing = meter;
            meter.Set(1f, 0.5f);
            strip.Update();
            Assert.True(strip.IsLive);
            Assert.Contains("reduction 6.0 dB", System.Windows.Automation.AutomationProperties.GetItemStatus(strip), StringComparison.Ordinal);
        });
        Assert.Equal("threshold", Assert.Single(heard).Name);
        Assert.Equal(heard[0], Assert.Single(Assert.Single(writes)));   // what was heard is what is written
    }

    [Fact]
    public void A_compressor_with_sections_shows_the_reduction_of_its_built_take_while_it_does_not_run_live()
    {
        double? played = 9.0;
        RunSta(() =>
        {
            EffectPanelContext context = new("compressor", new Dictionary<string, string>(), Spec.Templates["compressor"].ParameterSpecs, 120, 4, _ => { })
            {
                LiveMeter = () => null,
                PlayedReduction = () => played,
                Compressor = new Ample.Audio.Voice.CompressorPatch("vintage"),
            };
            FrameworkElement panel = EffectPanels.Build(context)!;
            LiveMeterStrip strip = Find<LiveMeterStrip>(panel).Single();
            strip.Update();
            Assert.Contains("played; reduction 9.0 dB", System.Windows.Automation.AutomationProperties.GetItemStatus(strip), StringComparison.Ordinal);
            played = null;
            strip.Update();
            Assert.Contains("built; reduction 0.0 dB", System.Windows.Automation.AutomationProperties.GetItemStatus(strip), StringComparison.Ordinal);
        });
    }

    [Fact]
    public void The_gr_bar_is_drawn_again_only_when_the_play_position_moves_and_the_value_changed()
    {
        double? played = null;
        Action? watcher = null;
        RunSta(() =>
        {
            EffectPanelContext context = new("compressor", new Dictionary<string, string>(), Spec.Templates["compressor"].ParameterSpecs, 120, 4, _ => { })
            {
                LiveMeter = () => null,
                PlayedReduction = () => played,
                Compressor = new Ample.Audio.Voice.CompressorPatch("vintage"),
                WatchPlay = h => watcher = h,
                UnwatchPlay = h => { if (watcher == h) watcher = null; },
            };
            FrameworkElement panel = EffectPanels.Build(context)!;
            EffectPlot plot = Find<EffectPlot>(panel).Single();
            plot.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            Assert.NotNull(watcher);
            int start = plot.OverlayDraws;
            System.Threading.Thread.Sleep(1000);   // stopped: no event, no timer
            Assert.Equal(start, plot.OverlayDraws);
            watcher!();   // the position moved, the value did not
            Assert.Equal(start, plot.OverlayDraws);
            played = 3;
            watcher();
            watcher();   // same value again
            Assert.Equal(start + 1, plot.OverlayDraws);
            played = 4;
            watcher();
            Assert.Equal(start + 2, plot.OverlayDraws);
            plot.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
            Assert.Null(watcher);
        });
    }

    [Fact]
    public void Without_a_live_meter_the_panel_is_drawn_as_before()
    {
        RunSta(() =>
        {
            EffectPanelContext context = new("eq", new Dictionary<string, string>(), Spec.Templates["eq"].ParameterSpecs, 120, 4, _ => { });
            FrameworkElement panel = EffectPanels.Build(context)!;
            Assert.Empty(Find<LiveMeterStrip>(panel));
            Assert.Equal("eq panel", System.Windows.Automation.AutomationProperties.GetName(panel));
        });
    }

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
