using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Ample.Audio.Engine;
using Ample.Tracker.Foundations;

namespace Ample.Serendipity.Tracker;

/// <summary>What the panel of an FM sound does with a change. Each answers whether it was written.</summary>
/// <param name="Change">Writes one value: the field, the value and words for the step of Undo.</param>
/// <param name="Connect">Sets how the operators are joined.</param>
/// <param name="Replace">Puts another sound in the place of this one.</param>
/// <param name="Grows">Whether the sound can go from two operators to four.</param>
public sealed record OplPanelActions(Func<string, int, string, Task<bool>> Change, Func<string, Task<bool>> Connect, Func<OplPatch, string, Task<bool>> Replace, bool Grows);

/// <summary>Whose sound the panel shows, for MIDI Learn.</summary>
/// <param name="Key">What it is; with another one the dials belong to another sound.</param>
/// <param name="TargetOf">The target of a field.</param>
/// <param name="Refused">Gives why it cannot be changed now, or null.</param>
/// <param name="Change">Writes one value of this sound, as <see cref="OplPanelActions"/> does for the one that is chosen.</param>
public sealed record OplLearn(string Key, Func<string, LearnTarget> TargetOf, Func<string?>? Refused, Func<string, int, string, Task<bool>> Change);

/// <summary>The dials of an FM sound: a wave, an envelope and the rest per operator, how the operators are joined, and the bytes to copy and paste. One control for the
/// sample panel of a tracker and for the opl block of a song. The twin of web/app/tracker/panel-opl.js.</summary>
public sealed class OplPatchPanel : StackPanel
{
    /// <summary>The eight waves of the chip, in the order of its register.</summary>
    internal static readonly IReadOnlyList<string> Waves =
        ["sine", "half sine", "full sine", "quarter sine", "double sine", "double full sine", "square", "exponential saw"];

    private static readonly string[] Parts = ["modulator", "carrier", "modulator2", "carrier2"];

    private readonly OplPanelActions actions;
    private readonly ComboBox joined = new() { MinWidth = 110 };
    private readonly TextBox bytes = new() { MinWidth = 260, FontFamily = new FontFamily("Cascadia Mono, Consolas"), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock wrong = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };
    private readonly Button paste;
    private readonly StackPanel body = new();
    private readonly Dictionary<string, TrackerDial> dials = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ListBox> waves = new(StringComparer.Ordinal);
    private OplPatch? patch;
    private bool editable;
    private bool? four;
    private bool filling;
    private string? learned;   // whose sound the dials learn now

