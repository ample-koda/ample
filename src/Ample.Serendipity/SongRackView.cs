using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What the rack asks of the song; each call is one change that Undo takes back.</summary>
internal interface ISongRackHost
{
    /// <summary>Writes one value on steps of a row: a click, or a whole drag.</summary>
    void SetSteps(RackRow row, IReadOnlyList<RackCell> cells, char value, bool painted);

    /// <summary>The light of a row: the mute of a voice in the song, the mute of a line for listening.</summary>
    void Light(RackRow row, bool solo);

    /// <summary>Whether a row is heard now.</summary>
    bool Heard(RackRow row);

    /// <summary>The level in dB and the pan (-32 to 32) of the mixer input; null when a curve moves it.</summary>
    (double? Level, int? Pan) Strip(RackRow row);

    /// <summary>Writes the level or the pan of the mixer input.</summary>
    void SetStrip(RackRow row, bool pan, double value);

    /// <summary>Gives the row another input of its mixer.</summary>
    void MoveStrip(RackRow row, int to);

    /// <summary>Connects a sound that reaches no mixer.</summary>
    void Connect(RackRow row);

    /// <summary>Opens what the row is.</summary>
    void Open(RackRow row, bool notes);

    /// <summary>Fills the menu of a row.</summary>
    void FillMenu(RackRow row, ContextMenu menu);

    /// <summary>Renames the row.</summary>
    void Rename(RackRow row);

    /// <summary>Takes the row away.</summary>
    void Remove(RackRow row);

    /// <summary>Makes a second one of the row; a voice of a kit has no second one.</summary>
    void Duplicate(RackRow row);

    /// <summary>The notes a row draws, as compact text; empty for none.</summary>
    string NotesOf(RackRow row);

    /// <summary>Gives the file or the reason a row without notes shows.</summary>
    string About(RackRow row);

    /// <summary>What was clicked in the head of a block with patterns.</summary>
    void Head(RackRow row, RackHead part, UIElement at);

    /// <summary>The swing of the block of a row in percent.</summary>
    int Swing(RackRow row);

    /// <summary>Gives a voice or a channel a swing of its own; null for that of its block.</summary>
    void SetOwnSwing(RackRow row, int? percent);

    /// <summary>Why a sound cannot be dropped on a row (null: the empty place), or null when it can; and what it becomes.</summary>
    (string? Why, string Said) DropSays(string path, RackRow? row);

    /// <summary>A sound was dropped on a row, or on the empty place.</summary>
    void DropSound(string path, RackRow? row);
}

/// <summary>A button in the head of a block with patterns.</summary>
internal enum RackHead
{
    /// <summary>The pattern that is shown; it opens the list.</summary>
    Pattern,

    /// <summary>A new pattern.</summary>
    New,

    /// <summary>How many steps the pattern has.</summary>
    Steps,

    /// <summary>The swing of the block.</summary>
    Swing,

    /// <summary>Plays the pattern over and over.</summary>
    Loop,

    /// <summary>Takes every step out of the pattern.</summary>
    Clear,
}

/// <summary>
/// The channel rack of a whole song (issues 9 and 23), drawn: only the rows in view cost time. The left button sets steps and the right one clears them in the Nectar scheme; a drag is
/// one change of the song, asked for when the button comes up, and Escape asks for nothing. The keys: arrows, Enter, F2 and Delete.
/// </summary>
internal sealed class SongRackView : FrameworkElement
{
    /// <summary>The height of a row.</summary>
    public const double RowHeight = 28;

    /// <summary>Where the steps begin.</summary>
    public const double StepsX = 250;

    private const double LightX = 16, PanX = 42, VolX = 70, MixX = 90, MixWidth = 30, NameX = 126, NameSize = 116, StepWidth = 17, StepGap = 2, BeatGap = 5;
    private const double KnobRadius = 9;
    private readonly ISongRackHost host;
    private readonly Dictionary<string, IReadOnlyList<ThumbNote>> thumbs = new(StringComparer.Ordinal);
    private IReadOnlyList<RackRow> rows = [];
    private double beats = 4;
    private bool locked;
    private int focusRow, focusCell = -1;   // -1: the name
    private Drag? drag;
    private (int Row, string? Why, string Said, Point At)? dropping;

