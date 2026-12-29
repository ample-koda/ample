using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The channel rack of a drums block (the patterns view): a row per voice with its mute light, pan and volume knobs, its name (a click plays its sample, a right
/// click opens its menu) and its steps in groups of a beat; a click turns a step on or off, a drag paints, a right click or a right drag clears, the wheel over a
/// hit sets its velocity. Drawn in one element so a big grid stays quick; every change is one change of the song text through <see cref="Write"/>.
/// </summary>
public sealed class ChannelRackView : FrameworkElement
{
    private const double RowHeight = 30;
    private const double LedX = 8;
    private const double PanX = 30;
    private const double VolX = 58;
    private const double NameX = 82;
    private const double NameWidth = 118;
    private const double StepsX = NameX + NameWidth + 14;
    private const double StepWidth = 22;
    private const double StepGap = 3;
    private const double GroupGap = 7;
    private const double KnobRadius = 10;

    private IReadOnlyList<DrumVoice> voices = [];
    private int width = 16;
    private int perBeat = 4;
    private (int Row, int Step)? hover;

    // a drag: the row, the value painted (a step) or the knob and its start
    private int dragRow = -1;
    private char paintValue;
    private char[]? painted;
    private string dragKnob = string.Empty;
    private double dragY;
    private int dragStart;
    private int dragValue;

    /// <summary>Initializes a new instance of the <see cref="ChannelRackView"/> class.</summary>
    public ChannelRackView()
    {
        AddVisualChild(head);
        Focusable = true;
        ClipToBounds = true;
        AutomationProperties.SetName(this, "Channel rack");
        ToolTipService.SetInitialShowDelay(this, 400);
    }

    /// <summary>Gets or sets what writes the voices of the pattern shown (one change of the song).</summary>
    public Action<IReadOnlyList<DrumVoice>>? Write { get; set; }

    /// <summary>Gets or sets what plays the sample of a voice (by its name), or null when nothing can play.</summary>
    public Action<string>? Listen { get; set; }

    /// <summary>Gets or sets what opens the menu of a voice (by its index) at the mouse.</summary>
    public Action<int, ContextMenu>? FillMenu { get; set; }

    /// <summary>Gets or sets the voices the kit has no sample for (their names are drawn in the warning colour).</summary>
    public IReadOnlyCollection<string> Missing { get; set; } = [];

    /// <summary>Gets the voices shown.</summary>
    public IReadOnlyList<DrumVoice> Voices => voices;

    /// <summary>Shows the voices of a pattern.</summary>
    /// <param name="shown">The voices.</param>
    /// <param name="steps">The steps of a bar.</param>
    /// <param name="beatsPerBar">The beats of a bar (the groups of the grid).</param>
    public void Show(IReadOnlyList<DrumVoice> shown, int steps, double beatsPerBar)
    {
        voices = shown ?? [];
        width = Math.Max(1, steps);
        perBeat = Math.Max(1, (int)Math.Round(width / Math.Max(1, beatsPerBar)));
        painted = null;
        dragRow = -1;
        dragKnob = string.Empty;
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Gets a value indicating whether a button is down on a step or a knob: then the rack is not made again.</summary>
    public bool Dragging => dragRow >= 0;

    /// <summary>Raised when that button came up.</summary>
    public event Action? DragEnded;

    /// <summary>Gets the steps of the pattern, all its bars.</summary>
    public int Steps => width;

    /// <summary>Shows voices that were just written: the song is read again a moment later, and a click has to be seen at once.</summary>
    /// <param name="next">The voices.</param>
    public void Put(IReadOnlyList<DrumVoice> next)
    {
        if (next.Count != voices.Count) InvalidateMeasure();
        voices = next;
        InvalidateVisual();
    }

    // the line that goes with the sound, on its own layer
    private readonly DrawingVisual head = new();

    /// <summary>Gets where the line stands, or null when the pattern is not heard.</summary>
    internal double? HeadX { get; private set; }

    /// <inheritdoc/>
    protected override int VisualChildrenCount => 1;

    /// <inheritdoc/>
    protected override Visual GetVisualChild(int index) => index == 0 ? head : throw new ArgumentOutOfRangeException(nameof(index));

    /// <summary>Shows where the sound is in the pattern.</summary>
    /// <param name="step">The steps since its start with their fraction, or null when it is not heard.</param>
    public void ShowPlace(double? step)
    {
        double? x = step is >= 0 and { } at && at < width ? StepLeft((int)at) + ((at - (int)at) * (StepWidth + StepGap)) : null;
        if (x == HeadX) return;
        HeadX = x;
        using DrawingContext dc = head.RenderOpen();
        if (x is { } line) dc.DrawLine(StudioMaterials.PlayLine, new Point(line, 18), new Point(line, 20 + (voices.Count * RowHeight)));
    }

    /// <summary>The left edge of a step (for the tests and the ruler).</summary>
    /// <param name="step">The step.</param>
    /// <returns>The x.</returns>
    public double StepLeft(int step) => StepsX + (step * (StepWidth + StepGap)) + ((step / perBeat) * GroupGap);

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize) =>
        new(StepLeft(width) + 12, (Math.Max(1, voices.Count) * RowHeight) + 24);

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        Brush back = Res("Back", Color.FromRgb(0x1E, 0x1E, 0x1E));
        Brush panel = Res("Panel", Color.FromRgb(0x2D, 0x2D, 0x30));
        Brush text = Res("Text", Color.FromRgb(0xF1, 0xF1, 0xF1));
        Brush muted = Res("Muted", Color.FromRgb(0x9D, 0x9D, 0x9D));
        Brush line = Res("Line", Color.FromRgb(0x3F, 0x3F, 0x46));
        Color accent = Res("Accent", Color.FromRgb(0x00, 0x7A, 0xCC)) is SolidColorBrush a ? a.Color : Color.FromRgb(0x00, 0x7A, 0xCC);
        Brush warning = new SolidColorBrush(Color.FromRgb(0xF4, 0x87, 0x71));
        Color backColour = back is SolidColorBrush bc ? bc.Color : Color.FromRgb(0x1E, 0x1E, 0x1E);
        dc.DrawRectangle(new LinearGradientBrush(Lighter(backColour, 10), Darker(backColour, 8), 90), null, new Rect(0, 0, ActualWidth, ActualHeight));
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        bool metal = StudioMaterials.On;

        // the beat numbers over the groups
        for (int b = 0; b * perBeat < width; b++)
        {
            FormattedText number = Label((b + 1).ToString(CultureInfo.InvariantCulture), 10, muted, dpi);
            dc.DrawText(number, new Point(StepLeft(b * perBeat) + 2, 4));
        }

        dc.DrawText(Label("PAN", 9, muted, dpi), new Point(PanX + 1, 6));
        dc.DrawText(Label("VOL", 9, muted, dpi), new Point(VolX - 3, 6));
        Pen lineThin = new(line, 1);
        for (int r = 0; r < voices.Count; r++)
        {
            DrumVoice voice = voices[r];
            double top = 20 + (r * RowHeight);
            double mid = top + (RowHeight / 2);
            // the strip of the row: a raised panel with a light top edge and a dark bottom edge
            Rect strip = new(4, top + 1, StepsX - 12, RowHeight - 2);
            Color panelColour = panel is SolidColorBrush pc ? pc.Color : Color.FromRgb(0x2D, 0x2D, 0x30);
            if (metal)
            {
                StudioMaterials.Plate(dc, strip, StudioMaterials.StripFace(null));
            }
            else
            {
                dc.DrawRoundedRectangle(Shade, null, new Rect(strip.X + 1, strip.Y + 2, strip.Width, strip.Height), 4, 4);
                dc.DrawRoundedRectangle(new LinearGradientBrush(Lighter(panelColour, 18), Darker(panelColour, 6), 90), null, strip, 4, 4);
                dc.DrawLine(Highlight, new Point(strip.X + 4, strip.Y + 0.5), new Point(strip.Right - 4, strip.Y + 0.5));
            }

            // the mute light: green when the voice plays
            Point ledAt = new(LedX + 6, mid);
            if (metal) StudioMaterials.Led(dc, ledAt, 5, voice.Mute ? null : StudioMaterials.Green);
            else DrawLed(dc, ledAt, voice.Mute);

            int pan = dragRow == r && dragKnob == "pan" ? dragValue : voice.Pan;
            int level = dragRow == r && dragKnob == "vol" ? dragValue : voice.Level;
            Knob(dc, new Point(PanX + KnobRadius, mid), (pan + 32) / 64.0, true, line, accent);
            Knob(dc, new Point(VolX + KnobRadius - 4, mid), (level + 24) / 36.0, false, line, accent);

            // the name: a button face
            Rect name = new(NameX, top + 4, NameWidth, RowHeight - 8);
            bool overName = hover is { Step: -2 } h && h.Row == r;
            Color nameColourBack = overName ? Color.FromRgb(0x52, 0x52, 0x5C) : Color.FromRgb(0x40, 0x40, 0x4A);
            if (metal)
            {
                StudioMaterials.Key(dc, name, null);
                if (overName) dc.DrawRoundedRectangle(null, StudioMaterials.Mark, name, 3, 3);
            }
            else
            {
                dc.DrawRoundedRectangle(Shade, null, new Rect(name.X + 1, name.Y + 2, name.Width, name.Height), 4, 4);
                dc.DrawRoundedRectangle(new LinearGradientBrush(Lighter(nameColourBack, 22), Darker(nameColourBack, 14), 90), Edge, name, 4, 4);
                dc.DrawLine(Highlight, new Point(name.X + 4, name.Y + 1.5), new Point(name.Right - 4, name.Y + 1.5));
            }

            Brush nameColour = Missing.Contains(voice.Name) ? warning : voice.Mute ? (metal ? StudioMaterials.DimInkBrush : muted) : text;
            FormattedText label = Label(voice.Name, 12, nameColour, dpi);
            label.MaxTextWidth = NameWidth - 12;
            label.Trimming = TextTrimming.CharacterEllipsis;
            label.MaxLineCount = 1;
            dc.DrawText(label, new Point(name.X + 8, name.Y + ((name.Height - label.Height) / 2)));

            // the steps, in groups of a beat whose colour changes every other beat
            string steps = painted is not null && dragRow == r ? new string(painted) : StepPatterns.Full(voice.Steps, width);
            for (int i = 0; i < width; i++)
            {
                Rect cell = new(StepLeft(i), top + 4, StepWidth, RowHeight - 8);
                bool odd = (i / perBeat) % 2 == 1;
                bool beyond = i >= voice.Length;
                char value = i < steps.Length ? steps[i] : '.';
                int strength = ChannelRack.Level(value);
                if (metal)
                {
                    dc.PushOpacity(beyond ? 0.35 : voice.Mute ? 0.6 : 1);
                    StudioMaterials.Step(dc, cell, StudioMaterials.StepLight(StudioMaterials.Pink, strength), odd);
                    if (hover is { } at && at.Row == r && at.Step == i) dc.DrawRoundedRectangle(null, StudioMaterials.Mark, cell, 3, 3);
                    dc.Pop();
                    continue;
                }

                Color off = odd ? Color.FromRgb(0x5A, 0x3C, 0x48) : Color.FromRgb(0x48, 0x48, 0x52);
                Brush face;
                Color on = Mix(off, accent, 0.35 + (0.65 * strength / 9.0));
                if (strength == 0)
                {
                    face = new LinearGradientBrush(new GradientStopCollection { new(Lighter(off, 22), 0), new(off, 0.5), new(Darker(off, 14), 1) }, 90);
                }
                else
                {
                    face = new LinearGradientBrush(new GradientStopCollection { new(Lighter(on, 90), 0), new(Lighter(on, 20), 0.45), new(on, 0.55), new(Darker(on, 20), 1) }, 90);
                }

                double opacity = beyond ? 0.35 : voice.Mute ? 0.6 : 1;
                dc.PushOpacity(opacity);
                if (strength > 0 && !beyond && !voice.Mute)
                {
                    byte glow = (byte)(0x30 + (0x60 * strength / 9));
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(glow, on.R, on.G, on.B)), null, Rect.Inflate(cell, 3, 3), 6, 6);
                }

                dc.DrawRoundedRectangle(Shade, null, new Rect(cell.X + 1, cell.Y + 2, cell.Width, cell.Height), 4, 4);
                dc.DrawRoundedRectangle(face, Edge, cell, 4, 4);
                dc.DrawLine(strength > 0 ? Shine : Highlight, new Point(cell.X + 3, cell.Y + 1.5), new Point(cell.Right - 3, cell.Y + 1.5));
                dc.DrawLine(Bottom, new Point(cell.X + 3, cell.Bottom - 1.5), new Point(cell.Right - 3, cell.Bottom - 1.5));
                if (hover is { } over && over.Row == r && over.Step == i) dc.DrawRoundedRectangle(null, new Pen(text, 1), cell, 3, 3);
                dc.Pop();
            }
        }

        if (voices.Count == 0) dc.DrawText(Label("No voices", 12, muted, dpi), new Point(StepsX, 28));
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point at = e.GetPosition(this);
        if (dragKnob.Length > 0 && dragRow >= 0)
        {
            (int min, int max) = dragKnob == "pan" ? (-32, 32) : (-24, 12);
            int next = ChannelRack.Drag(dragStart, dragY - at.Y, min, max);
            if (next != dragValue)
            {
                dragValue = next;
                ToolTip = dragKnob == "pan" ? PanText(next) : LevelText(next);
                InvalidateVisual();
            }

            return;
        }

        (int Row, int Step)? now = HitTest(at);
        if (painted is not null && dragRow >= 0 && now is { } paint && paint.Row == dragRow && paint.Step >= 0 && paint.Step < voices[dragRow].Length)
        {
            painted[paint.Step] = paintValue;
        }

        if (now != hover)
        {
            hover = now;
            ToolTip = TipAt(now);
            InvalidateVisual();
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        hover = null;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        MouseFocus.Take(this);
        Point at = e.GetPosition(this);
        if (HitTest(at) is not { } hit) return;
        DrumVoice voice = voices[hit.Row];
        switch (hit.Step)
        {
            case -1:
                Change(hit.Row, voice with { Mute = !voice.Mute });
                break;
            case -2:
                Listen?.Invoke(voice.Name);
                break;
            case -3 or -4:
                if (e.ClickCount == 2)
                {
                    Change(hit.Row, hit.Step == -3 ? voice with { Pan = 0 } : voice with { Level = 0 });
                    break;
                }

                dragKnob = hit.Step == -3 ? "pan" : "vol";
                dragRow = hit.Row;
                dragY = at.Y;
                dragStart = dragValue = hit.Step == -3 ? voice.Pan : voice.Level;
                CaptureMouse();
                break;
            default:
                if (hit.Step >= voice.Length) break;
                if (RackGestures.Nectar)
                {
                    // the left button sets a step and never clears it; Shift goes round its strength
                    char first = StepPatterns.Full(voice.Steps, width)[hit.Step];
                    StartPaint(hit.Row, ChannelRack.Set(voice.Steps, hit.Step, RackGestures.ClickValue(first, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift), key: false), width), hit.Step);
                    break;
                }

                string steps = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)
                    ? StepPatterns.CycleCell(voice.Steps, hit.Step, StepPatterns.DrumCycle, width)
                    : ChannelRack.Toggle(voice.Steps, hit.Step, width);
                StartPaint(hit.Row, steps, hit.Step);
                break;
        }

        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        Point at = e.GetPosition(this);
        if (HitTest(at) is not { } hit) return;
        DrumVoice voice = voices[hit.Row];
        if (hit.Step >= 0)
        {
            if (hit.Step < voice.Length) StartPaint(hit.Row, ChannelRack.Set(voice.Steps, hit.Step, '.', width), hit.Step);
            e.Handled = true;
            return;
        }

        if (hit.Step == -1)
        {
            Write?.Invoke(StepPatterns.ToggleSolo(voices, hit.Row));   // a right click on the light: solo
            e.Handled = true;
            return;
        }

        ContextMenu menu = new() { PlacementTarget = this, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        FillMenu?.Invoke(hit.Row, menu);
        ThingMenu.Open(menu, "step-editor-row");
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        EndDrag();
    }

    /// <inheritdoc/>
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        EndDrag();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (HitTest(e.GetPosition(this)) is not { Step: >= 0 } hit) return;
        DrumVoice voice = voices[hit.Row];
        if (hit.Step >= voice.Length || ChannelRack.IsRest(StepPatterns.Full(voice.Steps, width)[hit.Step])) return;   // the grid scrolls over a rest
        Change(hit.Row, voice with { Steps = ChannelRack.Nudge(voice.Steps, hit.Step, e.Delta > 0, width) });
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        EndDrag();
    }

    private void StartPaint(int row, string steps, int step)
    {
        painted = steps.ToCharArray();
        paintValue = painted[step];
        dragRow = row;
        CaptureMouse();
        InvalidateVisual();
    }

    private void EndDrag()
    {
        bool was = Dragging;
        TakeDrag();
        if (was && !Dragging) DragEnded?.Invoke();
    }

    private void TakeDrag()
    {
        int row = dragRow;
        if (row < 0 || row >= voices.Count)
        {
            dragRow = -1;
            return;
        }

        DrumVoice voice = voices[row];
        if (painted is not null)
        {
            string steps = new(painted);
            painted = null;
            dragRow = -1;
            ReleaseMouseCapture();
            if (steps != StepPatterns.Full(voice.Steps, width)) Change(row, voice with { Steps = steps });
            else InvalidateVisual();
            return;
        }

        if (dragKnob.Length > 0)
        {
            string knob = dragKnob;
            int value = dragValue;
            dragKnob = string.Empty;
            dragRow = -1;
            ReleaseMouseCapture();
            if (value != dragStart) Change(row, knob == "pan" ? voice with { Pan = value } : voice with { Level = value });
            else InvalidateVisual();
        }
    }

    private void Change(int row, DrumVoice next) => Write?.Invoke([.. voices.Select((v, i) => i == row ? next : v)]);

    // what is under a point: the row and the step, or -1 the light, -2 the name, -3 the pan knob, -4 the volume knob
    private (int Row, int Step)? HitTest(Point at)
    {
        int row = (int)Math.Floor((at.Y - 20) / RowHeight);
        if (at.Y < 20 || row < 0 || row >= voices.Count) return null;
        if (at.X >= LedX && at.X < PanX - 4) return (row, -1);
        if (at.X >= PanX && at.X < VolX - 4) return (row, -3);
        if (at.X >= VolX - 4 && at.X < NameX - 2) return (row, -4);
        if (at.X >= NameX && at.X < NameX + NameWidth) return (row, -2);
        for (int i = 0; i < width; i++)
        {
            double left = StepLeft(i);
            if (at.X >= left - 1 && at.X < left + StepWidth + 1) return (row, i);
        }

        return null;
    }

    private string? TipAt((int Row, int Step)? at)
    {
        if (at is not { } hit) return null;
        DrumVoice voice = voices[hit.Row];
        return hit.Step switch
        {
            -1 => voice.Mute ? $"{voice.Name} is muted: click to unmute, right click for solo" : $"{voice.Name}: click to mute, right click for solo",
            -2 => $"{voice.Name}: click to hear it, right click for its menu",
            -3 => PanText(voice.Pan) + " (drag up or down, double click: centre)",
            -4 => LevelText(voice.Level) + " (drag up or down, double click: 0 dB)",
            _ when hit.Step >= voice.Length => $"Step {hit.Step + 1}: beyond the {voice.Length} steps of {voice.Name} (they repeat)",
            _ => $"Step {hit.Step + 1}: {ChannelRack.Describe(StepPatterns.Full(voice.Steps, width)[hit.Step])}. Click: on or off, Shift+click: accent and ghost, "
                + "right click: off, drag: paint, wheel: velocity",
        };
    }

    private static void DrawLed(DrawingContext dc, Point ledAt, bool mute)
    {
        if (!mute) dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(0x90, 0x4C, 0xE0, 0x6A), Color.FromArgb(0, 0x4C, 0xE0, 0x6A)), null, ledAt, 10, 10);
        dc.DrawEllipse(Shade, null, new Point(ledAt.X, ledAt.Y + 1), 6, 6);
        Brush led = mute
            ? new RadialGradientBrush(Color.FromRgb(0x3A, 0x44, 0x3A), Color.FromRgb(0x18, 0x1E, 0x18)) { GradientOrigin = new Point(0.35, 0.3) }
            : new RadialGradientBrush(Color.FromRgb(0xC8, 0xFF, 0xD0), Color.FromRgb(0x2A, 0xB0, 0x48)) { GradientOrigin = new Point(0.35, 0.3) };
        dc.DrawEllipse(led, new Pen(Brushes.Black, 1), ledAt, 5, 5);
    }

    private static string PanText(int pan) => pan == 0 ? "Pan centre" : pan < 0 ? $"Pan {-pan} left" : $"Pan {pan} right";

    private static string LevelText(int level) => string.Create(CultureInfo.InvariantCulture, $"Level {level} dB");

    private void Knob(DrawingContext dc, Point centre, double share, bool fromMiddle, Brush line, Color accent)
    {
        share = Math.Clamp(share, 0, 1);
        if (StudioMaterials.On)
        {
            StudioMaterials.Knob(dc, centre, KnobRadius, share, fromMiddle ? 0.5 : 0, StudioMaterials.Pink, marks: false);
            return;
        }

        dc.DrawEllipse(Shade, null, new Point(centre.X + 1, centre.Y + 2), KnobRadius - 1, KnobRadius - 1);
        dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x18)), null, centre, KnobRadius + 1, KnobRadius + 1);
        dc.DrawEllipse(KnobFace, Edge, centre, KnobRadius - 2, KnobRadius - 2);
        const double Start = 135, Sweep = 270;
        double from = fromMiddle ? Start + (Sweep / 2) : Start;
        double to = Start + (Sweep * share);
        if (Math.Abs(to - from) > 0.5) dc.DrawGeometry(null, new Pen(new SolidColorBrush(accent), 2), Arc(centre, KnobRadius, Math.Min(from, to), Math.Max(from, to)));
        double angle = to * Math.PI / 180;
        dc.DrawLine(new Pen(Brushes.White, 1.5), centre, new Point(centre.X + (Math.Cos(angle) * (KnobRadius - 4)), centre.Y + (Math.Sin(angle) * (KnobRadius - 4))));
    }

    private static Geometry Arc(Point centre, double radius, double fromDeg, double toDeg)
    {
        Point P(double deg) => new(centre.X + (radius * Math.Cos(deg * Math.PI / 180)), centre.Y + (radius * Math.Sin(deg * Math.PI / 180)));
        StreamGeometry g = new();
        using (StreamGeometryContext c = g.Open())
        {
            c.BeginFigure(P(fromDeg), false, false);
            c.ArcTo(P(toDeg), new Size(radius, radius), 0, toDeg - fromDeg > 180, SweepDirection.Clockwise, true, false);
        }

        g.Freeze();
        return g;
    }

    private FormattedText Label(string s, double size, Brush brush, double dpi) =>
        new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, brush, dpi);

    private Brush Res(string key, Color fallback) => TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);

    private static Color Lighter(Color c, int by) => Color.FromRgb((byte)Math.Min(255, c.R + by), (byte)Math.Min(255, c.G + by), (byte)Math.Min(255, c.B + by));

    private static readonly Brush Shade = StaticFrozen.Of(new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)));
    private static readonly Pen Edge = StaticFrozen.Of(new Pen(new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x14)), 1));
    private static readonly Pen Highlight = StaticFrozen.Of(new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), 1));
    private static readonly Pen Shine = StaticFrozen.Of(new Pen(new SolidColorBrush(Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF)), 1));
    private static readonly Pen Bottom = StaticFrozen.Of(new Pen(new SolidColorBrush(Color.FromArgb(0x50, 0, 0, 0)), 1));
    private static readonly Brush KnobFace = StaticFrozen.Of(new RadialGradientBrush(Color.FromRgb(0x78, 0x78, 0x84), Color.FromRgb(0x26, 0x26, 0x2C))
    {
        GradientOrigin = new Point(0.35, 0.25),
        Center = new Point(0.45, 0.4),
        RadiusX = 0.7,
        RadiusY = 0.7,
    });

    private static Color Darker(Color c, int by) => Color.FromRgb((byte)Math.Max(0, c.R - by), (byte)Math.Max(0, c.G - by), (byte)Math.Max(0, c.B - by));

    private static Color Mix(Color a, Color b, double t) =>
        Color.FromRgb((byte)(a.R + ((b.R - a.R) * t)), (byte)(a.G + ((b.G - a.G) * t)), (byte)(a.B + ((b.B - a.B) * t)));
}
