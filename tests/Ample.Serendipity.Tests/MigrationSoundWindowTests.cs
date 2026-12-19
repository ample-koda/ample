using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Ample.Audio.Engine;

namespace Ample.Serendipity.Tests;

/// <summary>The migration dialog with stand-in renders: the full analysis lights up the bars that differ and lists each block, a tick is the block's choice.</summary>
public sealed class MigrationSoundWindowTests
{
    private static readonly SoundChange Rule = SoundChanges.All.Single(c => c.Key == "AmpleVersions.FloatByTypeFrom");

    // 16 bars of 4 frames; the new song differs in bar 3 only
    private static byte[] Song(bool changed)
    {
        float[] frames = [.. Enumerable.Range(0, 64).Select(i => 0.25f * (i % 2))];
        if (changed) frames[9] = 0.75f;
        return FloatTake.Encode(frames, null, 8000);
    }

    private static MigrationSoundActions Actions(List<IReadOnlySet<string>> asked) => new(
        16,
        4,
        (blocks, from, to, token) => Task.FromResult<(byte[]?, byte[]?, string)>((Song(false), Song(true), string.Empty)),
        (blocks, token) =>
        {
            asked.Add(blocks);
            (string, FloatMigrationReport.Difference?, string)[] each =
                [("fx", new FloatMigrationReport.Difference(-6, -20, 64), string.Empty), ("pad", null, "pad could not be built (failed).")];
            return Task.FromResult(new MigrationAnalysis(Song(false), Song(true), each, string.Empty));
        });

    private static T Named<T>(DependencyObject root, string name)
        where T : FrameworkElement =>
        Descendants(root).OfType<T>().Single(e => AutomationProperties.GetName(e) == name);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject d) continue;
            yield return d;
            foreach (DependencyObject below in Descendants(d)) yield return below;
        }
    }

    [Fact]
    public void The_full_analysis_lights_up_the_bars_that_differ_and_lists_each_block()
    {
        WpfThread.Run(() =>
        {
            List<IReadOnlySet<string>> asked = [];
            (SoundChange, SoundChangeHit)[] rows = [(Rule, new("fx", 9, true, "a")), (Rule, new("pad", 14, false, "b"))];
            MigrationSoundWindow window = new(rows, 4, Actions(asked));
            try
            {
                MigrationStrip strip = Named<MigrationStrip>(window, "Bars of the song");
                Assert.Equal((16, 1, 8), (strip.Bars, strip.From, strip.To));   // the first 8 bars by default
                Assert.True(Named<RadioButton>(window, "Keep old sound for fx").IsChecked);   // the default keeps the old sound
                Assert.Empty(window.NewSound);
                Named<RadioButton>(window, "New sound for fx").IsChecked = true;
                Assert.Equal(["fx"], window.NewSound);
                Named<Button>(window, "Full analysis").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                WpfThread.PumpUntil(() => strip.Known.Length == 16, leastMs: 0, limitMs: 10_000);
                Assert.Equal(["fx"], Assert.Single(asked));   // the ticked block, not every listed one
                Assert.Equal([2], strip.Known.Select((k, i) => (k, i)).Where(x => x.k is { } p && MigrationSoundInfo.Differs(p)).Select(x => x.i));
                strip.Click(3);
                Assert.Equal((3, 3), (strip.From, strip.To));   // a click on the lit bar picks it for the A/B
                Assert.Equal("3", Named<TextBox>(window, "First bar").Text);
                Assert.NotNull(strip.Peaks);
                string text = string.Join("\n", Descendants(window).OfType<TextBlock>().Select(t => t.Text));
                Assert.Contains("Different in bar 3.", text, StringComparison.Ordinal);
                Assert.Contains("Compared: your choices, new sound for fx; the others keep the old sound.", text, StringComparison.Ordinal);
                Assert.Contains("fx (its own take)\n-6.0 dBFS\n-20.0 dBFS\nMay be audible", text, StringComparison.Ordinal);
                Assert.Contains("pad (its own take)\npad could not be built (failed).", text, StringComparison.Ordinal);
                Named<RadioButton>(window, "Keep old sound for fx").IsChecked = true;
                Assert.Empty(window.NewSound);
                Assert.Contains(Descendants(window).OfType<TextBlock>(), t => t.Text.EndsWith("(the choices changed after it)", StringComparison.Ordinal));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Without_the_new_sound_there_is_nothing_to_tick_and_no_comparison()
    {
        WpfThread.Run(() =>
        {
            MigrationSoundWindow window = new([(Rule, new("fx", 9, true, "a"))], 4, null);
            try
            {
                Assert.Empty(Descendants(window).OfType<RadioButton>());
                Assert.Empty(Descendants(window).OfType<MigrationStrip>());
                Assert.Contains(Descendants(window).OfType<TextBlock>(), t => t.Text == "Every block keeps the old sound.");
            }
            finally
            {
                window.Close();
            }
        });
    }
}
