using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;

namespace Ample.Serendipity.Tests;

/// <summary>The spectrum axis of the native drum voice editor: tick lines as in the web, labels of at least 12 px that keep their descenders inside the plot.</summary>
public sealed class DrumVoiceAxisTests
{
    private static IEnumerable<DependencyObject> All(DependencyObject root)
    {
        yield return root;
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject d)
            {
                foreach (DependencyObject inner in All(d)) yield return inner;
            }
        }
    }

    [Fact]
    public void The_spectrum_has_tick_lines_and_readable_labels_that_are_not_cut()
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try
            {
                Border frame = DrumVoiceWindow.Spectrum(Ample.Audio.Voice.DrumVoice.Render(Ample.Audio.Voice.DrumVoice.Presets["808-kick"], 127, 44100, 1), "kick");
                frame.Measure(new Size(700, 200));
                frame.Arrange(new Rect(0, 0, 700, 92));
                List<DependencyObject> parts = [.. All(frame)];
                Assert.Equal(4, parts.OfType<Line>().Count());   // the floor and three ticks
                List<TextBlock> labels = [.. parts.OfType<TextBlock>()];
                Assert.Equal(5, labels.Count);
                foreach (TextBlock label in labels)
                {
                    Assert.True(label.FontSize >= 12, label.Text);
                    Assert.True(label.Opacity >= 0.85, label.Text);
                    TextBlock probe = new() { Text = "Agjpqy", FontSize = label.FontSize };   // the descender rule of the owner
                    probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    double top = Canvas.GetTop(label) is double t && !double.IsNaN(t) ? t : 0;
                    Assert.True(top + probe.DesiredSize.Height <= 90, $"{label.Text}: {top} + {probe.DesiredSize.Height}");
                }
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }
}
