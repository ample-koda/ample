using System.IO;
using System.Windows;
using System.Windows.Controls;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The waveform of a clip in the arrangement is read from the right seconds of its block's take: a placed block is made from its first part
/// (BuildEngine.TakeStartBar), so a block at bar 13 shows its take from 0 s, not from the seconds of bar 13 of the song (which its take does not have).
/// </summary>
public sealed class ClipWaveTimeTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    // 120 BPM in 4/4: a bar is 2 seconds
    private const string Song =
        "composition \"s\" { ample 2 tempo 120 master-seed 1 }\n\n"
        + "midi-clip hook at 13 for 8 {\n  notes 1:0:1:60:100\n}\n\n"
        + "synth lead at 13 for 8 {\n  from hook.notes -> notes\n}\n\n"
        + "synth pads at 1 for 32 {\n  from hook.notes -> notes\n}\n\n"
        + "synth twice at 5 for 4, 13 for 4 {\n  from hook.notes -> notes\n}\n\n"
        + "mixer mix {\n  from lead.audio -> audio1\n  from pads.audio -> audio2\n  from twice.audio -> audio3\n}\n\n"
        + "reverb late at 9 for 4 {\n  from mix.audio -> audio\n}\n\n"
        + "master out {\n  from late.audio -> audio\n}\n";

    [Theory]
    [InlineData(13, 8, 13, 0, 16)]     // a block placed at bar 13: its take starts with the clip
    [InlineData(1, 32, 1, 0, 64)]      // placed at bar 1: the take and the song agree
    [InlineData(13, 4, 5, 16, 24)]     // the second part of a block whose take starts at bar 5
    [InlineData(9, 4, 1, 16, 24)]      // a block on the song's time: bar 9 is 16 s into its take
    [InlineData(3, 4, 5, -4, 4)]       // a start dragged before the take: the first 4 s have no sound
    public void A_clip_shows_the_seconds_of_its_take_from_where_the_take_starts(int soundAt, int length, int takeStart, double from, double to)
    {
        Assert.Equal((from, to), TimelineView.ClipWaveSpan(soundAt, length, takeStart, 2.0));
    }

    [Fact]
    public void The_arrangement_reads_each_clip_from_its_own_take()
    {
        Exception? failed = null;
        WpfThread.Run(() =>
        {
            try
            {
                TimelineView view = new() { Width = 1600, Height = 600 };
                view.Show(Parser.Parse(Song, Spec, new ParseOptions { RequireProjectLine = false }));
                Grid host = new() { Width = 1600, Height = 600 };
                host.Children.Add(view);
                host.Measure(new Size(1600, 600));
                host.Arrange(new Rect(0, 0, 1600, 600));
                WavePeaks take = new(new float[64], new float[64], 16);
                view.SetWaveforms(new Dictionary<string, WavePeaks> { ["lead"] = take }, 120);
                Assert.Equal((0.0, 16.0), view.ClipWaveSeconds(Lane(view, "lead"), 0));
                Assert.Equal((0.0, 8.0), view.ClipWaveSeconds(Lane(view, "twice"), 0));
                Assert.Equal((16.0, 24.0), view.ClipWaveSeconds(Lane(view, "twice"), 1));
                Assert.Equal((0.0, 64.0), view.ClipWaveSeconds(Lane(view, "pads"), 0));
                Assert.Equal((16.0, 24.0), view.ClipWaveSeconds(Lane(view, "late"), 0));
            }
            catch (Exception ex)
            {
                failed = ex;
            }
        });
        Assert.Null(failed);
    }

    private static int Lane(TimelineView view, string block)
    {
        for (int i = 0; view.LaneName(i) is { } name; i++)
        {
            if (name == block) return i;
        }

        throw new InvalidOperationException($"no lane {block}");
    }
}
