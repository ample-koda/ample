using System.IO;
using System.Windows;
using System.Windows.Media;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The description pane of the properties shows its whole text at 100, 125 and 150 % display scaling (owner rule: text is never cut).</summary>
public sealed class DescriptionPaneScalingTests
{
    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    public void The_midi_clip_description_is_not_cut_at_this_scaling(double scale)
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try
            {
                SpecData spec = LoadSpec();
                PropertiesPanel panel = new();
                VisualTreeHelper.SetRootDpi(panel, new DpiScale(scale, scale));
                panel.Show(new BlockNode { Type = "midi-clip", Name = "chords" }, spec, null);
                panel.Measure(new Size(300, 820));
                panel.Arrange(new Rect(0, 0, 300, 820));
                panel.UpdateLayout();
                Assert.Equal(0, panel.DescriptionCutOff, 1);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }
}
