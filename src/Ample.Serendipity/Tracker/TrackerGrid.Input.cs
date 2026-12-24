using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>The keys and the mouse of the pattern.</summary>
public sealed partial class TrackerGrid
{
    // a key that is down, by its place, so the same key lets the note go whatever the modifiers are by then
    private readonly HashSet<string> down = [];
    private readonly ToolTip tip = new() { Placement = PlacementMode.Mouse };
    private readonly DispatcherTimer tipWait = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private bool dragging;

    /// <summary>Raised with a command of the key table.</summary>
    public event Action<string>? Commanded;

    /// <summary>Raised when a piano key goes down (true) or up: its semitones above the octave.</summary>
    public event Action<int, bool>? Pianoed;

    /// <summary>Raised with a character for the column under the cursor.</summary>
    public event Action<char>? Typed;

    /// <summary>Raised when the menu is asked for, with the place of it.</summary>
    public event Action<Point>? MenuAsked;

    /// <summary>Gets or sets the key scheme.</summary>
    public string Scheme { get; set; } = "ample";

    /// <summary>Gets or sets the keys that a person changed, by command, or null.</summary>
    public IReadOnlyDictionary<string, string>? OwnKeys { get; set; }

    /// <summary>Whether the grid keeps a key for itself now: the shortcuts of the window skip it.</summary>
    /// <param name="e">The key.</param>
    /// <returns>True when the grid has the focus and does something with the key.</returns>
    public bool Owns(KeyEventArgs e) => IsKeyboardFocused && TrackerKeys.Owns(TrackerKeyReader.Of(e), Scheme, controller.Grid.Column, OwnKeys);

    /// <summary>Does what a key means.</summary>
    /// <param name="chord">The key.</param>
    /// <param name="repeat">Whether the key was down already: a piano key sounds once.</param>
    /// <returns>Whether the grid did something with it.</returns>
    public bool Press(TrackerChord chord, bool repeat = false)
    {
        HideTip();
        TrackerKeyMeaning meaning = TrackerKeys.Meaning(chord, Scheme, controller.Grid.Column, OwnKeys);
        if (meaning.Command.Length > 0) Commanded?.Invoke(meaning.Command);
        else if (meaning.Piano >= 0)
        {
            if (!repeat && down.Add(chord.Code)) Pianoed?.Invoke(meaning.Piano, true);
        }
        else if (meaning.Character != '\0') Typed?.Invoke(meaning.Character);
        else return false;
        return true;
    }

    /// <summary>A key goes up.</summary>
    /// <param name="code">Its place.</param>
    public void Lift(string code)
    {
        if (down.Remove(code)) Pianoed?.Invoke(TrackerKeys.PianoOf(code), false);
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        if (e.Handled) return;
        if (TrackerKeyReader.KeyOf(e) is Key.Apps or Key.F10 && (e.Key == Key.Apps || Keyboard.Modifiers == ModifierKeys.Shift))
        {
            Rect box = BoxOf(new TrackerGridPlace(controller.Grid.Row, controller.Grid.Channel, controller.Grid.Column));
            MenuAsked?.Invoke(new Point(box.Left, box.Bottom));
            e.Handled = true;
            return;
        }

        e.Handled = Press(TrackerKeyReader.Of(e), e.IsRepeat);
    }

    /// <inheritdoc/>
    protected override void OnKeyUp(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyUp(e);
        Lift(TrackerKeyReader.Of(e).Code);
    }

    /// <inheritdoc/>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseDown(e);
        HideTip();
        Focus();
        if (PlaceAt(e.GetPosition(this)) is not { } place) return;
        bool inside = controller.Grid.Selection is not null && Holds(controller.Grid.Range(), place);
        if (e.ChangedButton == MouseButton.Right && inside) return;   // the menu is about the selection
        bool extend = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        controller.Do((g, m) => new TrackerGridStep(g.Click(m, place, extend) with { Follow = g.Follow && playing is null }));
        if (e.ChangedButton != MouseButton.Left) return;
        dragging = CaptureMouse();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseUp(e);
        if (e.ChangedButton == MouseButton.Left && dragging) ReleaseMouseCapture();
        if (e.ChangedButton != MouseButton.Right) return;
        MenuAsked?.Invoke(e.GetPosition(this));
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        dragging = false;
        base.OnLostMouseCapture(e);
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseMove(e);
        if (PlaceAt(e.GetPosition(this)) is not { } place) return;
        if (!dragging)
        {
            HideTip();
            tipWait.Start();
            return;
        }

        TrackerGridModel now = controller.Grid;
        if (place != new TrackerGridPlace(now.Row, now.Channel, now.Column)) controller.Do((g, m) => new TrackerGridStep(g.Click(m, place, extend: true)));
    }

    /// <inheritdoc/>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        HideTip();
    }

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseWheel(e);
        if (layout is not { } l || e.Delta == 0) return;
        HideTip();
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) FontSize += Math.Sign(e.Delta);
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) ScrollTo(controller.Grid.FirstRow, controller.Grid.FirstChannel - Math.Sign(e.Delta), l);
        else ScrollTo(controller.Grid.FirstRow - (4 * Math.Sign(e.Delta)), controller.Grid.FirstChannel, l);
        e.Handled = true;
    }

    /// <summary>Scrolls without moving the cursor.</summary>
    /// <param name="row">The first row.</param>
    /// <param name="channel">The first channel, from 0.</param>
    public void ScrollTo(int row, int channel)
    {
        if (layout is { } l) ScrollTo(row, channel, l);
    }

    private static bool Holds(TrackerSelection s, TrackerGridPlace p) =>
        p.Row >= s.Row1 && p.Row <= s.Row2 && (p.Channel, p.Column).CompareTo((s.Channel1, s.Column1)) >= 0 && (p.Channel, p.Column).CompareTo((s.Channel2, s.Column2)) <= 0;

    private void ScrollTo(int row, int channel, TrackerGridLayout l) => controller.Set(g => g with
    {
        FirstRow = Math.Clamp(row, 0, Math.Max(0, l.Rows - g.RowsShown)),
        FirstChannel = Math.Clamp(channel, 0, Math.Max(0, l.Channels - g.ChannelsShown)),
    });

    private void LetGo()
    {
        foreach (string code in down) Pianoed?.Invoke(TrackerKeys.PianoOf(code), false);
        down.Clear();
        HideTip();
        InvalidateVisual();
    }

    private void HideTip()
    {
        tipWait.Stop();
        tip.IsOpen = false;
    }

    private void MakeTip()
    {
        tip.PlacementTarget = this;
        tipWait.Tick += (_, _) =>
        {
            tipWait.Stop();
            if (!IsMouseOver || controller.Module is not { } module || PlaceAt(Mouse.GetPosition(this)) is not { } place) return;
            TrackerCell cell = TrackerCells.At(module, controller.Grid.Pattern, place.Row, place.Channel);
            if (cell.IsEmpty) return;
            string line = TrackerCells.Spoken(cell, module.Profile.Format);
            if (place.Column >= TrackerColumn.Effect) line += "\n" + TrackerCells.EffectLine(cell, module.Profile.Format);
            if (filled.Contains((place.Row, place.Channel))) line += "\nMade by a fill line. Bake it to change this cell by hand.";
            tip.Content = line;
            tip.IsOpen = true;
        };
        Unloaded += (_, _) => HideTip();
    }
}
