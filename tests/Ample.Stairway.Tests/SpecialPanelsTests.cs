using System.IO;
using System.Windows;
using Ample.Docs;
using Ample.Language;

namespace Ample.Stairway.Tests;

/// <summary>The editors of autotune, chop, denoise, rewind and vocoder (plan/native-studio-gaps.md F9): their texts and the panels.</summary>
public sealed class SpecialPanelsTests
{
    private static readonly SpecData Spec = LoadSpec();
    private static readonly int[] MajorSteps = [0, 2, 4, 5, 7, 9, 11];
    private static readonly int[] AMinor = [9, 11, 0, 2, 4, 5, 7];
    private static readonly string[] Special = ["autotune", "chop", "denoise", "rewind", "vocoder"];

    [Fact]
    public void Rewind_events_are_read_in_seconds_ms_and_bars_and_an_unedited_one_keeps_its_text()
    {
        (IReadOnlyList<RewindEvent> events, string? error) = EffectPanels.ParseRewind("at 4.5 scratch 500ms back 1s; at 2s", 120, 4);
        Assert.Null(error);
        Assert.Equal([2.0, 9.0], events.Select(e => e.At));   // 4.5 bars of 2 s at 120 BPM in 4/4
        Assert.Equal(0.5, events[1].Scratch);
        Assert.Equal(1, events[0].Scratch);                      // the default scratch is a second
        Assert.Equal("at 2s; at 4.5 scratch 500ms back 1s", EffectPanels.FormatRewind(events));
        List<RewindEvent> moved = [events[0] with { At = 3.25, Raw = null }, events[1]];
        Assert.Equal("at 3.25s scratch 1s back 0s; at 4.5 scratch 500ms back 1s", EffectPanels.FormatRewind(moved));
        Assert.NotNull(EffectPanels.ParseRewind("scratch 1s", 120, 4).Error);
        Assert.NotNull(EffectPanels.ParseRewind("at 1s spin 2s", 120, 4).Error);
        Assert.NotNull(EffectPanels.ParseRewind("at 1s scratch 31s", 120, 4).Error);
        Assert.NotNull(EffectPanels.ParseRewind("at 99999999999999999999s", 120, 4).Error);
        Assert.Empty(EffectPanels.ParseRewind("\"\"", 120, 4).Events);
    }

    [Fact]
    public void The_key_names_its_notes_the_bands_are_log_spaced_and_a_noise_window_is_one_change()
    {
        Assert.Equal(12, EffectPanels.PitchClasses("auto")!.Count);
        Assert.Equal(MajorSteps.Select(n => (n + 9) % 12).Order(), EffectPanels.PitchClasses("A major")!.Order());
        Assert.Equal(AMinor.Order(), EffectPanels.PitchClasses("A minor")!.Order());
        Assert.Contains(10, EffectPanels.PitchClasses("Bb major")!);
        Assert.Null(EffectPanels.PitchClasses("H major"));
        Assert.Null(EffectPanels.PitchClasses("C lydian"));
        IReadOnlyList<double> edges = EffectPanels.BandEdges(4, 100, 1600);
        Assert.Equal([100.0, 200.0, 400.0, 800.0, 1600.0], edges.Select(e => Math.Round(e, 6)));
        Assert.Equal([("noise", "start"), ("learn_from", "1.25 s"), ("learn", "0.1 s")], EffectPanels.NoiseWindow(1.25, 0.02));
        Assert.Equal(["0.5s-0.9s E4", "2s-3s off"], EffectPanels.FixesOf("0.5s-0.9s E4; 2s-3s off\n"));
    }

    [Fact]
    public void Each_special_effect_has_a_panel_with_and_without_a_built_input()
    {
        WavePeaks wave = new([.. Enumerable.Repeat(-0.5f, 800)], [.. Enumerable.Repeat(0.5f, 800)], 8);
        RunSta(() =>
        {
            foreach (string type in Special)
            {
                Assert.True(EffectPanels.Has(type));
                EffectPanelContext bare = new(type, new Dictionary<string, string>(), Spec.Templates[type].ParameterSpecs, 120, 4, _ => { });
                Assert.NotNull(EffectPanels.Build(bare));
                Assert.NotNull(EffectPanels.Build(bare with { Input = wave }));
            }

            List<IReadOnlyList<(string Name, string Value)>> writes = [];
            EffectPanelContext rewind = new("rewind", new Dictionary<string, string> { ["events"] = "at 2s scratch 0.5s back 1s" }, Spec.Templates["rewind"].ParameterSpecs, 120, 4, writes.Add)
            {
                Input = wave,
            };
            EffectPlot rewindPlot = Find<EffectPlot>(EffectPanels.Build(rewind)!).Single();
            Assert.Equal(["Rewind 1", "Rewind 1 scratch end", "Rewind 1 back"], rewindPlot.Handles.Select(h => h.Name));
            PlotHandle flag = rewindPlot.Handles.Single(h => h.Name == "Rewind 1");
            flag.Commit();
            Assert.Empty(writes);
            flag.Nudge(10, 0);   // half a second later
            flag.Commit();
            Assert.Equal([("events", "at 2.5s scratch 0.5s back 1s")], Assert.Single(writes));
            writes.Clear();
            PlotHandle end = Find<EffectPlot>(EffectPanels.Build(rewind)!).Single().Handles.Single(h => h.Name == "Rewind 1 scratch end");
            end.Nudge(10, 0);   // the scratch half a second longer
            end.Commit();
            Assert.Equal([("events", "at 2s scratch 1s back 1s")], Assert.Single(writes));
            writes.Clear();
            PlotHandle back = Find<EffectPlot>(EffectPanels.Build(rewind)!).Single().Handles.Single(h => h.Name == "Rewind 1 back");
            back.Nudge(-10, 0);   // the landing half a second earlier: half a second more back
            back.Commit();
            Assert.Equal([("events", "at 2s scratch 0.5s back 1.5s")], Assert.Single(writes));
            FrameworkElement vocoder = EffectPanels.Build(new("vocoder", new Dictionary<string, string>(), Spec.Templates["vocoder"].ParameterSpecs, 120, 4, _ => { }))!;
            Assert.Equal(10, Find<Knob>(vocoder).Count());   // all ten settings, as the web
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
        Thread thread = new(() =>
        {
            try { body(); }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }
}
