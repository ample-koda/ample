using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>
/// The strip above a piano roll that shows computed notes (a pipeline, a melody, chords): where they come from, and the buttons that turn them into notes that can be
/// edited, as the banner of the web's roll (Make editable, Bake resulting notes, Write as notes). Hidden for a clip of plain notes.
/// </summary>
public sealed class RollBakeBar : Border
{
    private readonly TextBlock what = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) };
    private readonly Button editable = Make("Make editable");
    private readonly Button bake = Make("Bake resulting notes");
    private readonly Button melody = Make("Melody editor…");
    private string? block;
    private ClipNotesSource source;

    /// <summary>Makes the strip (hidden until <see cref="Show"/> gives it a clip).</summary>
    public RollBakeBar()
    {
        Visibility = Visibility.Collapsed;
        Padding = new Thickness(10, 5, 6, 5);
        BorderThickness = new Thickness(0, 0, 0, 1);
        SetResourceReference(BackgroundProperty, "Panel");
        SetResourceReference(BorderBrushProperty, "Line");
        what.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        System.Windows.Automation.AutomationProperties.SetName(this, "Computed notes");
        DockPanel row = new() { LastChildFill = true };
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(melody);
        buttons.Children.Add(bake);
        buttons.Children.Add(editable);
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        row.Children.Add(what);
        Child = row;
        editable.Click += (_, _) => { if (block is not null) MakeEditable?.Invoke(block, source); };
        bake.Click += (_, _) => { if (block is not null) Bake?.Invoke(block); };
        melody.Click += (_, _) => { if (block is not null) MelodyEditor?.Invoke(block); };
    }

    /// <summary>Raised for Make editable (a pipeline: plain notes; a melody or chords: written out as notes) with the clip and where its notes come from.</summary>
    public event Action<string, ClipNotesSource>? MakeEditable;

    /// <summary>Raised for Bake resulting notes (a pipeline only) with the clip.</summary>
    public event Action<string>? Bake;

    /// <summary>Raised for the melody editor (a melody or chords) with the clip.</summary>
    public event Action<string>? MelodyEditor;

    /// <summary>Gets the clip the strip is about, or null when it is hidden.</summary>
    public string? Block => block;

    /// <summary>Shows the strip for a clip, or hides it.</summary>
    /// <param name="clip">The clip, or null to hide.</param>
    /// <param name="kind">Where its notes come from.</param>
    /// <param name="line">The line it is written with ("melody", "chords") for a written clip.</param>
    /// <param name="readOnly">True when the song cannot be changed (the buttons are off).</param>
    public void Show(string? clip, ClipNotesSource kind, string? line, bool readOnly)
    {
        if (clip is null || kind == ClipNotesSource.None)
        {
            block = null;
            Visibility = Visibility.Collapsed;
            return;
        }

        block = clip;
        source = kind;
        Visibility = Visibility.Visible;
        if (kind == ClipNotesSource.Pipeline)
        {
            what.Text = $"{clip}: notes made by a pipeline, read-only.";
            editable.Content = "Make editable";
            editable.ToolTip = "Turn the pipeline into plain notes you can edit (one change; Undo brings the pipeline back)";
            bake.Visibility = Visibility.Visible;
            melody.Visibility = Visibility.Collapsed;
        }
        else
        {
            what.Text = $"{clip}: written with {line}, read-only.";
            editable.Content = "Write as notes";
            editable.ToolTip = $"Write the clip out as the notes it plays; the {line} line is removed (one change; Undo brings it back)";
            bake.Visibility = Visibility.Collapsed;
            melody.Visibility = Visibility.Visible;
        }

        System.Windows.Automation.AutomationProperties.SetName(editable, (string)editable.Content);
        editable.IsEnabled = bake.IsEnabled = !readOnly;
    }

    private static Button Make(string text)
    {
        Button button = new() { Content = text, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 2, 10, 2), Focusable = false };
        System.Windows.Automation.AutomationProperties.SetName(button, text);
        if (text == "Bake resulting notes") button.ToolTip = "Store these notes, signed: the clip stops changing";
        return button;
    }
}
