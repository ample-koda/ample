using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Ample.Docs;
using Ample.Language;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The time of one frame of the arrangement and the roll while a song plays: the playhead moves and the view lays itself out (perf review #12). Public API only, so
/// the same file measures the code before the playhead layer. It prints the numbers and checks nothing more: the rule is in PlayheadLayerTests.
/// </summary>
public sealed class PlayheadFrameTimeTests(ITestOutputHelper output)
{
    private const int Frames = 240;
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    /// <summary>A song of 50 midi-clips, each on its own lane over 16 bars (a clip with its name, and the name and type in the header).</summary>
    internal static string FiftyLanes()
    {
        StringBuilder song = new("composition \"t\" { ample 1 tempo 120 master-seed 1 }\n\n");
        for (int i = 1; i <= 50; i++)
        {
            song.Append("midi-clip lane").Append(i).Append(" at 1 for 16 {\n  notes 1:0:1:60:96 1:2:1:64:96\n}\n");
        }

        return song.ToString();
    }

    /// <summary>A roll of 16 bars with 1,024 notes (a 16th each over two octaves).</summary>
    internal static string ManyNotes()
    {
        StringBuilder notes = new();
        for (int i = 0; i < 1024; i++)
        {
            int bar = 1 + (i / 64), step = i % 64;
            notes.Append(string.Create(CultureInfo.InvariantCulture, $"{bar}:{step % 16 * 0.25}:0.25:{48 + (step % 24)}:96 "));
        }

        return notes.ToString().Trim();
    }

    internal static TimelineView Timeline(double width, double height)
    {
        AmpleDocument doc = Parser.Parse(FiftyLanes(), Spec, new ParseOptions { RequireProjectLine = false });
        TimelineView view = new() { Width = width, Height = height };
        view.Show(doc);
        Lay(view, width, height);
        return view;
    }

    internal static PianoRollView Roll(double width, double height)
    {
        PianoRollView roll = new() { Width = width, Height = height };
        roll.Show(ManyNotes(), 4, 16);
        Lay(roll, width, height);
        return roll;
    }

    private static void Lay(FrameworkElement view, double width, double height)
    {
        Grid host = new() { Width = width, Height = height };
        host.Children.Add(view);
        host.Measure(new Size(width, height));
        host.Arrange(new Rect(0, 0, width, height));
        host.UpdateLayout();
    }

    /// <summary>Moves the playhead over the frames (a 60 Hz screen at 120 bpm moves it 1/120 bar) and gives the median time of a frame in milliseconds.</summary>
    internal static double FrameMs(Action<double?> setBar, UIElement view)
    {
        List<double> times = [];
        Stopwatch clock = new();
        for (int f = 0; f < Frames; f++)
        {
            clock.Restart();
            setBar(1 + (f / 120.0));
            view.UpdateLayout();
            times.Add(clock.Elapsed.TotalMilliseconds);
        }

        times.Sort();
        return times[times.Count / 2];
    }

    private static void Sta(Action work)
    {
        Exception? failed = null;
        WpfThread.Run(() => { try { work(); } catch (Exception ex) { failed = ex; } });
        Assert.Null(failed);
    }

    [Fact]
    public void A_frame_of_the_arrangement_of_50_lanes_and_of_the_roll_while_playing_is_measured()
    {
        Sta(() =>
        {
            TimelineView timeline = Timeline(1600, 1000);
            double arrangement = FrameMs(timeline.SetPlayBar, timeline);
            PianoRollView roll = Roll(1600, 900);
            double rolled = FrameMs(roll.SetPlayBar, roll);
            output.WriteLine($"PERF-PLAYHEAD arrangement 50 lanes: {arrangement:0.000} ms per frame; roll 1024 notes: {rolled:0.000} ms per frame (median of {Frames})");
            Assert.True(arrangement > 0 && rolled > 0);
        });
    }
}
