using System.Windows;
using System.Windows.Controls;

namespace Ample.Stairway;

/// <summary>F5: the AMPLE Jam button of a Notes property of a component (web jamButton): the notes are drawn on a roll in a window of their own.</summary>
public sealed partial class PropertiesPanel
{
    private bool IsJam(string parameter) =>
        component?.Properties.Any(p => p.Name == parameter && p.Editor == "jam" && p.Type.TrimEnd('?') == "Notes") == true;

    private FrameworkElement WithJamButton(FrameworkElement editor, SongDocument song, string name, string parameter)
    {
        DockPanel line = new();
        Button button = JamButton(song, name, parameter);
        DockPanel.SetDock(button, Dock.Right);
        line.Children.Add(button);
        line.Children.Add(editor);
        return line;
    }

    private Button JamButton(SongDocument song, string name, string parameter)
    {
        Button button = new() { Content = "AMPLE Jam · " + parameter, Margin = new Thickness(2), Padding = new Thickness(6, 1, 6, 1), ToolTip = "Draw the notes of " + parameter + " on a roll" };
        System.Windows.Automation.AutomationProperties.SetName(button, "AMPLE Jam " + parameter);
        button.Click += (_, _) => JamWindow(song, name, parameter).Show();
        return button;
    }

    /// <summary>The window with the roll of one Notes property; every finished gesture is one change of the song.</summary>
    internal Window JamWindow(SongDocument song, string name, string parameter)
    {
        string value = song.Parsed?.Blocks.FirstOrDefault(b => b.Name == name)?.Parameters.LastOrDefault(p => p.Name == parameter)?.Value.Trim() ?? string.Empty;
        PianoRollView roll = new();
        roll.Show(value.Trim('"'), song.Parsed?.Project?.BeatsPerBar ?? 4, 4);
        roll.NotesChanged += text => song.SetParameter(name, parameter, "\"" + text + "\"");
        return new Window
        {
            Title = "AMPLE Jam · " + name + " · " + parameter,
            Width = 900,
            Height = 460,
            Owner = Window.GetWindow(this),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = roll,
        };
    }
}
