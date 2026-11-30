using System.IO;
using System.Windows;
using System.Windows.Controls;
using Ample.Docs;
using Ample.Language;

namespace Ample.Stairway.Tests;

/// <summary>The step editors of the sample instruments (plan/native-studio-gaps.md F7): the pattern and strum texts, the twin of web/lib/stepseq-model.js.</summary>
public sealed class StepPatternsTests
{
    [Fact]
    public void A_drum_pattern_is_read_and_written_back_with_its_options_and_a_name_becomes_grids()
    {
        (IReadOnlyList<DrumVoice> voices, string? named, string? error) = StepPatterns.ParseDrums("kick:x...x... snare:....x.......x...@m,l-3,p8,s20,t-2", 16);
        Assert.Null(error);
        Assert.Null(named);
        Assert.Equal("x...x...x...x...", voices[0].Steps);   // a shorter grid repeats
        Assert.Equal(8, voices[0].Length);
        Assert.Equal(new DrumVoice("snare", "....x.......x...", 16, true, -3, 8, 20, -2), voices[1]);
        Assert.Equal("kick:x...x... snare:....x.......x...@m,l-3,p8,s20,t-2", StepPatterns.FormatDrums(voices));
        (IReadOnlyList<DrumVoice> beat, string? name, _) = StepPatterns.ParseDrums("beat-A", 16);
        Assert.Equal("beat-A", name);
        Assert.Equal(StepPatterns.Named["beat-A"], StepPatterns.FormatDrums(beat));
        Assert.NotNull(StepPatterns.ParseDrums("kick", 16).Error);
        Assert.NotNull(StepPatterns.ParseDrums("kick:x..z", 16).Error);
        Assert.NotNull(StepPatterns.ParseDrums("kick:x...@q1", 16).Error);
        Assert.NotNull(StepPatterns.ParseDrums("kick:x...@l99999999999999999999", 16).Error);   // a huge number is no option, never an overflow
    }

    [Fact]
    public void A_click_cycles_a_cell_and_solo_mutes_the_others_or_unmutes_all()
    {
        Assert.Equal("x...", StepPatterns.CycleCell("....", 0, StepPatterns.DrumCycle, 4));
        Assert.Equal("X...", StepPatterns.CycleCell("x...", 0, StepPatterns.DrumCycle, 4));
        Assert.Equal("o...", StepPatterns.CycleCell("X...", 0, StepPatterns.DrumCycle, 4));
        Assert.Equal("....", StepPatterns.CycleCell("o...", 0, StepPatterns.DrumCycle, 4));
        Assert.Equal("....", StepPatterns.CycleCell("x...", 0, StepPatterns.VelocityCycle, 4));   // a cell outside the cycle becomes a rest, as the web
        Assert.Equal("5...", StepPatterns.CycleCell("3...", 0, StepPatterns.VelocityCycle, 4));
        Assert.Equal("D...", StepPatterns.CycleCell("....", 0, StepPatterns.StrumCycle, 4));
        DrumVoice[] voices = [new("kick", "x...", 4), new("snare", "..x.", 4), new("hat", "xxxx", 4)];
        IReadOnlyList<DrumVoice> solo = StepPatterns.ToggleSolo(voices, 1);
        Assert.Equal([true, false, true], solo.Select(v => v.Mute));
        Assert.Equal([false, false, false], StepPatterns.ToggleSolo(solo, 1).Select(v => v.Mute));
    }

    [Fact]
    public void A_strum_is_read_as_bars_and_the_grid_follows_the_steps_and_the_meter()
    {
        (IReadOnlyList<string> bars, string? error) = StepPatterns.ParseStrum("D...D...D.u.D.u.|D.D.", 16);
        Assert.Null(error);
        Assert.Equal(["D...D...D.u.D.u.", "D.D.D.D.D.D.D.D."], bars);
        Assert.Equal(["D...D...", "U...U..."], StepPatterns.ParseStrum("D...D...U...U...", 8).Bars);   // two whole bars of 8
        Assert.NotNull(StepPatterns.ParseStrum("D..Q", 16).Error);
        Assert.Equal("D...|U...", StepPatterns.FormatStrum(["D...", "U..."]));
        Assert.Equal(16, StepPatterns.StepsOfBlock(null, 4));
        Assert.Equal(12, StepPatterns.StepsOfBlock(string.Empty, 3));
        Assert.Equal(8, StepPatterns.StepsOfBlock("8", 4));
        Assert.Equal(64, StepPatterns.StepsOfBlock("200", 4));
    }

    [Fact]
    public void The_grid_writes_the_pattern_bare_and_the_song_reads_it_back()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        SpecData spec = SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
        const string Song = "composition \"d\" { ample 1  tempo 100  master-seed 1 }\ndrums kit at 1 for 4 {\n  pattern kick:x...x...x...x... snare:....x.......x...\n}\n";
        string? written = null;
        RunSta(() =>
        {
            AmpleDocument doc = Parser.Parse(Song, spec);
            FrameworkElement grid = StepEditors.Drums(doc.Blocks[0].Parameters.Single(p => p.Name == "pattern").Value, 16, 4, t => written = t);
            Button cell = Find<Button>(grid).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "snare step 1");
            cell.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        });
        Assert.Equal("kick:x...x...x...x... snare:x...x.......x...", written);
        (string? text, string? error) = BlockGraph.WithParameter(Parser.Parse(Song, spec), Song, "kit", "pattern", written!);
        Assert.Null(error);
        Assert.Equal(written, Parser.Parse(text!, spec).Blocks[0].Parameters.Last(p => p.Name == "pattern").Value);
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