    /// <summary>Initializes a new instance of the <see cref="SongRackView"/> class.</summary>
    /// <param name="host">What makes the changes.</param>
    public SongRackView(ISongRackHost host)
    {
        this.host = host;
        Focusable = true;
        ClipToBounds = true;
        FocusVisualStyle = null;
        AllowDrop = true;
        AutomationProperties.SetName(this, "Channel rack");
        ToolTipService.SetInitialShowDelay(this, 500);
        Loaded += (_, _) =>
        {
            if (Scroller is { } s)
            {
                s.ScrollChanged -= Scrolled;
                s.ScrollChanged += Scrolled;
            }
        };
        GotKeyboardFocus += (_, _) => InvalidateVisual();
        LostKeyboardFocus += (_, _) => InvalidateVisual();
    }

    private enum Part
    {
        Light,
        Pan,
        Level,
        Mix,
        Name,
        Body,
    }

    /// <summary>Gets the rows shown.</summary>
    public IReadOnlyList<RackRow> Rows => rows;

    /// <summary>Gets a value indicating whether a drag goes on: then the rows wait.</summary>
    public bool Dragging => drag is not null;

    /// <summary>Raised when a drag ended, also one that was put aside.</summary>
    public event Action? DragEnded;

    private ScrollViewer? Scroller => Parent as ScrollViewer;

