using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Ample.Serendipity.Tests;

/// <summary>The row "Mixer track" in Properties says where a sound goes: a strip, straight to the master, or nowhere (issue 3228). @ample:route</summary>
public sealed class MixerTrackRowTests
{
    private const string Song = "composition \"n\" { ample 4  tempo 120  master-seed 1 }\n\n"
        + "drums beat at 1 for 4 {\n  pattern kick:x...x...x...x...\n}\n\n"
        + "drums lost at 1 for 4 {\n  pattern kick:x...x...x...x...\n}\n\n"
        + "master out {\n  from beat.audio -> audio\n}\n";

    private static ComboBox Row(PropertiesPanel panel, SongDocument doc, string block)
    {
        panel.ShowChecked(doc.Parsed!.Blocks.First(b => b.Name == block), doc.Spec, doc);
        return All(panel).OfType<ComboBox>().Single(c => AutomationProperties.GetName(c) == "Mixer track");
    }

    private static IEnumerable<DependencyObject> All(DependencyObject root) =>
        LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().SelectMany(c => All(c).Prepend(c));

    [Fact]
    public async Task A_sound_that_goes_straight_to_the_master_says_so_and_follows_its_cable()
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-track-" + Guid.NewGuid().ToString("N")[..8]);
        using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
        WpfThread.Run(() =>
        {
            SongDocument doc = new(session, Path.Combine(project, "track.amplet"), Song);
            WpfThread.PumpUntilChecked(doc);
            PropertiesPanel panel = new();
            Window win = new() { Width = 400, Height = 700, Content = panel };
            win.Show();
            StudioBehaviour.Attach(new StudioSettings());
            StudioBehaviour.Set("sound.connect", "on");   // the row is there for who has new sounds connected by themselves
            try
            {
                Assert.Equal("not connected", Row(panel, doc, "lost").SelectedItem);
                Assert.Equal("straight to the master", Row(panel, doc, "beat").SelectedItem);

                // the cable goes: the panel that shows the sound is made again, as what it says is another
                doc.RestoreText(doc.Text.Replace("  from beat.audio -> audio\n", string.Empty, StringComparison.Ordinal), "The cable is gone.");
                WpfThread.PumpUntilChecked(doc);
                Assert.Equal("not connected", Row(panel, doc, "beat").SelectedItem);
            }
            finally
            {
                StudioBehaviour.Attach(null);
                win.Close();
            }
        });
    }
}
