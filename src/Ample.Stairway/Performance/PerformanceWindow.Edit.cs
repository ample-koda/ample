using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ample.Stairway.Performance;

/// <summary>The editing of pads (PF7) and Quick start (PF5) in the Perform window: the inspector of the chosen pad, moving by drag or by buttons, and the new set of Quick start with its
/// one-step Undo.</summary>
public sealed partial class PerformanceWindow
{
    private const string DragFormat = "ample.performance.pad";
    private static readonly (string Name, string Hex)[] Tints =
    [
        ("role colour", string.Empty), ("pink", "#FF4FB8"), ("amber", "#FFB02E"), ("cyan", "#2DE2FF"), ("violet", "#B14CFF"), ("lime", "#A6FF2E"), ("red", "#FF5D5D"), ("white", "#F4ECFF"),
    ];

    private readonly TextBox padLabel = new() { Width = 120, Margin = new Thickness(0, 0, 6, 0) };
    private readonly ComboBox padTint = new() { Width = 100, Margin = new Thickness(0, 0, 6, 0) };
    private readonly ComboBox padIcon = new() { Width = 80, Margin = new Thickness(0, 0, 6, 0) };
    private readonly TextBox padImage = new() { Width = 150, Margin = new Thickness(0, 0, 6, 0) };
    private readonly ComboBox padLane = new() { Width = 100, Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button padLeft = new() { Content = "◀", Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 4, 0) };
    private readonly Button padRight = new() { Content = "▶", Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button padRemove = new() { Content = "Remove pad", Padding = new Thickness(7, 2, 7, 2) };
    private readonly TextBlock padWhich = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Foreground = PerformancePalette.Muted, Text = "Choose a pad" };
    private bool inspecting;
    private Point dragFrom;

