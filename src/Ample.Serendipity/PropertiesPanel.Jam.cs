using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity;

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
    internal Window JamWindow(SongDocument song, string name, string parameter) => JamWindowFor(song, name, parameter, Window.GetWindow(this));

    /// <summary>The Jam window of a Notes property, also opened from the card of the component on the board (F5.1).</summary>
    /// <param name="song">The song.</param>
    /// <param name="name">The block.</param>
    /// <param name="parameter">The Notes property.</param>
    /// <param name="owner">The window it belongs to.</param>
    /// <returns>The window (not shown yet).</returns>
    internal static Window JamWindowFor(SongDocument song, string name, string parameter, Window? owner)
    {
        string value = song.Parsed?.Blocks.FirstOrDefault(b => b.Name == name)?.Parameters.LastOrDefault(p => p.Name == parameter)?.Value.Trim() ?? string.Empty;
        PianoRollView roll = new();
        roll.Show(value.Trim('"'), RollBars.Of(song.Parsed?.Project, song.Parsed?.Blocks.FirstOrDefault(b => b.Name == name)), 4);
        roll.NotesChanged += text => song.SetParameter(name, parameter, "\"" + text + "\"");
        return new Window
        {
            Title = "AMPLE Jam · " + name + " · " + parameter,
            Width = 900,
            Height = 460,
            Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = roll,
        };
    }
}
