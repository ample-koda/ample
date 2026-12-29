using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Ample.Serendipity;

/// <summary>The strip of tools in the bar above a piano roll: Draw, Paint, Delete, Slice, Select, Zoom and Play, one button each with an icon. The chosen tool is lit; the choice is one for all rolls.</summary>
internal static class RollToolStrip
{
    /// <summary>Makes the strip. It listens to the choice only while it is on screen.</summary>
    /// <returns>The strip.</returns>
    public static StackPanel Make()
    {
        StackPanel strip = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetAutomationId(strip, "RollTools");
        AutomationProperties.SetName(strip, "Piano roll tools");
        Dictionary<RollTool, ToggleButton> buttons = [];
        foreach (RollToolInfo info in RollGesture.Tools)
        {
            ToggleButton button = new()
            {
                Width = 26,
                Height = 22,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 1, 0),
                Focusable = false,
                Content = Icon(info),
            };
            AutomationProperties.SetName(button, info.Name);
            AutomationProperties.SetAutomationId(button, "RollTool" + info.Name);
            RollTool tool = info.Tool;
            button.Click += (_, _) =>
            {
                PianoRollView.ChooseTool(tool);
                Show(PianoRollView.ToolDefault);   // a click on the chosen tool does not unlight it
            };
            buttons[info.Tool] = button;
            strip.Children.Add(button);
        }

        void Show(RollTool chosen)
        {
            foreach ((RollTool tool, ToggleButton button) in buttons)
            {
                button.IsChecked = tool == chosen;
                if (tool == chosen)
                {
                    button.SetResourceReference(Control.ForegroundProperty, "Accent");   // the icon and the edge of the tool in use have the colour of the theme
                    button.SetResourceReference(Control.BorderBrushProperty, "Accent");
                }
                else
                {
                    button.ClearValue(Control.ForegroundProperty);
                    button.ClearValue(Control.BorderBrushProperty);
                }

                button.ToolTip = RollGesture.Tip(tool);   // the key may have been changed in the settings
            }
        }

        strip.Loaded += (_, _) =>
        {
            PianoRollView.ToolChosen -= Show;
            PianoRollView.ToolChosen += Show;
            Show(PianoRollView.ToolDefault);
        };
        strip.Unloaded += (_, _) => PianoRollView.ToolChosen -= Show;
        Show(PianoRollView.ToolDefault);
        return strip;
    }

    private static Path Icon(RollToolInfo info)
    {
        Path path = new()
        {
            Data = Geometry.Parse(info.Icon),
            StrokeThickness = 1.4,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 16,
            Height = 16,
            Stretch = Stretch.None,
            IsHitTestVisible = false,
        };
        Binding ink = new("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ToggleButton), 1) };
        path.SetBinding(Shape.StrokeProperty, ink);
        if (info.Tool is RollTool.Select) path.StrokeDashArray = [2, 1.5];
        return path;
    }
}
