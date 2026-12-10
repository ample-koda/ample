using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Ample.Serendipity;

/// <summary>The loop switch of a midi-clip: lit while the clip repeats its part; the text field next to it takes a number of times or "until N".</summary>
public sealed partial class PropertiesPanel
{
    // not written: chords repeat, melody and notes play once
    private bool LoopLit(string value) =>
        value.Trim().Trim('"') is { Length: > 0 } text ? text != "off" : written.ContainsKey("chords") && !written.ContainsKey("melody") && !written.ContainsKey("notes");

    private FrameworkElement WithLoopSwitch(FrameworkElement editor, SongDocument song, string name, string value)
    {
        ToggleButton sw = new() { Content = "Loop", Template = Skin.Lit(), IsChecked = LoopLit(value), MinWidth = 56, Margin = new Thickness(2), ToolTip = "Repeat in the clip" };
        System.Windows.Automation.AutomationProperties.SetName(sw, "Loop");
        sw.Click += (_, _) => song.SetParameter(name, "loop", sw.IsChecked == true ? "on" : "off");
        DockPanel line = new();
        DockPanel.SetDock(sw, Dock.Left);
        line.Children.Add(sw);
        line.Children.Add(editor);
        return line;
    }
}
