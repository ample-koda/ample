using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Ample.Serendipity;

/// <summary>
/// One line of a right-click menu with buttons on it. The line is one stop of the up and down keys; left and right go along its buttons, Enter and Space press.
/// A button does what the item it stands for does.
/// </summary>
internal sealed class MenuIconRow : MenuItem
{
    private readonly List<MenuIconButton> buttons = [];
    private int at = -1;

    /// <summary>Initializes a new instance of the <see cref="MenuIconRow"/> class.</summary>
    /// <param name="label">What stands before the buttons; empty for none.</param>
    /// <param name="made">The buttons.</param>
    public MenuIconRow(string label, IEnumerable<MenuIconButton> made)
    {
        ArgumentNullException.ThrowIfNull(label);
        buttons.AddRange(made);
        Label = label;
        StackPanel row = new() { Orientation = Orientation.Horizontal };
        foreach (MenuIconButton button in buttons)
        {
            button.Row = this;
            row.Children.Add(button);
        }

        DockPanel line = new() { LastChildFill = false };
        if (label.Length > 0)
        {
            TextBlock said = new() { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 16, 3) };
            DockPanel.SetDock(said, Dock.Left);
            line.Children.Add(said);
        }

        DockPanel.SetDock(row, label.Length > 0 ? Dock.Right : Dock.Left);
        line.Children.Add(row);
        Header = line;
        SetResourceReference(StyleProperty, "MenuIconRowStyle");
        AutomationProperties.SetName(this, label.Length > 0 ? label : string.Join(", ", buttons.Select(b => b.Says)));
    }

    /// <summary>Gets what stands before the buttons.</summary>
    public string Label { get; }

    /// <summary>Gets the buttons.</summary>
    public IReadOnlyList<MenuIconButton> Buttons => buttons;

    /// <summary>Gets the button the keys or the mouse are on, or null.</summary>
    public MenuIconButton? Chosen => at >= 0 && at < buttons.Count ? buttons[at] : null;

    /// <summary>Goes along the buttons.</summary>
    /// <param name="step">1 for the next, -1 for the one before.</param>
    public void Go(int step)
    {
        int[] on = [.. Enumerable.Range(0, buttons.Count).Where(i => buttons[i].Source.IsEnabled)];
        if (on.Length == 0) return;
        int now = Array.IndexOf(on, at);
        Choose(on[now < 0 ? step > 0 ? 0 : on.Length - 1 : (now + step + on.Length) % on.Length]);
    }

    /// <summary>Puts the keys on a button.</summary>
    /// <param name="button">The button, or null for none.</param>
    internal void Choose(MenuIconButton? button) => Choose(button is null ? -1 : buttons.IndexOf(button));

    /// <summary>Does what the chosen button does. False when there is none, or it is off: the menu stays.</summary>
    /// <returns>Whether it did.</returns>
    internal bool PressChosen()
    {
        if (Chosen is not { Source.IsEnabled: true } button) return false;
        base.OnClick();   // the click of the row itself closes the menu; what the button does can open a window, so it comes after that
        Dispatcher.BeginInvoke(() => MenuMirror.Press(button.Source));
        return true;
    }

    /// <inheritdoc/>
    protected override void OnClick() => PressChosen();

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Key is Key.Left or Key.Right)
        {
            Go(e.Key == Key.Right ? 1 : -1);
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseMove(e);
        Choose(buttons.FirstOrDefault(b => new Rect(b.RenderSize).Contains(e.GetPosition(b))));
    }

    /// <inheritdoc/>
    protected override void OnIsKeyboardFocusWithinChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusWithinChanged(e);
        if (e.NewValue is false) Choose(-1);
        else if (at < 0 && !IsMouseOver) Go(1);
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private void Choose(int index)
    {
        if (at == index) return;
        at = index;
        for (int i = 0; i < buttons.Count; i++) buttons[i].IsChosen = i == at;
        Hint.SetText(this, Chosen is { } button ? Hint.GetText(button) : null);
        RaiseEvent(new RoutedEventArgs(Hint.ChangedEvent, this));
    }

    /// <summary>Presses a button without the keys or the mouse.</summary>
    /// <param name="button">The button.</param>
    internal void Press(MenuIconButton button)
    {
        Choose(button);
        PressChosen();
    }

    private sealed class Peer(MenuIconRow row) : MenuItemAutomationPeer(row)
    {
        protected override List<AutomationPeer> GetChildrenCore() => [.. row.buttons.Select(UIElementAutomationPeer.CreatePeerForElement)];
    }
}