    /// <summary>Initializes a new instance of the <see cref="OplPatchPanel"/> class.</summary>
    /// <param name="actions">What a change does.</param>
    public OplPatchPanel(OplPanelActions actions)
    {
        this.actions = actions ?? throw new ArgumentNullException(nameof(actions));
        AutomationProperties.SetName(this, "FM sound");
        AutomationProperties.SetName(joined, "Connection");
        joined.ToolTip = "How the operators are joined: fm lets one bend the next, add lets both be heard";
        joined.SelectionChanged += (_, _) => { if (!filling && joined.SelectedItem is string word) _ = OrBackAsync(actions.Connect(word)); };
        AutomationProperties.SetName(bytes, "Bytes of the sound");
        bytes.ToolTip = "12 bytes, or 24 for four operators";
        bytes.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) _ = TakeAsync(bytes.Text);
            else if (e.Key == Key.Escape) Again();
            else return;
            e.Handled = true;
        };
        bytes.LostKeyboardFocus += (_, _) => Again();
        wrong.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        AutomationProperties.SetLiveSetting(wrong, AutomationLiveSetting.Assertive);
        paste = TrackerView.Tool("Paste", "Paste the bytes", "Takes the sound that is on the clipboard as 12 or 24 bytes", () => _ = PasteAsync());
        Children.Add(Row(new TextBlock { Text = "Connection", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) }, joined));
        Children.Add(body);
        Children.Add(new TextBlock { Text = "The bytes of the sound, as other programs write them.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 2) });
        Children.Add(Row(bytes, TrackerView.Tool("Copy", "Copy the bytes", "Puts the bytes on the clipboard", Copy), paste));
        Children.Add(wrong);
    }

    /// <summary>Gets the sound that is shown.</summary>
    public OplPatch? Patch => patch;

    /// <summary>Gets what is wrong with the bytes that were typed or pasted, or an empty text.</summary>
    internal string Problem => wrong.Text;

    /// <summary>Shows a sound.</summary>
    /// <param name="sound">The sound; null hides the panel.</param>
    /// <param name="canEdit">Whether it can be changed.</param>
    /// <param name="learn">Whose sound it is, for MIDI Learn; null leaves the dials as they are.</param>
    public void Show(OplPatch? sound, bool canEdit, OplLearn? learn = null)
    {
        Visibility = sound is null ? Visibility.Collapsed : Visibility.Visible;
        patch = sound;
        editable = canEdit;
        if (sound is null) return;
        filling = true;
        try
        {
            if (four != sound.FourOperators)
            {
                Build(sound.FourOperators);
                learned = null;
            }

            if (learn is not null && learned != learn.Key)
            {
                learned = learn.Key;
                foreach ((string name, TrackerDial dial) in dials) dial.Learn(learn.TargetOf(name), learn.Refused, v => learn.Change(name, v, name.Replace('-', ' ')));
            }

            joined.SelectedItem = OplPresets.ConnectionOf(sound);
            joined.IsEnabled = paste.IsEnabled = canEdit;
            bytes.IsReadOnly = !canEdit;
            if (!bytes.IsKeyboardFocused) bytes.Text = sound.ToHex();
            foreach ((string name, TrackerDial dial) in dials)
            {
                dial.Show(sound.Get(name));
                dial.IsEnabled = canEdit;
            }

            foreach ((string part, ListBox list) in waves)
            {
                list.SelectedIndex = sound.Get(part + "-wave");
                list.IsEnabled = canEdit;
            }
        }
        finally
        {
            filling = false;
        }
    }

    /// <summary>Takes bytes as text: a wrong text changes nothing and says why.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Whether the sound is now this one.</returns>
    internal async Task<bool> TakeAsync(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (patch is not { } now || !editable) return false;
        string given = text.Trim();
        bool hex = given.Length > 0 && given.All(c => char.IsAsciiHexDigit(c) || c is ' ' or ',' or '\t');
        if (!hex || !OplPatch.TryParse(Encoding.ASCII.GetBytes(given), out OplPatch? next, out _) || next is null)
        {
            Say("This is not an FM sound: 12 or 24 bytes such as 21 31 4F 00 F2 D2 52 73 00 00 0C 00.");
            return false;
        }

        if (!actions.Grows && next.FourOperators != now.FourOperators)
        {
            Say("This sound has another number of operators than the sample.");
            return false;
        }

        Say(string.Empty);
        if (next.Equals(now)) return true;
        return await OrBackAsync(actions.Replace(next, "the bytes of the sound"));
    }

    /// <summary>One period of a wave for a picture.</summary>
    /// <param name="wave">The wave, 0 to 7.</param>
    /// <param name="x">The place, 0 to 1.</param>
    /// <returns>From -1 to 1.</returns>
    internal static double Wave(int wave, double x)
    {
        double p = Math.Clamp(x, 0, 1), sine = Math.Sin(2 * Math.PI * p), twice = Math.Sin(4 * Math.PI * p), fall = Math.Pow(2, -32 * Math.Min(p, 1 - p));
        bool first = p < 0.5;
        return wave switch
        {
            1 => first ? sine : 0,
            2 => Math.Abs(sine),
            3 => p % 0.5 < 0.25 ? Math.Abs(sine) : 0,
            4 => first ? twice : 0,
            5 => first ? Math.Abs(twice) : 0,
            6 => first ? 1 : -1,
            7 => first ? fall : -fall,
            _ => sine,
        };
    }

    private static WrapPanel Row(params UIElement[] parts)
    {
        WrapPanel row = new() { Margin = new Thickness(0, 2, 0, 2) };
        foreach (UIElement part in parts) row.Children.Add(part);
        return row;
    }

    private static TextBlock Title(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 2) };

    private static Polyline Picture(int wave)
    {
        PointCollection points = [.. Enumerable.Range(0, 73).Select(i => new Point(i / 2.0, 8 - (7 * Wave(wave, i / 72.0))))];
        points.Freeze();
        Polyline line = new() { Points = points, StrokeThickness = 1.4, Width = 37, Height = 17 };
        line.SetResourceReference(Shape.StrokeProperty, "Text");
        return line;
    }

    // a change that was refused: the boxes show the sound of the song again
    private async Task<bool> OrBackAsync(Task<bool> writing)
    {
        bool done = await writing;
        if (!done) Show(patch, editable);
        return done;
    }

    private void Again()
    {
        Say(string.Empty);
        bytes.Text = patch?.ToHex() ?? string.Empty;
    }

    private void Say(string text)
    {
        wrong.Text = text;
        wrong.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Build(bool wide)
    {
        four = wide;
        joined.ItemsSource = OplPresets.Connections.Where(word => actions.Grows || OplPresets.BitsOf(word).Four == wide).ToList();
        dials.Clear();
        waves.Clear();
        body.Children.Clear();
        for (int i = 0; i < (wide ? 4 : 2); i++)
        {
            string part = Parts[i], name = "Operator " + TrackerCells.Number(i + 1);
            body.Children.Add(Title(name));
            body.Children.Add(WavesOf(part, name));
            WrapPanel row = new();
            foreach (OplField field in OplPatch.Fields.Where(f => f.Name.StartsWith(part + "-", StringComparison.Ordinal) && f.Name != part + "-wave"))
            {
                string word = field.Name[(part.Length + 1)..];
                row.Children.Add(Dial(field, part + " " + word, word));
            }

            body.Children.Add(row);
        }

        body.Children.Add(Title("Both"));
        body.Children.Add(Row(Dial(OplPatch.Fields.First(f => f.Name == "feedback"), "both feedback", "feedback")));
    }

    private StackPanel Dial(OplField field, string label, string word)
    {
        TrackerDial dial = new(label, 0, field.Max, v => actions.Change(field.Name, v, label)) { ToolTip = field.Help };
        StackPanel cell = new() { Width = 74, Margin = new Thickness(0, 0, 4, 6) };
        cell.Children.Add(new TextBlock { Text = word, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = field.Help });
        cell.Children.Add(dial);
        dials[field.Name] = dial;
        return cell;
    }

    // the eight waves as a row of pictures
    private ListBox WavesOf(string part, string name)
    {
        ListBox list = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent, SelectionMode = SelectionMode.Single };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        FrameworkElementFactory row = new(typeof(WrapPanel));
        list.ItemsPanel = new ItemsPanelTemplate(row);
        AutomationProperties.SetName(list, name + " wave");
        for (int i = 0; i < Waves.Count; i++)
        {
            ListBoxItem item = new() { Content = Picture(i), ToolTip = Waves[i], Padding = new Thickness(3) };
            AutomationProperties.SetName(item, Waves[i]);
            list.Items.Add(item);
        }

        list.SelectionChanged += (_, _) =>
        {
            if (!filling && list.SelectedIndex >= 0) _ = OrBackAsync(actions.Change(part + "-wave", list.SelectedIndex, part + " wave"));
        };
        waves[part] = list;
        return list;
    }

    private void Copy()
    {
        if (patch is null) return;
        try
        {
            Clipboard.SetText(patch.ToHex());
        }
        catch (ExternalException)
        {
            Say("Another program holds the clipboard. Try again.");
        }
    }

    private async Task PasteAsync()
    {
        string text;
        try
        {
            text = Clipboard.GetText();
        }
        catch (ExternalException)
        {
            Say("Another program holds the clipboard. Try again.");
            return;
        }

        await TakeAsync(text);
    }
}