    /// <summary>Shows rows.</summary>
    /// <param name="next">The rows.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="readOnly">Whether nothing can be changed.</param>
    public void Show(IReadOnlyList<RackRow> next, double beatsPerBar, bool readOnly)
    {
        rows = next;
        beats = Math.Max(1, beatsPerBar);
        locked = readOnly;
        thumbs.Clear();
        focusRow = Math.Clamp(focusRow, 0, Math.Max(0, rows.Count - 1));
        focusCell = rows.Count > 0 && rows[focusRow].Steps is { } steps ? Math.Min(focusCell, steps.Count - 1) : -1;
        AutomationProperties.SetItemStatus(this, Status());
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>The buttons in the head of a block with patterns, with their places from left to right.</summary>
    /// <param name="row">The head.</param>
    /// <returns>The buttons.</returns>
    public static IEnumerable<(RackHead Part, double X, double Width)> HeadParts(RackRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        double x = StepsX;
        foreach ((RackHead part, double width) in new[]
                 {
                     (RackHead.Pattern, 150.0), (RackHead.New, 24.0), (RackHead.Steps, 76.0), (RackHead.Swing, 84.0), (RackHead.Loop, 60.0), (RackHead.Clear, 50.0),
                 })
        {
            yield return (part, x, width);
            x += width + 6;
        }
    }

    // a voice and a channel with steps or notes can have a swing of their own
    private static bool HasSwing(RackRow row) => row is { Kind: RackRowKind.Voice } or { Kind: RackRowKind.Channel, Loop: false };

    private static RackHead? HeadAt(RackRow row, double x)
    {
        foreach ((RackHead part, double left, double width) in HeadParts(row)) if (x >= left && x < left + width) return part;
        return null;
    }

    /// <inheritdoc/>
    protected override void OnDragOver(DragEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnDragOver(e);
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files) return;
        e.Handled = true;
        Point at = e.GetPosition(this);
        int row = (int)Math.Floor(at.Y / RowHeight);
        if (row >= rows.Count || row < 0) row = -1;
        (string? why, string said) = host.DropSays(files[0], row < 0 ? null : rows[row]);
        e.Effects = why is null ? DragDropEffects.Copy : DragDropEffects.None;
        dropping = (row, why, said, at);
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnDragLeave(DragEventArgs e)
    {
        base.OnDragLeave(e);
        dropping = null;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnDrop(DragEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnDrop(e);
        dropping = null;
        InvalidateVisual();
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files) return;
        e.Handled = true;
        int row = (int)Math.Floor(e.GetPosition(this).Y / RowHeight);
        host.DropSound(files[0], row >= 0 && row < rows.Count ? rows[row] : null);
    }

    /// <summary>The left edge of a step.</summary>
    /// <param name="row">The row.</param>
    /// <param name="index">The step in the row, from 0.</param>
    /// <returns>The place.</returns>
    public double StepLeft(RackRow row, int index)
    {
        RackCell cell = row.Steps![index];
        int bar = BarSize(row, cell.Bar), perBeat = Math.Max(1, (int)Math.Round(bar / beats));
        int groups = (cell.Bar * (int)Math.Ceiling((double)row.Width / Math.Max(1, (int)Math.Round(row.Width / beats)))) + (cell.Step / perBeat);
        return StepsX + (index * (StepWidth + StepGap)) + (groups * BeatGap);
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        double width = StepsX + 220;
        if (rows.Any(r => r.Kind == RackRowKind.Block)) width = Math.Max(width, HeadParts(rows.First(r => r.Kind == RackRowKind.Block)).Max(p => p.X + p.Width) + 12);
        foreach (RackRow row in rows)
        {
            if (row.Steps is { Count: > 0 } steps) width = Math.Max(width, StepLeft(row, steps.Count - 1) + StepWidth + 12);
        }

        return new Size(width, Math.Max(1, rows.Count) * RowHeight);
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        DrawingContext dc = drawingContext;
        Brush back = Res("Back"), panel = Res("Panel"), text = Res("Text"), muted = Res("Muted"), line = Res("Line"), accent = Res("Accent");
        dc.DrawRectangle(back, null, new Rect(0, 0, ActualWidth, ActualHeight));
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (rows.Count == 0)
        {
            dc.DrawText(Label("No instrument yet. Add your first one below.", 12, muted, dpi), new Point(12, 6));
            DrawDropping(dc, text, accent, dpi);
            return;
        }

        (int first, int last) = ChannelRackSong.Visible(rows.Count, RowHeight, Scroller?.VerticalOffset ?? 0, Scroller is { ViewportHeight: > 0 } s ? s.ViewportHeight : ActualHeight, 2);
        for (int r = first; r < last; r++) DrawRow(dc, r, panel, text, muted, line, accent, dpi);
        DrawDropping(dc, text, accent, dpi);
    }

    // where a sound will land, in words beside the mouse
    private void DrawDropping(DrawingContext dc, Brush text, Brush accent, double dpi)
    {
        if (dropping is not { } d) return;
        if (d.Why is null && d.Row >= 0) dc.DrawRectangle(null, new Pen(accent, 2), new Rect(2, (d.Row * RowHeight) + 1, Math.Max(4, ActualWidth - 4), RowHeight - 2));
        FormattedText words = Label(d.Why ?? d.Said, 11.5, text, dpi, 360);
        Point at = new(Math.Clamp(d.At.X + 14, 4, Math.Max(4, ActualWidth - words.Width - 12)), Math.Max(2, d.At.Y - 20));
        dc.DrawRoundedRectangle(Res("Chrome"), new Pen(d.Why is null ? accent : Res("Muted"), 1), new Rect(at.X - 6, at.Y - 3, words.Width + 12, words.Height + 6), 3, 3);
        dc.DrawText(words, at);
    }

    /// <inheritdoc/>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
        Focus();
        if (drag is not null || Hit(e.GetPosition(this)) is not { } hit) return;
        bool right = e.ChangedButton == MouseButton.Right;
        RackRow row = rows[hit.Row];
        focusRow = hit.Row;
        focusCell = hit.Cell;
        AutomationProperties.SetItemStatus(this, Status());   // a click on a name changes no step, so nothing else says the new place
        e.Handled = true;
        InvalidateVisual();
        switch (hit.Part)
        {
            case Part.Light:
                if (row.Kind != RackRowKind.Closed && !(row.Inside && locked)) host.Light(row, right);
                return;
            case Part.Name:
                if (right) Menu(row);
                else host.Open(row, notes: false);
                return;
            case Part.Pan when HasSwing(row) && !locked && !right:
                if (e.ClickCount == 2)
                {
                    host.SetOwnSwing(row, null);
                    return;
                }

                double now = row.Swing ?? host.Swing(row);
                drag = new Drag(hit.Row, Part.Pan, e.ChangedButton) { Y = e.GetPosition(this).Y, From = now, Value = now };
                CaptureMouse();
                return;
            case Part.Mix when row.Mixer is null && !row.Inside:
                if (!locked && !right) host.Connect(row);
                return;
            case Part.Pan or Part.Level or Part.Mix when row.Mixer is { } mixer && !row.Inside && !locked && !right:
                (double? level, int? pan) = host.Strip(row);
                double? from = hit.Part == Part.Mix ? mixer.Lane : hit.Part == Part.Pan ? pan : level;
                if (from is not { } start) return;   // a curve moves it: it is changed there
                if (hit.Part != Part.Mix && e.ClickCount == 2)
                {
                    host.SetStrip(row, hit.Part == Part.Pan, 0);
                    return;
                }

                drag = new Drag(hit.Row, hit.Part, e.ChangedButton) { Y = e.GetPosition(this).Y, From = start, Value = start };
                CaptureMouse();
                return;
            case Part.Body when row.Steps is not null:
                if (locked || hit.Cell < 0) return;
                drag = new Drag(hit.Row, Part.Body, e.ChangedButton) { Paint = RackGestures.PaintValue(right, row.Steps[hit.Cell].Value, RackGestures.Nectar), Last = hit.Cell };
                drag.Cells.Add(hit.Cell);
                CaptureMouse();
                return;
            case Part.Body when row.Kind == RackRowKind.Block:
                if (right) Menu(row);
                else if (HeadAt(row, e.GetPosition(this).X) is { } button && !(locked && button is not (RackHead.Pattern or RackHead.Loop))) host.Head(row, button, this);
                return;
            case Part.Body when !right:
                host.Open(row, notes: true);
                return;
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point at = e.GetPosition(this);
        if (drag is not { } d)
        {
            ToolTip = Hit(at) is { } over ? Tip(over.Row, over.Part) : null;
            return;
        }

        if (d.Part == Part.Body)
        {
            // every step between the last place and this one, also when the mouse goes fast
            if (rows[d.Row].Steps is not { } steps || CellAt(rows[d.Row], at.X) is not (>= 0 and var cell) || cell == d.Last) return;
            for (int i = Math.Min(cell, d.Last); i <= Math.Max(cell, d.Last) && i < steps.Count; i++) d.Cells.Add(i);
            d.Last = cell;
            d.Moved = true;
        }
        else
        {
            double up = d.Y - at.Y;
            double next = d.Part switch
            {
                Part.Mix => Math.Clamp(d.From + Math.Round(up / 12), 0, 15),
                Part.Pan when HasSwing(rows[d.Row]) => Math.Clamp(Math.Round(d.From + (up / 2)), 0, 60),
                Part.Pan => Math.Clamp(d.From + Math.Round(up / 3), -32, 32),
                _ => Math.Clamp(d.From + (Math.Round(up / 3 * 2) / 2), -60, 12),
            };
            if (Math.Abs(up) > 3) d.Moved = true;
            if (next.Equals(d.Value)) return;
            d.Value = next;
            ToolTip = d.Part == Part.Mix ? $"Strip {next + 1:0}" : HasSwing(rows[d.Row]) ? $"Swing {next:0}%" : d.Part == Part.Pan ? PanText((int)next) : LevelText(next);
        }

        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (drag is not { } d || e.ChangedButton != d.Button) return;
        e.Handled = true;
        drag = null;
        ReleaseMouseCapture();
        InvalidateVisual();
        if (d.Row < rows.Count) Finish(rows[d.Row], d);
        DragEnded?.Invoke();
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        PutAside();
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        if (e.Key == Key.Escape && drag is not null)
        {
            PutAside();
            e.Handled = true;
            return;
        }

        if (rows.Count > 0 && drag is null && KeyMap.FromPress(e.Key, e.SystemKey, Keyboard.Modifiers) is { } chord
            && KeyMap.ViewCommandFor(TimelineView.OwnKeys(), "rack", chord) is { } command)
        {
            if (command.Id == "rack-duplicate" && !locked) host.Duplicate(rows[focusRow]);
            else if (command.Id == "rack-deselect") focusCell = -1;
            AutomationProperties.SetItemStatus(this, Status());
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (rows.Count == 0 || drag is not null || (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0) return;
        RackRow row = rows[focusRow];
        int steps = row.Steps?.Count ?? 0;
        switch (e.Key)
        {
            case Key.Up or Key.Down:
                focusRow = Math.Clamp(focusRow + (e.Key == Key.Down ? 1 : -1), 0, rows.Count - 1);
                focusCell = rows[focusRow].Steps is { } next ? Math.Min(focusCell, next.Count - 1) : -1;
                break;
            case Key.Right when focusCell < steps - 1: focusCell++; break;
            case Key.Left when focusCell >= 0: focusCell--; break;
            case Key.Enter when focusCell >= 0 && !locked:
                RackCell cell = row.Steps![focusCell];
                host.SetSteps(row, [cell], RackGestures.ClickValue(cell.Value, Keyboard.Modifiers == ModifierKeys.Shift, key: true), painted: false);
                break;
            case Key.Enter: host.Open(row, notes: false); break;
            case Key.F2 when !locked: host.Rename(row); break;
            case Key.Delete when !locked && focusCell < 0: host.Remove(row); break;
            case Key.Apps: Menu(row); break;
            default: return;
        }

        e.Handled = true;
        BringIntoView(new Rect(focusCell < 0 || rows[focusRow].Steps is null ? 0 : StepLeft(rows[focusRow], focusCell), focusRow * RowHeight, 40, RowHeight));
        AutomationProperties.SetItemStatus(this, Status());
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new DrawnViewPeer(this, "SongRackView");

    private static string PanText(int pan) => pan == 0 ? "Pan centre" : pan < 0 ? $"Pan {-pan} left" : $"Pan {pan} right";

    private static string LevelText(double level) => string.Create(CultureInfo.InvariantCulture, $"Level {level:0.#} dB");

    private static int BarSize(RackRow row, int bar) => bar < row.BarSizes.Count ? row.BarSizes[bar] : row.Width;

    private static FormattedText Label(string s, double size, Brush brush, double dpi, double room = 0)
    {
        FormattedText made = new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, brush, dpi);
        if (room <= 0) return made;
        made.MaxTextWidth = room;
        made.MaxLineCount = 1;
        made.Trimming = TextTrimming.CharacterEllipsis;
        return made;
    }

    private void Scrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.VerticalChange != 0 || e.HorizontalChange != 0 || e.ViewportHeightChange != 0 || e.ViewportWidthChange != 0) InvalidateVisual();
    }

    private void Finish(RackRow row, Drag d)
    {
        switch (d.Part)
        {
            case Part.Body when row.Steps is { } steps:
                RackCell first = steps[Math.Min(d.Last, steps.Count - 1)];
                if (d.Moved || d.Button == MouseButton.Right)
                {
                    List<RackCell> cells = [.. d.Cells.Where(i => i < steps.Count).Order().Select(i => steps[i])];
                    // a step that sounds keeps its strength when a drag turns steps on
                    List<RackCell> changed = [.. cells.Where(c => d.Paint == '.' ? SequenceSteps.IsHit(c.Value) : !SequenceSteps.IsHit(c.Value))];
                    if (changed.Count > 0) host.SetSteps(row, changed, d.Paint, painted: true);
                    return;
                }

                bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                char value = RackGestures.Nectar ? RackGestures.ClickValue(first.Value, shift, key: false) : NextStep(first.Value);
                if (value != first.Value) host.SetSteps(row, [first], value, painted: false);
                return;
            case Part.Mix:
                if (!d.Moved) Menu(row, strips: true);
                else if (!d.Value.Equals(d.From)) host.MoveStrip(row, (int)d.Value);
                return;
            case Part.Pan when HasSwing(row):
                if (!d.Value.Equals(d.From)) host.SetOwnSwing(row, (int)d.Value);
                return;
            default:
                if (!d.Value.Equals(d.From)) host.SetStrip(row, d.Part == Part.Pan, d.Value);
                return;
        }
    }

    // the order a click goes through in the AMPLE scheme: rest, hit, accent, ghost
    private static char NextStep(char value)
    {
        int at = StepPatterns.DrumCycle.ToList().IndexOf(value);
        return StepPatterns.DrumCycle[(at + 1) % StepPatterns.DrumCycle.Count];
    }

    private void PutAside()
    {
        if (drag is null) return;
        drag = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        InvalidateVisual();
        DragEnded?.Invoke();
    }

    private void Menu(RackRow row, bool strips = false)
    {
        ContextMenu menu = new() { PlacementTarget = this, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        if (strips && row.Mixer is { } mixer)
        {
            for (int i = 0; i < 16; i++)
            {
                int to = i;
                MenuItem item = new() { Header = $"Strip {i + 1}", IsChecked = i == mixer.Lane };
                item.Click += (_, _) => { if (to != mixer.Lane) host.MoveStrip(row, to); };
                menu.Items.Add(item);
            }
        }
        else
        {
            host.FillMenu(row, menu);
        }

        if (menu.Items.Count > 0) menu.IsOpen = true;
    }

    private (int Row, Part Part, int Cell)? Hit(Point at)
    {
        int row = (int)Math.Floor(at.Y / RowHeight);
        if (row < 0 || row >= rows.Count || at.X < 0) return null;
        Part part = at.X < PanX - KnobRadius - 3 ? Part.Light : at.X < PanX + KnobRadius + 3 ? Part.Pan : at.X < MixX - 2 ? Part.Level : at.X < NameX - 4 ? Part.Mix
            : at.X < NameX + NameSize ? Part.Name : Part.Body;
        return (row, part, part == Part.Body && rows[row].Steps is not null ? CellAt(rows[row], at.X) : -1);
    }

    private int CellAt(RackRow row, double x)
    {
        if (row.Steps is not { Count: > 0 } steps) return -1;
        int guess = Math.Clamp((int)((x - StepsX) / (StepWidth + StepGap)), 0, steps.Count - 1);
        while (guess > 0 && StepLeft(row, guess) > x) guess--;
        return x >= StepLeft(row, guess) && x < StepLeft(row, guess) + StepWidth + StepGap ? guess : -1;
    }

    private string Tip(int at, Part part)
    {
        RackRow row = rows[at];
        return part switch
        {
            Part.Light when row.Kind == RackRowKind.Closed => row.Why,
            Part.Light when row.Inside => $"{(row.Mute ? "Unmute" : "Mute")} {row.Name} in the song",
            Part.Light => "Click to mute, right-click to hear only this one. This does not change the song.",
            Part.Pan when HasSwing(row) => row.Swing is { } swing
                ? $"Swing {swing:0.##}%, its own (drag up or down, double click: that of {row.Block})"
                : $"Swing {host.Swing(row)}%, that of {row.Block} (drag up or down for its own)",
            Part.Pan or Part.Level or Part.Mix when row.Inside => $"The pan, the level and the strip belong to {row.Block}.",
            Part.Pan or Part.Level or Part.Mix when row.Mixer is null => "This sound has no strip in the mixer. Click to connect it if nothing plays it yet.",
            Part.Pan => host.Strip(row).Pan is { } pan ? PanText(pan) + " (drag up or down, double click: centre)" : "A curve moves the pan: change it in Properties.",
            Part.Level => host.Strip(row).Level is { } level ? LevelText(level) + " (drag up or down, double click: 0 dB)" : "A curve moves the level: change it in Properties.",
            Part.Mix => $"Strip {row.Mixer!.Value.Lane + 1} of {row.Mixer.Value.Block}. Drag up or down for another one, click for the list.",
            Part.Name => row.Kind == RackRowKind.Closed ? row.Why : $"{row.NoSound ?? row.Name + "."} Click opens it, right click gives the menu.",
            _ when row.Steps is not null => RackGestures.Nectar
                ? "Click to set a step, right-click to clear it. Shift+click changes the strength." : "Click to change the strength, right-click to clear.",
            _ when row.Kind == RackRowKind.Block => HeadTip(row, HeadAt(row, Mouse.GetPosition(this).X)),
            _ => row.Why.Length > 0 ? row.Why : row.Kind == RackRowKind.Sound ? host.About(row) : $"Open the notes of {row.Clip ?? row.Name}",
        };
    }

    private string HeadTip(RackRow row, RackHead? part) => part switch
    {
        RackHead.Pattern => "The pattern that is shown: click for the list",
        RackHead.New => "A new pattern, with empty steps",
        RackHead.Steps => "How many steps the pattern has: click for another length",
        RackHead.Swing => "How much later the steps between the beats come. It counts for every pattern of this block; a row can have its own.",
        RackHead.Loop => "Repeats this pattern. Click again to stop.",
        RackHead.Clear => "Take every step out of this pattern",
        _ => $"The patterns of {row.Name}",
    };

    private string Status()
    {
        if (rows.Count == 0) return "empty";
        RackRow row = rows[focusRow];
        string place = focusCell >= 0 && row.Steps is { } steps ? $", step {focusCell + 1} {(SequenceSteps.IsHit(steps[focusCell].Value) ? "on" : "off")}" : string.Empty;
        return $"{rows.Count} rows; {row.Block} {row.Name}{place}";
    }

    private void DrawRow(DrawingContext dc, int r, Brush panel, Brush text, Brush muted, Brush line, Brush accent, double dpi)
    {
        RackRow row = rows[r];
        double top = r * RowHeight, mid = top + (RowHeight / 2);
        Drag? mine = drag?.Row == r ? drag : null;
        dc.DrawRectangle(panel, null, new Rect(2, top + 1, ActualWidth - 4, RowHeight - 2));
        if (row.Kind != RackRowKind.Closed)
        {
            bool heard = host.Heard(row);
            dc.DrawEllipse(heard ? LightOn : LightOff, new Pen(line, 1), new Point(LightX, mid), 5, 5);
        }

        if (!row.Inside) DrawStrip(dc, row, mine, mid, text, line, accent, dpi);
        else if (HasSwing(row))
        {
            double swing = mine?.Part == Part.Pan ? mine.Value : row.Swing ?? host.Swing(row);
            Knob(dc, new Point(PanX, mid), swing / 60, line, row.Swing is null && mine is null ? line : accent);   // grey: that of the block
        }

        double indent = row.Inside ? 10 : 0;
        Rect name = new(NameX + indent, top + 4, NameSize - indent, RowHeight - 8);
        dc.DrawRoundedRectangle(Res("Field"), new Pen(r == focusRow && focusCell < 0 && IsKeyboardFocused ? accent : line, 1), name, 3, 3);
        Brush nameInk = row.NoSound is not null ? Res("Warning") : row.Kind == RackRowKind.Closed ? muted : text;
        FormattedText label = Label(row.Name, 12, nameInk, dpi, name.Width - 12);
        dc.DrawText(label, new Point(name.X + 6, name.Y + ((name.Height - label.Height) / 2)));

        if (row.Steps is { } steps)
        {
            double left = Scroller?.HorizontalOffset ?? 0, right = left + (Scroller is { ViewportWidth: > 0 } view ? view.ViewportWidth : ActualWidth);
            int bar = -1, perBeat = 1;
            for (int i = 0; i < steps.Count; i++)
            {
                RackCell cell = steps[i];
                if (cell.Bar != bar)
                {
                    bar = cell.Bar;
                    perBeat = Math.Max(1, (int)Math.Round(BarSize(row, bar) / beats));
                }

                char value = mine is { Part: Part.Body } && mine.Cells.Contains(i) && (mine.Moved || mine.Button == MouseButton.Right)
                    ? mine.Paint == 'x' && SequenceSteps.IsHit(cell.Value) ? cell.Value : mine.Paint
                    : cell.Value;
                int strength = ChannelRack.Level(value);
                Rect box = new(StepLeft(row, i), top + 4, StepWidth, RowHeight - 8);
                if (box.Right < left || box.Left > right) continue;   // a long pattern draws what is in view
                dc.PushOpacity(row.Mute ? 0.5 : 1);
                dc.DrawRoundedRectangle(cell.Step / perBeat % 2 == 1 ? StepOdd : StepEven, null, box, 2, 2);
                if (strength > 0)
                {
                    dc.PushOpacity(0.35 + (0.65 * strength / 9.0));
                    dc.DrawRoundedRectangle(accent, null, box, 2, 2);
                    dc.Pop();
                }

                dc.Pop();
                if (r == focusRow && i == focusCell && IsKeyboardFocused) dc.DrawRoundedRectangle(null, new Pen(text, 1), box, 2, 2);
            }

            return;
        }

        if (row.Kind == RackRowKind.Block)
        {
            string shown = rows.Skip(r + 1).FirstOrDefault(n => n.Block == row.Block)?.Pattern is { Length: > 0 } p ? p : "none";
            if (row.Type == "drums" && shown == DrumPatternSet.Main) shown = "main pattern";
            foreach ((RackHead part, double x, double wide) in HeadParts(row))
            {
                string says = part switch
                {
                    RackHead.Pattern => shown + " ▾",
                    RackHead.New => "+",
                    RackHead.Steps => rows.Skip(r + 1).FirstOrDefault(n => n.Block == row.Block && n.Kind is RackRowKind.Voice or RackRowKind.Channel) is { } inside
                        ? $"{inside.Width * inside.Bars} steps ▾" : "steps",
                    RackHead.Swing => $"swing {host.Swing(row)}% ▾",
                    RackHead.Loop => "▶ Loop",
                    _ => "Clear",
                };
                Rect box = new(x, top + 4, wide, RowHeight - 8);
                dc.DrawRoundedRectangle(Res("Field"), new Pen(line, 1), box, 3, 3);
                FormattedText said = Label(says, 11, text, dpi, wide - 10);
                dc.DrawText(said, new Point(x + 5, mid - (said.Height / 2)));
            }

            return;
        }

        string words = row.Kind switch
        {
            RackRowKind.Closed => row.Why,
            RackRowKind.Sound => host.About(row),
            _ => string.Empty,
        };
        double room = Math.Max(120, Math.Min(ActualWidth, (Scroller?.HorizontalOffset ?? 0) + (Scroller?.ViewportWidth ?? ActualWidth)) - StepsX - 10);
        if (words.Length > 0)
        {
            FormattedText shown = Label(words, 11, muted, dpi, room);
            dc.DrawText(shown, new Point(StepsX, mid - (shown.Height / 2)));
            return;
        }

        string key = row.Block + "/" + row.Name;
        if (!thumbs.TryGetValue(key, out IReadOnlyList<ThumbNote>? notes))
        {
            string written = host.NotesOf(row);
            int bars = row.Kind == RackRowKind.Channel ? row.Bars
                : written.Length == 0 || !RowRollWindow.Playable(written) ? 1
                : RowRoll.Read(written).Select(n => n.Bar).DefaultIfEmpty(1).Max();
            thumbs[key] = notes = PatternThumb.Notes([written], bars, beats);
        }

        Rect picture = new(StepsX, top + 4, Math.Min(room, 420), RowHeight - 8);
        dc.DrawRectangle(Res("Field"), null, picture);
        if (notes.Count == 0) dc.DrawText(Label(host.About(row), 11, muted, dpi, picture.Width - 12), new Point(picture.X + 6, picture.Y + 2));
        foreach (ThumbNote n in notes)
        {
            dc.DrawRectangle(accent, null, new Rect(picture.X + (n.X * picture.Width), picture.Y + 1 + (n.Y * (picture.Height - 5)), Math.Max(1, n.Width * picture.Width), 3));
        }
    }

    private void DrawStrip(DrawingContext dc, RackRow row, Drag? mine, double mid, Brush text, Brush line, Brush accent, double dpi)
    {
        if (row.Mixer is not { } mixer)
        {
            FormattedText words = Label("connect", 11, accent, dpi);
            dc.DrawText(words, new Point(NameX - words.Width - 8, mid - (words.Height / 2)));
            return;
        }

        (double? level, int? pan) = host.Strip(row);
        double at = mine?.Part == Part.Pan ? mine.Value : pan ?? 0, db = mine?.Part == Part.Level ? mine.Value : level ?? 0;
        Knob(dc, new Point(PanX, mid), (at + 32) / 64, line, pan is null ? line : accent);
        Knob(dc, new Point(VolX, mid), (db + 60) / 72, line, level is null ? line : accent);
        Rect box = new(MixX, mid - 9, MixWidth, 18);
        dc.DrawRoundedRectangle(Res("Field"), new Pen(mine?.Part == Part.Mix && !mine.Value.Equals(mine.From) ? accent : line, 1), box, 3, 3);
        FormattedText number = Label(((mine?.Part == Part.Mix ? (int)mine.Value : mixer.Lane) + 1).ToString(CultureInfo.InvariantCulture), 11, text, dpi);
        dc.DrawText(number, new Point(box.X + ((box.Width - number.Width) / 2), box.Y + ((box.Height - number.Height) / 2)));
    }

    private static void Knob(DrawingContext dc, Point centre, double share, Brush line, Brush hand)
    {
        dc.DrawEllipse(KnobFace, new Pen(line, 1), centre, KnobRadius, KnobRadius);
        double angle = (135 + (270 * Math.Clamp(share, 0, 1))) * Math.PI / 180;
        dc.DrawLine(new Pen(hand, 2), centre, new Point(centre.X + (Math.Cos(angle) * (KnobRadius - 2)), centre.Y + (Math.Sin(angle) * (KnobRadius - 2))));
    }

    private Brush Res(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;

    private static readonly Brush LightOn = StaticFrozen.Of(new SolidColorBrush(StudioTheme.Rgb(0x4C, 0xE0, 0x6A)));
    private static readonly Brush LightOff = StaticFrozen.Of(new SolidColorBrush(StudioTheme.Rgb(0x2A, 0x32, 0x2A)));
    private static readonly Brush StepEven = StaticFrozen.Of(new SolidColorBrush(StudioTheme.Rgb(0x55, 0x55, 0x60)));
    private static readonly Brush StepOdd = StaticFrozen.Of(new SolidColorBrush(StudioTheme.Rgb(0x66, 0x44, 0x50)));
    private static readonly Brush KnobFace = StaticFrozen.Of(new SolidColorBrush(StudioTheme.Rgb(0x30, 0x30, 0x36)));

    private sealed class Drag(int row, Part part, MouseButton button)
    {
        public int Row { get; } = row;

        public Part Part { get; } = part;

        public MouseButton Button { get; } = button;

        public HashSet<int> Cells { get; } = [];

        public char Paint { get; init; } = 'x';

        public int Last { get; set; } = -1;

        public double Y { get; init; }

        public double From { get; init; }

        public double Value { get; set; }

        public bool Moved { get; set; }
    }
}
