using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Ample.Serendipity.Controls;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity;

/// <summary>What MIDI Learn says now, with its buttons: the words of <see cref="LearnFlow.Text"/>. It takes no room while nothing is learned.</summary>
public sealed class LearnLine : DockPanel
{
    private readonly InlineMessage message = new();
    private readonly Button cancel = NeonParts.Small("Cancel", "Cancel", "Cancel (Esc)");

    /// <summary>Initializes a new instance of the <see cref="LearnLine"/> class.</summary>
    public LearnLine()
    {
        cancel.Margin = new Thickness(4, 4, 0, 4);
        cancel.VerticalAlignment = VerticalAlignment.Center;
        cancel.Click += (_, _) => KnobLearn.Cancel();
        SetDock(cancel, Dock.Right);
        Children.Add(cancel);
        Children.Add(message);
        Refresh();
    }

    /// <summary>Gets what is said.</summary>
    public string Text => message.Text;

    /// <summary>Gets a value indicating whether something is said.</summary>
    public bool Speaks => message.Text.Length > 0;

    /// <summary>Shows where learning is.</summary>
    public void Refresh()
    {
        LearnFlow flow = KnobLearn.Flow;
        LearnObstacle? obstacle = KnobLearn.Obstacle;
        cancel.Visibility = flow.Phase == LearnPhase.Conflict || obstacle is not null ? Visibility.Visible : Visibility.Collapsed;   // the others have it in the message
        string text = KnobLearn.Says;
        if (text == message.Text) return;
        if (obstacle is { } why)
        {
            // it goes on waiting: a device that is connected now is heard
            Action? help = why == LearnObstacle.MidiOff ? KnobLearn.EnsureMidiOn : KnobLearn.OpenDevices;
            message.Show(MessageKind.Warning, text, help is null ? null : why == LearnObstacle.MidiOff ? "Turn on" : "MIDI Devices", () =>
            {
                help?.Invoke();
                Refresh();
            });
            return;
        }

        switch (flow.Phase)
        {
            case LearnPhase.Conflict:
                message.Show(MessageKind.Warning, text, "Replace", KnobLearn.Replace);
                break;
            case LearnPhase.Assigned:
                message.Show(MessageKind.Done, text, "Undo", () => KnobLearn.Undo());
                break;
            case LearnPhase.Cancelled:
                message.Show(MessageKind.Info, text);
                break;
            case LearnPhase.Idle when text.Length == 0:
                message.Clear();
                break;
            default:
                message.Show(MessageKind.Info, text, "Cancel", () => KnobLearn.Cancel());
                break;
        }
    }
}

/// <summary>What MIDI Learn says, beside the knob that is learned. It never takes the focus.</summary>
internal sealed class LearnPopup
{
    private readonly Popup popup;
    private readonly LearnLine line = new();
    private bool away;   // another program is in front: the popup would lie over it

    private LearnPopup()
    {
        Border frame = new() { Padding = new Thickness(8, 0, 8, 0), BorderThickness = new Thickness(1), MaxWidth = 420, Child = line };
        frame.SetResourceReference(Border.BackgroundProperty, "Chrome");
        frame.SetResourceReference(Border.BorderBrushProperty, "Line");
        frame.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Text");
        popup = new Popup { StaysOpen = true, Focusable = false, AllowsTransparency = true, Placement = PlacementMode.Bottom, Child = frame };
        KnobLearn.Changed += Refresh;
        if (Application.Current is not { } app || !app.CheckAccess()) return;
        app.Deactivated += (_, _) => Leave(true);
        app.Activated += (_, _) => Leave(false);
    }

    [ThreadStatic]
    private static LearnPopup? shared;   // a control belongs to the thread that made it

    /// <summary>Makes sure that what is learned on this thread is said beside its knob.</summary>
    public static void Use() => shared ??= new LearnPopup();

    private void Leave(bool isAway)
    {
        away = isAway;
        Refresh();
    }

    private void Refresh()
    {
        if (!popup.CheckAccess()) return;
        line.Refresh();
        FrameworkElement? knob = !away && line.Speaks && KnobLearn.Asked is { } target ? KnobLearn.InView(target) : null;
        if (knob is null)
        {
            popup.IsOpen = false;
            return;
        }

        if (!ReferenceEquals(popup.PlacementTarget, knob)) popup.IsOpen = false;   // the panel was made again: another knob
        popup.PlacementTarget = knob;
        popup.IsOpen = true;
    }
}

/// <summary>The menu of a parameter: learn it, open its mapping, remove it.</summary>
internal static class LearnMenu
{
    private static readonly object Mine = new();   // the items that were put in here; the others belong to the control

    /// <summary>Makes the menu of a target; it is filled when it opens.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The menu.</returns>
    public static ContextMenu For(LearnTarget target) => For(() => target);

    /// <summary>The same for a control that can get another target.</summary>
    /// <param name="target">Gives the target of the control.</param>
    /// <returns>The menu.</returns>
    public static ContextMenu For(Func<LearnTarget> target)
    {
        ContextMenu menu = new();
        AutomationProperties.SetName(menu, "MIDI of " + target().Label);
        Into(menu, target);
        ThingMenu.Keep(menu, "control");
        return menu;
    }

    /// <summary>Puts MIDI Learn into the menu of a control, after what the menu has.</summary>
    /// <param name="menu">The menu.</param>
    /// <param name="target">Gives the target of the control.</param>
    public static void Into(ContextMenu menu, Func<LearnTarget> target)
    {
        menu.Opened += (_, _) => Fill(menu, target());
        Fill(menu, target());
    }

    /// <summary>Fills the menu with what can be done now.</summary>
    /// <param name="menu">The menu.</param>
    /// <param name="target">The target.</param>
    internal static void Fill(ContextMenu menu, LearnTarget target)
    {
        IReadOnlyList<(LearnScope Scope, string Key)> controls = KnobLearn.ControlsOf(target);
        foreach (FrameworkElement old in menu.Items.OfType<FrameworkElement>().Where(i => ReferenceEquals(i.Tag, Mine)).ToList()) menu.Items.Remove(old);
        if (menu.Items.Count > 0) menu.Items.Add(new Separator { Tag = Mine });
        Add(menu, controls.Count == 0 ? "MIDI Learn" : "MIDI Learn another control", () => KnobLearn.Learn(target)).InputGestureText = controls.Count == 0 ? "L" : string.Empty;
        if (controls.Count == 0) return;
        MenuItem edit = Add(menu, "Edit mapping…", () => KnobLearn.OpenMapping?.Invoke(target));
        edit.InputGestureText = "L";
        edit.IsEnabled = KnobLearn.OpenMapping is not null;
        Add(menu, controls.Count == 1 ? "Remove mapping" : $"Remove {controls.Count} mappings", () => KnobLearn.Remove(KnobLearn.ControlsOf(target)));
    }

    private static MenuItem Add(ContextMenu menu, string header, Action act)
    {
        MenuItem item = new() { Header = header, Tag = Mine };
        item.Click += (_, _) => act();
        menu.Items.Add(item);
        return item;
    }
}