    private UIElement MakeInspector()
    {
        foreach ((string name, _) in Tints) padTint.Items.Add(name);
        foreach (string icon in PerformanceStyleIcons.Glyphs.Keys) padIcon.Items.Add(icon);
        Named(padLabel, "Pad label");
        Named(padTint, "Pad tint");
        Named(padIcon, "Pad icon");
        Named(padImage, "Pad image");
        Named(padLane, "Move pad to lane");
        Named(padLeft, "Move pad left");
        Named(padRight, "Move pad right");
        Named(padRemove, "Remove pad");
        padImage.ToolTip = "A picture of the project (png, jpg, bmp, gif), for example images/hook.png";
        foreach (Button b in new[] { padLeft, padRight, padRemove }) HeaderButton(b);
        padLabel.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter) CommitLabel();
        };
        padLabel.LostKeyboardFocus += (_, _) => CommitLabel();
        padImage.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter) CommitImage();
        };
        padImage.LostKeyboardFocus += (_, _) => CommitImage();
        padTint.SelectionChanged += (_, _) => CommitStyle(p => p with { Tint = padTint.SelectedIndex <= 0 ? null : Tints[padTint.SelectedIndex].Hex });
        padIcon.SelectionChanged += (_, _) => CommitStyle(p => p with { Icon = padIcon.SelectedItem as string is { } icon && icon != "none" ? icon : null });
        padLeft.Click += (_, _) => MoveSelected(-1);
        padRight.Click += (_, _) => MoveSelected(1);
        padLane.SelectionChanged += (_, _) => MoveSelectedToLane();
        padRemove.Click += (_, _) =>
        {
            if (selected is { } pick) Change(layout.RemoveClip(pick.Lane, pick.Clip));
        };
        StackPanel panel = new() { Orientation = Orientation.Horizontal };
        foreach (UIElement e in new UIElement[] { padWhich, padLabel, padTint, padIcon, padImage, padLeft, padRight, padLane, padRemove }) panel.Children.Add(e);
        return panel;
    }

    // after every change and every choice of a pad: the fields show the chosen pad (no event is raised by that)
    private void RefreshInspector()
    {
        inspecting = true;
        try
        {
            PerformanceClip? clip = selected is { } pick ? layout.Lane(pick.Lane)?.Clips.FirstOrDefault(c => c.Id == pick.Clip) : null;
            bool on = clip is not null && selected is not null;
            foreach (UIElement e in new UIElement[] { padLabel, padTint, padIcon, padImage, padLeft, padRight, padLane, padRemove }) e.IsEnabled = on;
            padWhich.Text = on ? selected!.Value.Lane + ":" : "Choose a pad";
            padLane.Items.Clear();
            foreach (PerformanceLane l in layout.Lanes) padLane.Items.Add(l.Name);
            if (!on) return;
            PadStyle look = style.Of(selected!.Value.Lane, selected.Value.Clip);
            padLabel.Text = clip!.Label;
            padTint.SelectedIndex = Math.Max(0, Array.FindIndex(Tints, t => t.Hex.Equals(look.Tint ?? string.Empty, StringComparison.OrdinalIgnoreCase)));
            string icon = look.Icon ?? (PerformanceRoles.OfLane(selected.Value.Lane) is { } role ? PerformanceRoles.IconOf(role) : "none");
            padIcon.SelectedItem = icon;
            padImage.Text = look.Image ?? string.Empty;
            padLane.SelectedItem = selected.Value.Lane;
        }
        finally
        {
            inspecting = false;
        }
    }

    private void CommitLabel()
    {
        if (inspecting || selected is not { } pick) return;
        string text = PerformanceLayout.Clean(padLabel.Text);
        if (text.Length == 0 || layout.Lane(pick.Lane)?.Clips.FirstOrDefault(c => c.Id == pick.Clip)?.Label == text) return;
        if (text.Length > PerformanceLayout.MaxName)
        {
            Say($"A pad name has at most {PerformanceLayout.MaxName} characters.");
            return;
        }

        Keep(layout.WithLabel(pick.Lane, pick.Clip, text), style);   // a rename is stored at once, also while the set plays
    }

    private void CommitImage()
    {
        if (inspecting || selected is not { } pick) return;
        string text = padImage.Text.Trim();
        if (text == (style.Of(pick.Lane, pick.Clip).Image ?? string.Empty)) return;
        if (text.Length == 0)
        {
            CommitStyle(p => p with { Image = null });
            return;
        }

        (string? path, string? reason) = PadImages.Resolve(host.ProjectRoot, text);   // the picture must be inside the project and small enough
        if (path is null)
        {
            Say(reason ?? "That picture cannot be used.");
            return;
        }

        CommitStyle(p => p with { Image = text.Replace('\\', '/') });
    }

    private void CommitStyle(Func<PadStyle, PadStyle> change)
    {
        if (inspecting || selected is not { } pick) return;
        PadStyle now = style.Of(pick.Lane, pick.Clip);
        PadStyle next = change(now);
        if (next == now) return;
        Keep(layout, style.WithPad(pick.Lane, pick.Clip, next));
    }

    private void MoveSelected(int by)
    {
        if (selected is not { } pick || layout.Lane(pick.Lane) is not { } lane) return;
        int at = lane.Clips.ToList().FindIndex(c => c.Id == pick.Clip);
        if (at < 0 || at + by < 0 || at + by >= lane.Clips.Count) return;
        Move(pick.Lane, pick.Clip, pick.Lane, at + by);
    }

    private void MoveSelectedToLane()
    {
        if (inspecting || selected is not { } pick || padLane.SelectedItem is not string to || to == pick.Lane) return;
        Move(pick.Lane, pick.Clip, to, int.MaxValue);
    }

    // moving a pad inside its lane works while the set plays; to another lane the set must be left (its lanes are made from the layout it was entered with)
    private void Move(string fromLane, string clip, string toLane, int index)
    {
        if (set is not null && fromLane != toLane)
        {
            Say("Leave the set to move a pad to another lane (moving it inside its lane works while it plays).");
            RefreshInspector();
            return;
        }

        (PerformanceLayout? moved, string? why) = layout.MoveClip(fromLane, clip, toLane, index);
        if (moved is null)
        {
            Say(why ?? "That pad cannot be moved there.");
            RefreshInspector();
            return;
        }

        selected = (toLane, clip);
        Keep(moved, style.Moved(fromLane, toLane, clip));
    }

    private void PadDrag(PadButton pad, MouseEventArgs e, string lane, string clip)
    {
        if (e.LeftButton != MouseButtonState.Pressed || editPlay.IsChecked != true) return;
        Point at = e.GetPosition(this);
        if (Math.Abs(at.X - dragFrom.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(at.Y - dragFrom.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        DataObject data = new(DragFormat, lane + "\t" + clip);
        DragDrop.DoDragDrop(pad, data, DragDropEffects.Move);
    }

    private void DropOnLane(DragEventArgs e, string toLane, int index)
    {
        if (e.Data.GetData(DragFormat) is not string text || text.Split('\t') is not [var fromLane, var clip]) return;
        Move(fromLane, clip, toLane, index);
        e.Handled = true;
    }

    private void QuickStartClicked()
    {
        if (set is not null)
        {
            Say("Leave the set first: Quick start makes a new one (nothing opens as a dialog while the set plays).");
            return;
        }

        if (host.Quick is not { } make)
        {
            Say("Quick start could not read the song.");
            return;
        }

        QuickStartWindow dialog = new(host.SongName, make) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        QuickPlan plan = dialog.Plan;
        if (plan.Layout.Lanes.Count == 0)
        {
            Say("Quick start found no blocks that make sound a pad can play.");
            return;
        }

        undoQuick = (layout, style);
        quickUndo.Visibility = Visibility.Visible;
        Keep(plan.Layout, plan.Style);
        string lanesText = plan.Layout.Lanes.Count.ToString(CultureInfo.InvariantCulture), scenesText = plan.Layout.Scenes.Count.ToString(CultureInfo.InvariantCulture);
        Say($"Quick start made {lanesText} lanes and {scenesText} scenes. Undo Quick start puts the old set back.");
        _ = StartQuickAsync();
    }

    // Start the set: enter it, then arm the first scene so the music comes in on the next bar
    private async Task StartQuickAsync()
    {
        await EnterOrLeaveAsync();
        if (set is not null && layout.Scenes.Count > 0) LaunchScene(layout.Scenes[0]);
    }

    private void UndoQuickStart()
    {
        if (set is not null)
        {
            Say("Leave the set first: Undo Quick start puts the old set back.");
            return;
        }

        if (undoQuick is not { } before) return;
        undoQuick = null;
        quickUndo.Visibility = Visibility.Collapsed;
        Keep(before.Layout, before.Style);
        Say("The set from before Quick start is back.");
    }
}
