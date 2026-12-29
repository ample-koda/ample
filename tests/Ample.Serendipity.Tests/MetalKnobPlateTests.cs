using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ample.Serendipity.Tests;

/// <summary>The turned knobs of AMPLE Metal stand in for the sliders of the first values of a block: what the slider could, the knob can.</summary>
public sealed class MetalKnobPlateTests
{
    private const string Song = "composition \"plate\" { ample 3  tempo 120  master-seed 1 }\n\ntremolo t {\n  rate 4\n}\n";

    [Fact]
    public async Task A_knob_of_the_plate_learns_a_midi_control_as_its_slider_does()
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-plate-" + Guid.NewGuid().ToString("N")[..8]);
        using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
        WpfThread.Run(() =>
        {
            using InTheme _ = new(StudioTheme.Metal);
            SongDocument doc = new(session, Path.Combine(project, "plate.amplet"), Song);
            WpfThread.PumpUntilChecked(doc);
            PropertiesPanel panel = new();
            Window window = new() { Width = 400, Height = 700, Content = panel };
            window.Show();
            panel.ShowChecked(doc.Parsed!.Blocks.First(b => b.Name == "t"), doc.Spec, doc);
            List<KnobControl> knobs = [.. Find(panel)];
            Assert.NotEmpty(knobs);
            Assert.All(knobs, knob => Assert.True(SongLearn.Owns(knob, Key.L, ModifierKeys.None)));
        });
    }

    [Fact]
    public async Task A_value_the_block_works_out_itself_and_the_ticks_of_a_clip_are_no_knobs()
    {
        const string Clip = "composition \"plate\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip n at 1 for 4 {\n  notes 1:0:1:60:90\n}\n\nmidi-clip bent at 1 for 4 {\n  bend_range 12\n}\n";
        string project = Path.Combine(Path.GetTempPath(), "ample-plate-" + Guid.NewGuid().ToString("N")[..8]);
        using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
        WpfThread.Run(() =>
        {
            using InTheme _ = new(StudioTheme.Metal);
            SongDocument doc = new(session, Path.Combine(project, "clip.amplet"), Clip);
            WpfThread.PumpUntilChecked(doc);
            string[] Knobs(string block, out string range)
            {
                PropertiesPanel panel = new();
                Window window = new() { Width = 400, Height = 700, Content = panel, ShowActivated = false };
                window.Show();
                panel.ShowChecked(doc.Parsed!.Blocks.First(b => b.Name == block), doc.Spec, doc);
                range = Boxes(panel).Single(b => AutomationProperties.GetName(b) == "bend_range value").Text;
                string[] names = [.. Find(panel).Select(AutomationProperties.GetName)];
                window.Close();
                return names;
            }

            Assert.Equal(["bars"], Knobs("n", out string unset));
            Assert.Equal(string.Empty, unset);   // it is 2 then, not the least of its range
            Assert.Equal(["bars", "bend_range"], Knobs("bent", out string written));
            Assert.Equal("12", written);
        });
    }

    private static IEnumerable<TextBox> Boxes(DependencyObject root) =>
        LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().SelectMany(c => c is TextBox box ? [box] : Boxes(c));

    private static IEnumerable<KnobControl> Find(DependencyObject root)
    {
        foreach (DependencyObject child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is KnobControl knob) yield return knob;
            foreach (KnobControl inner in Find(child)) yield return inner;
        }
    }
}