/// <summary>A button of a <see cref="MenuIconRow"/>.</summary>
internal sealed class MenuIconButton : Border
{
    private bool chosen;
    private bool on;

    /// <summary>Initializes a new instance of the <see cref="MenuIconButton"/> class.</summary>
    /// <param name="source">The item it stands for.</param>
    /// <param name="name">Its name.</param>
    /// <param name="keys">The keys that do the same, or empty.</param>
    /// <param name="face">What it shows.</param>
    public MenuIconButton(MenuItem source, string name, string keys, UIElement face)
    {
        ArgumentNullException.ThrowIfNull(source);
        Source = source;
        Says = name;
        Child = face;
        MinWidth = 30;
        MinHeight = 27;
        Margin = new Thickness(0, 1, 3, 1);
        Padding = new Thickness(5, 3, 5, 3);
        CornerRadius = new CornerRadius(4);
        BorderThickness = new Thickness(1);
        BorderBrush = Brushes.Transparent;
        Opacity = source.IsEnabled ? 1 : 0.35;
        Paint();
        ToolTip = keys.Length > 0 ? $"{name}  {keys}" : name;
        string? more = Hint.GetText(source) ?? MenuPlan.HintOf(name);
        Hint.SetText(this, (keys.Length > 0 ? $"{name} ({keys})" : name) + (more is null ? string.Empty : "\n" + more));
        AutomationProperties.SetName(this, name);
        AutomationProperties.SetAcceleratorKey(this, keys);
    }

    /// <summary>Gets the item it stands for.</summary>
    public MenuItem Source { get; }

    /// <summary>Gets its name.</summary>
    public string Says { get; }

    /// <summary>Gets or sets the row it is in.</summary>
    internal MenuIconRow? Row { get; set; }

    /// <summary>Gets or sets a value indicating whether the keys or the mouse are on it.</summary>
    internal bool IsChosen
    {
        get => chosen;
        set
        {
            chosen = value;
            Paint();
        }
    }

    /// <summary>Gets or sets a value indicating whether what it does is on now (a block that is muted).</summary>
    internal bool IsOn
    {
        get => on;
        set
        {
            on = value;
            Paint();
            AutomationProperties.SetItemStatus(this, value ? "On" : string.Empty);
        }
    }

    /// <summary>The lines of an icon, or a short text.</summary>
    /// <param name="icon">The icon of the plan.</param>
    /// <returns>What to show.</returns>
    public static UIElement Face(string icon)
    {
        ArgumentNullException.ThrowIfNull(icon);
        if (MenuIcons.Named(icon) is not { } lines)
        {
            return new TextBlock { Text = icon.Trim('"'), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }

        Path drawn = new() { Data = lines, StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        drawn.SetResourceReference(Shape.StrokeProperty, "MenuText");
        return new Canvas { Width = 18, Height = 18, Children = { drawn }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    }

    /// <summary>A sample of a colour; no colour is a crossed box.</summary>
    /// <param name="colour">The colour, or null.</param>
    /// <returns>What to show.</returns>
    public static UIElement Sample(Color? colour)
    {
        Border box = new() { Width = 34, Height = 16, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
        box.SetResourceReference(BorderBrushProperty, "MenuGestureText");
        if (colour is { } c)
        {
            box.Background = StaticFrozen.Of(new SolidColorBrush(c));
            return box;
        }

        Line cross = new() { X1 = 1, Y1 = 13, X2 = 31, Y2 = 1, StrokeThickness = 1 };
        cross.SetResourceReference(Shape.StrokeProperty, "MenuGestureText");
        box.Child = cross;
        return box;
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private void Paint()
    {
        SetResourceReference(BackgroundProperty, chosen ? "MenuItemOpen" : "MenuButtonBack");
        if (on) SetResourceReference(BorderBrushProperty, "MenuMark");
        else BorderBrush = Brushes.Transparent;
    }

    private sealed class Peer(MenuIconButton button) : FrameworkElementAutomationPeer(button), IInvokeProvider
    {
        public void Invoke()
        {
            if (!button.Source.IsEnabled) throw new ElementNotEnabledException();
            button.Dispatcher.BeginInvoke(() =>
            {
                if (button.Row is { } row) row.Press(button);
                else MenuMirror.Press(button.Source);
            });
        }

        public override object? GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Invoke ? this : base.GetPattern(patternInterface);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

        protected override string GetClassNameCore() => nameof(MenuIconButton);

        protected override bool IsEnabledCore() => button.Source.IsEnabled;
    }
}
