using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Ample.Serendipity;

/// <summary>The snap button over a piano roll (issue 11): the same one over the roll of a clip, its window and the roll of a sequencer channel. The choice is one for all of them.</summary>
internal static class RollSnapButton
{
    /// <summary>Makes the button. It listens to the choice only while it is on screen, so a closed window leaves nothing behind.</summary>
    /// <param name="choose">What a choice does: the caller gives it to its rolls.</param>
    /// <returns>The button.</returns>
    public static Button Make(Action<string> choose)
    {
        Button button = new()
        {
            Margin = new Thickness(0, 0, 4, 0),
            Height = 22,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(10, 1, 10, 1),
            ToolTip = "The lines notes go to. The wheel over this button goes one step further or back; hold Alt while you drag to place a note freely",
            Focusable = false,
        };
        AutomationProperties.SetAutomationId(button, "RollSnap");
        button.Click += (_, _) =>
        {
            ContextMenu menu = new() { PlacementTarget = button, Placement = PlacementMode.Bottom, MinWidth = 230 };
            AddItems(menu, choose);
            menu.IsOpen = true;
        };
        button.PreviewMouseWheel += (_, e) =>
        {
            choose(RollSnap.Next(PianoRollView.SnapDefault, e.Delta < 0 ? 1 : -1).Id);
            e.Handled = true;
        };
        void Show(string id)
        {
            string text = "Snap: " + RollSnap.Of(id).Value;
            button.Content = text + " ▾";
            AutomationProperties.SetName(button, text);
        }

        button.Loaded += (_, _) =>
        {
            PianoRollView.SnapChosen -= Show;
            PianoRollView.SnapChosen += Show;
            Show(PianoRollView.SnapDefault);
        };
        button.Unloaded += (_, _) => PianoRollView.SnapChosen -= Show;
        Show(PianoRollView.SnapDefault);
        return button;
    }

    /// <summary>Adds the choices to a menu.</summary>
    /// <param name="menu">The menu, or a line of one.</param>
    /// <param name="choose">What a choice does.</param>
    public static void AddItems(ItemsControl menu, Action<string> choose)
    {
        foreach (SnapChoice choice in RollSnap.Choices)
        {
            MenuItem item = new()
            {
                Header = choice.Name,
                InputGestureText = choice.Value,
                IsCheckable = true,
                IsChecked = choice.Id == RollSnap.Of(PianoRollView.SnapDefault).Id,
            };
            AutomationProperties.SetName(item, $"{choice.Name}, {choice.Value}");
            item.Click += (_, _) => choose(choice.Id);
            menu.Items.Add(item);
        }
    }
}
