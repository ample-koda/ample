using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>What the person chose in the control chooser: steer with a control, take the control away, or nothing.</summary>
/// <param name="Steer">The control to steer with, or null.</param>
/// <param name="Disconnect">Whether the control is taken away.</param>
public sealed record ControlChoice(SongControl? Steer, bool Disconnect);

/// <summary>
/// The chooser of a control for a parameter (web control-choice.js): a list of the controls of the song, Steer, Disconnect (when one steers it now) and Cancel; Esc cancels.
/// </summary>
public sealed class ControlChoiceDialog : Window
{
    private readonly ComboBox list = new() { MinWidth = 280, Margin = new Thickness(0, 8, 0, 0) };
    private ControlChoice result = new(null, false);

    internal ControlChoiceDialog(string block, string parameter, IReadOnlyList<SongControl> controls, (string Block, string Output)? current)
    {
        Title = "Steer " + parameter;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        StackPanel root = new() { Margin = new Thickness(14), MaxWidth = 460 };
        root.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = $"{block} · {parameter} follows the control you choose. A control without a unit is scaled to the range of the parameter; "
                + "one with a unit (Hz, dB) only fits a parameter in that unit.",
        });
        foreach (SongControl c in controls) list.Items.Add(new ComboBoxItem { Content = c.Label, Tag = c });
        int selected = current is { } now ? controls.ToList().FindIndex(c => c.Block == now.Block && c.Output == now.Output) : -1;
        list.SelectedIndex = Math.Max(0, selected);
        System.Windows.Automation.AutomationProperties.SetName(list, "Control");
        root.Children.Add(list);
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        Button Add(string caption, Action run, bool isDefault = false)
        {
            Button b = new() { Content = caption, MinWidth = 80, Margin = new Thickness(6, 0, 0, 0), IsDefault = isDefault };
            System.Windows.Automation.AutomationProperties.SetName(b, caption);
            b.Click += (_, _) =>
            {
                run();
                Close();
            };
            buttons.Children.Add(b);
            return b;
        }

        Add("Cancel", () => result = new(null, false));
        if (current is not null) Add("Disconnect", () => result = new(null, true));
        Add("Steer", () => result = new((list.SelectedItem as ComboBoxItem)?.Tag as SongControl, false), isDefault: true);
        root.Children.Add(buttons);
        Content = root;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            Close();
            e.Handled = true;
        };
    }

    /// <summary>Asks which control steers a parameter.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <param name="controls">The controls of the song (not of the block itself).</param>
    /// <param name="current">The control that steers it now, or null.</param>
    /// <returns>The choice.</returns>
    public static ControlChoice Ask(Window? owner, string block, string parameter, IReadOnlyList<SongControl> controls, (string Block, string Output)? current)
    {
        ControlChoiceDialog dialog = new(block, parameter, controls, current) { Owner = owner };
        dialog.ShowDialog();
        return dialog.result;
    }
}
