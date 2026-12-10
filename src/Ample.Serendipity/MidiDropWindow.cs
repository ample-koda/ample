using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>What the person chose for a dropped MIDI file.</summary>
/// <param name="Convert">True: make a new song; false: import it into the open song as blocks.</param>
/// <param name="Name">The name of the new song.</param>
public sealed record MidiDropChoice(bool Convert, string Name);

/// <summary>The wizard of a dropped MIDI file: convert it to a new amplet (the default), or import it into the open song.</summary>
public sealed class MidiDropWindow : Window
{
    private readonly RadioButton convert = new() { GroupName = "what", IsChecked = true, Margin = new Thickness(0, 8, 0, 4) };
    private readonly TextBox name = new() { Margin = new Thickness(20, 0, 0, 8), Padding = new Thickness(4, 2, 4, 2) };

    private MidiDropWindow(string file, MidiImportInfo info, string? song)
    {
        Title = "Convert to amplet";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Back");
        name.Text = MidiConvert.SafeName(System.IO.Path.GetFileNameWithoutExtension(file));
        System.Windows.Automation.AutomationProperties.SetName(name, "Name of the new song");

        StackPanel body = new() { Margin = new Thickness(16) };
        int playing = info.Tracks.Count(t => t.HasNotes);
        body.Children.Add(Line($"{file}: {DryRunPlan.Counted(playing, "track")}, {DryRunPlan.Counted(info.Bars, "bar")}, {info.Tempo:0.##} BPM, {info.MeterTop}/{info.MeterBottom}"));
        convert.Content = Line("Convert to a new amplet");
        body.Children.Add(convert);
        body.Children.Add(name);
        body.Children.Add(Line("All notes, instruments, drums, controllers and tempo changes, played with General MIDI sounds (the MuseScore SoundFont) through a mixer and a master.", 20));
        RadioButton import = new() { GroupName = "what", Margin = new Thickness(0, 12, 0, 4), IsEnabled = song is not null };
        import.Content = Line(song is null ? "Import as blocks (open a song first)" : "Import as blocks into " + song);
        body.Children.Add(import);
        convert.Checked += (_, _) => name.IsEnabled = true;
        import.Checked += (_, _) => name.IsEnabled = false;

        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        Button ok = new() { Content = "OK", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 2, 8, 2) };
        ok.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(ok);
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, MinWidth = 80, Padding = new Thickness(8, 2, 8, 2) });
        body.Children.Add(buttons);
        Content = body;
    }

    /// <summary>Asks; null when cancelled.</summary>
    /// <param name="owner">The window.</param>
    /// <param name="file">The file name.</param>
    /// <param name="info">What the file holds.</param>
    /// <param name="song">The open song, or null.</param>
    /// <returns>The choice.</returns>
    public static MidiDropChoice? Ask(Window owner, string file, MidiImportInfo info, string? song)
    {
        MidiDropWindow window = new(file, info, song) { Owner = owner };
        return window.ShowDialog() == true ? new MidiDropChoice(window.convert.IsChecked == true, window.name.Text) : null;
    }

    private static TextBlock Line(string text, double indent = 0)
    {
        TextBlock line = new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(indent, 0, 0, 0) };
        line.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        return line;
    }
}
