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

    /// <summary>Sets how hard steps sound, 1 to 9.</summary>
    void SetStrengths(RackRow row, IReadOnlyList<(RackCell Cell, int Strength)> cells)
    {
    }

    /// <summary>Cuts, copies, pastes or turns the steps of a row.</summary>
    /// <param name="row">The row.</param>
    /// <param name="command">rack-cut, rack-copy, rack-paste, rack-left or rack-right.</param>
    void Steps(RackRow row, string command)
    {
    }

    /// <summary>Moves a row one place.</summary>
    /// <param name="row">The row.</param>
    /// <param name="up">True for up.</param>
    void MoveRow(RackRow row, bool up)
    {
    }

    /// <summary>The light of a row: the mute of a voice in the song, the mute of a line for listening.</summary>
    void Light(RackRow row, bool solo);

    /// <summary>Whether a row is heard now.</summary>
    bool Heard(RackRow row);

    /// <summary>The level in dB and the pan (-32 to 32) of the mixer input; null when a curve moves it.</summary>
    (double? Level, int? Pan) Strip(RackRow row);

    /// <summary>Writes the level or the pan of the mixer input.</summary>
    void SetStrip(RackRow row, bool pan, double value);

    /// <summary>A double click on the pan or level of a row: its default, unless a curve or a control moves it.</summary>
    /// <param name="row">The row.</param>
    /// <param name="pan">True for the pan.</param>
    void ResetStrip(RackRow row, bool pan);

    /// <summary>Opens the menu of the volume or the pan of a row.</summary>
    /// <param name="row">The row.</param>
    /// <param name="pan">Whether it is the pan.</param>
    /// <param name="at">What the menu belongs to.</param>
    void KnobMenu(RackRow row, bool pan, FrameworkElement at)
    {
    }

    /// <summary>Gives the row another input of its mixer.</summary>
    void MoveStrip(RackRow row, int to);

    /// <summary>Connects a sound that reaches no mixer.</summary>
    void Connect(RackRow row);

    /// <summary>The inputs the mixer of a row can have.</summary>
    int Strips(RackRow row) => 16;

    /// <summary>The menu to add an instrument, at the mouse.</summary>
    void AddHere()
    {
    }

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

    /// <summary>The small drawing of the notes of a row (AMPLE Metal), or null when there is none yet.</summary>
    NoteArt? ArtOf(RackRow row) => null;

    /// <summary>Whether the sound of a row is the one that is chosen in the song.</summary>
    bool Chosen(RackRow row) => false;

    /// <summary>What was clicked in the head of a block with patterns.</summary>
    void Head(RackRow row, RackHead part, UIElement at);

    /// <summary>Does one thing with several voices or channels of a block, as one change.</summary>
    /// <param name="many">The rows, from the top down.</param>
    /// <param name="what">What is done.</param>
    void Many(IReadOnlyList<RackRow> many, RackMany what)
    {
    }

    /// <summary>Fills the menu of several rows.</summary>
    /// <param name="many">The rows, from the top down.</param>
    /// <param name="menu">The menu.</param>
    void FillManyMenu(IReadOnlyList<RackRow> many, ContextMenu menu)
    {
    }

    /// <summary>Plays the sound of a row once.</summary>
    /// <param name="row">The row.</param>
    void Hear(RackRow row)
    {
    }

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

    /// <summary>Another sound in the block.</summary>
    Sound,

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
internal sealed partial class SongRackView : FrameworkElement
{
    /// <summary>Where the steps begin.</summary>
    public static double StepsX => StudioMaterials.On ? StudioSizes.RackSteps : 250;

    private const double PanX = 42, VolX = 70, MixX = 90, MixWidth = 30, LeastStep = 17, StepGap = 2;
    private const double KnobRadius = 9;
    private readonly ISongRackHost host;
    private readonly Dictionary<string, (IReadOnlyList<ThumbNote> Notes, int Bars)> thumbs = new(StringComparer.Ordinal);
    private IReadOnlyList<RackRow> rows = [];      // with the heads of the groups in AMPLE Metal
    private IReadOnlyList<RackRow> songRows = [];
    private double stepWidth = LeastStep;
    private double beats = 4;
    private bool locked;
    private int focusRow, focusCell = -1;   // -1: the name
    private readonly HashSet<(string Block, string Name, RackRowKind Kind)> picked = [];   // the voices or channels of one block that are chosen together
    private (string Block, string Name, RackRowKind Kind)? follow;   // a row that was moved: the choice goes along
    private Drag? drag;
    private bool strengths;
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
        AddVisualChild(head);   // without it WPF does not know the layer of the play line, and a new drawing of it can stay unseen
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
        WatchZoom();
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
    public IReadOnlyList<RackRow> Rows => songRows;

    /// <summary>Gets a value indicating whether a drag goes on: then the rows wait.</summary>
    public bool Dragging => drag is not null;

    /// <summary>Gets or sets a value indicating whether the steps show and change how hard they sound: a bar in every step that sounds.</summary>
    public bool Strengths
    {
        get => strengths;
        set
        {
            strengths = value;
            StrengthsChanged?.Invoke();
            InvalidateVisual();
        }
    }

    /// <summary>Raised when <see cref="Strengths"/> changed.</summary>
    public event Action? StrengthsChanged;

    /// <summary>The strength at a height in a step: the top is 9.</summary>
    /// <param name="y">The place.</param>
    /// <param name="top">The top of the row.</param>
    /// <returns>1 to 9.</returns>
    internal static int StrengthAt(double y, double top) => Math.Clamp((int)Math.Ceiling((top + RowHeight - 3 - y) / (RowHeight - 5) * 9), 1, 9);

    /// <summary>Raised when a drag ended, also one that was put aside.</summary>
    public event Action? DragEnded;

    private ScrollViewer? Scroller => Parent as ScrollViewer;

    /// <summary>Shows rows.</summary>
    /// <param name="next">The rows.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="readOnly">Whether nothing can be changed.</param>
    public void Show(IReadOnlyList<RackRow> next, double beatsPerBar, bool readOnly)
    {
        songRows = next;
        IReadOnlyList<RackRow> found = Found(next, search);
        rows = StudioMaterials.On ? InGroups(found) : found;
        beats = Math.Max(1, beatsPerBar);
        locked = readOnly;
        thumbs.Clear();
        if (follow is { } moved)
        {
            follow = null;
            for (int i = 0; i < rows.Count; i++) if ((rows[i].Block, rows[i].Name, rows[i].Kind) == moved) focusRow = i;
        }

        focusRow = Math.Clamp(focusRow, 0, Math.Max(0, rows.Count - 1));
        if (focusRow + 1 < rows.Count && rows[focusRow].Kind == RackRowKind.Group) focusRow++;
        focusCell = rows.Count > 0 && rows[focusRow].Steps is { } steps ? Math.Min(focusCell, steps.Count - 1) : -1;
        AutomationProperties.SetItemStatus(this, Status());
        FitSteps();   // the first rows can come after the view got its width, and then nothing else asks for it
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Gets or sets the text that a channel, its instrument or its pattern has in its name; empty for all.</summary>
    internal string Search
    {
        get => search;
        set
        {
            if (search == value.Trim()) return;
            search = value.Trim();
            Show(songRows, beats, locked);
        }
    }

    private string search = string.Empty;

    /// <summary>The rows of the instruments that have a text in one of their names; an instrument keeps all its rows.</summary>
    /// <param name="all">The rows.</param>
    /// <param name="text">The text.</param>
    /// <returns>The rows.</returns>
    internal static IReadOnlyList<RackRow> Found(IReadOnlyList<RackRow> all, string text)
    {
        if (text.Length == 0) return all;
        HashSet<string> blocks = [.. all.Where(r => r.Kind != RackRowKind.Group && new[] { r.Block, r.Name, r.Pattern, r.Clip }
            .Any(n => n?.Contains(text, StringComparison.OrdinalIgnoreCase) == true)).Select(r => r.Block)];
        return [.. all.Where(r => r.Kind != RackRowKind.Group && blocks.Contains(r.Block))];
    }

    /// <summary>Shows steps that the text has already: the song is read again a moment later, and a click has to be seen at once.</summary>
    /// <param name="row">The row.</param>
    /// <param name="cells">The steps that changed.</param>
    /// <param name="value">What they are now.</param>
    internal void Put(RackRow row, IReadOnlyList<RackCell> cells, char value)
    {
        HashSet<(int, int)> changed = [.. cells.Select(c => (c.Bar, c.Step))];
        RackRow With(RackRow r) => r.Steps is { } steps && r.Kind == row.Kind && r.Block == row.Block && r.Index == row.Index && r.Name == row.Name && r.Pattern == row.Pattern
            ? r with { Steps = [.. steps.Select(c => changed.Contains((c.Bar, c.Step)) ? c with { Value = value } : c)] }
            : r;
        songRows = [.. songRows.Select(With)];
        rows = [.. rows.Select(With)];
        AutomationProperties.SetItemStatus(this, Status());
        InvalidateVisual();
    }

    // the line that goes with the sound, on its own layer: the rows are not drawn again for it
    private readonly DrawingVisual head = new();
    private bool headShown;

    // the drawing of the notes of each row in view: its place, and the first bar and the bars it shows. The line reads the same bars that were drawn.
    private readonly Dictionary<int, (Rect Place, double From, double Bars)> pictures = [];

    /// <summary>Gets where the line stands in each row that has one now (for the tests).</summary>
    internal List<(RackRow Row, double X)> Heads { get; } = [];

    /// <inheritdoc/>
    protected override int VisualChildrenCount => 1;

    /// <inheritdoc/>
    protected override Visual GetVisualChild(int index) => index == 0 ? head : throw new ArgumentOutOfRangeException(nameof(index));

    /// <summary>Shows where the sound is in the rows with steps or notes.</summary>
    /// <param name="placeOf">The bars since the start of the pattern or the notes of a row, from 0, or null when it is not heard; null: nothing plays.</param>
    internal void ShowPlaces(Func<RackRow, double?>? placeOf)
    {
        Heads.Clear();
        if (placeOf is null && !headShown) return;
        headShown = placeOf is not null;
        using DrawingContext dc = head.RenderOpen();
        if (placeOf is null) return;
        (int first, int last) = ChannelRackSong.Visible(rows.Count, RowHeight, Scroller?.VerticalOffset ?? 0, Scroller is { ViewportHeight: > 0 } s ? s.ViewportHeight : ActualHeight);
        (string Block, string Pattern, double? At)? before = null;   // the rows of a block have the same place
        for (int r = first; r < last; r++)
        {
            RackRow row = rows[r];
            if (row.Steps is not { Count: > 0 } && !pictures.ContainsKey(r)) continue;
            if (before is not { } same || same.Block != row.Block || same.Pattern != row.Pattern) before = (row.Block, row.Pattern, placeOf(row));
            if (before.Value.At is not { } at || (row.Steps is { Count: > 0 } ? HeadX(row, at) : HeadX(r, at)) is not { } x) continue;
            Heads.Add((row, x));
            dc.DrawLine(StudioMaterials.PlayLine, new Point(x, (r * RowHeight) + 1), new Point(x, ((r + 1) * RowHeight) - 2));
        }
    }

    // the place of a bar with its fraction between the steps of a row, null behind its last bar
    private double? HeadX(RackRow row, double at)
    {
        int bar = (int)Math.Floor(at);
        if (bar < 0 || bar >= row.Bars) return null;
        double step = (at - bar) * BarSize(row, bar);
        int index = Enumerable.Range(0, bar).Sum(b => BarSize(row, b)) + (int)step;
        return index < row.Steps!.Count ? StepLeft(row, index) + ((step - (int)step) * (stepWidth + StepGap)) : null;
    }

    // the place of a bar in the drawing of the notes of a row, null outside the bars it shows
    private double? HeadX(int row, double at) =>
        pictures.TryGetValue(row, out (Rect Place, double From, double Bars) p) && at >= p.From && at < p.From + p.Bars ? p.Place.X + ((at - p.From) / p.Bars * p.Place.Width) : null;

    /// <summary>Gets or sets the group each block is shown in, by its title (AMPLE Metal).</summary>
    internal Func<RackRow, string>? GroupOf { get; set; }

    // the rows group by group, in the order the groups come, each with its head; the rows of a group keep their order
    private List<RackRow> InGroups(IReadOnlyList<RackRow> next)
    {
        List<RackRow> made = [];
        foreach (IGrouping<string, RackRow> group in next.GroupBy(r => GroupOf?.Invoke(r) ?? string.Empty, StringComparer.Ordinal))
        {
            if (group.Key.Length > 0) made.Add(new RackRow(RackRowKind.Group, string.Empty, group.Key, string.Empty) { Index = group.Count(r => !r.Inside), Text = group.First().Block });
            made.AddRange(group);
        }

        return made;
    }

    // where the parts of a row stand: in AMPLE Metal a lamp, one knob and the name
    private static double LightX => StudioMaterials.On ? StudioSizes.RackLight : 16;

    private static double KnobX => StudioMaterials.On ? StudioSizes.RackKnob : PanX;

    private static double NameX => StudioMaterials.On ? StudioSizes.RackName : 126;

    private static double NameSize => StudioMaterials.On ? StudioSizes.RackNameWidth : 116;

    private static double BeatGap => StudioMaterials.On ? 3 : 5;

    // in AMPLE Metal a bar of steps fills the width of the view
    private void FitSteps()
    {
        double fit = LeastStep;
        if (StudioMaterials.On && Scroller is { ViewportWidth: > 0 } view && rows.FirstOrDefault(r => r.Steps is { Count: > 0 }) is { } row)
        {
            int bar = Math.Max(1, row.Width);
            fit = Math.Clamp(((view.ViewportWidth - StepsX - 8 - (beats * BeatGap)) / bar) - StepGap, LeastStep, 34);
        }

        if (Math.Abs(fit - stepWidth) < 0.01) return;
        stepWidth = fit;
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
                     (RackHead.Pattern, StudioMaterials.On ? 110.0 : 150.0), (RackHead.New, 24.0),
                     (RackHead.Sound, StudioMaterials.On ? 74.0 : 80.0), (RackHead.Steps, StudioMaterials.On ? 66.0 : 76.0),
                     (RackHead.Swing, StudioMaterials.On ? 78.0 : 84.0), (RackHead.Loop, StudioMaterials.On ? 52.0 : 60.0), (RackHead.Clear, StudioMaterials.On ? 44.0 : 50.0),
                 })
        {
            yield return (part, x, width);
            x += width + (StudioMaterials.On ? 3 : 6);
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
        if (row >= rows.Count || row < 0 || rows[row].Kind == RackRowKind.Group) row = -1;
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
        host.DropSound(files[0], row >= 0 && row < rows.Count && rows[row].Kind != RackRowKind.Group ? rows[row] : null);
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
        return StepsX + (index * (stepWidth + StepGap)) + (groups * BeatGap);
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        double width = StepsX + (StudioMaterials.On ? 60 : 220);
        if (rows.Any(r => r.Kind == RackRowKind.Block)) width = Math.Max(width, HeadParts(rows.First(r => r.Kind == RackRowKind.Block)).Max(p => p.X + p.Width) + 12);
        foreach (RackRow row in rows)
        {
            if (row.Steps is { Count: > 0 } steps) width = Math.Max(width, StepLeft(row, steps.Count - 1) + stepWidth + (StudioMaterials.On ? 2 : 12));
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
        pictures.Clear();
        if (rows.Count == 0)
        {
            dc.DrawText(Label("No instruments", 12, muted, dpi), new Point(12, 6));
            DrawDropping(dc, text, accent, dpi);
            return;
        }

        (int first, int last) = ChannelRackSong.Visible(rows.Count, RowHeight, Scroller?.VerticalOffset ?? 0, Scroller is { ViewportHeight: > 0 } s ? s.ViewportHeight : ActualHeight, 2);
        for (int r = first; r < last; r++) DrawRow(dc, r, panel, text, muted, line, accent, dpi);
        DrawDropping(dc, text, accent, dpi);
    }

    /// <summary>Gets or sets the colours of the groups of the song (AMPLE Metal).</summary>
    internal GroupColours Groups
    {
        get => groups;
        set
        {
            if (ReferenceEquals(value, groups)) return;
            groups = value;
            InvalidateVisual();
        }
    }

    private GroupColours groups = GroupColours.None;

    private Color ColourOf(RackRow row) => BlockTints.ColourOf(row.Colour) ?? NameColourWindow.Read(row.Colour) ?? groups.OfBlock(row.Block) ?? StudioMaterials.Pink;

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
        if (hand.Held)
        {
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Middle && drag is null && Scroller is { } scroller)
        {
            e.Handled = true;
            TakeHand(e.GetPosition(scroller));
            return;
        }

        if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
        MouseFocus.Take(this);
        if (drag is not null) return;
        bool right = e.ChangedButton == MouseButton.Right;
        if (Hit(e.GetPosition(this)) is not { } hit)
        {
            if (!right || locked) return;
            host.AddHere();   // a header, or the empty place under the rows
            e.Handled = true;
            return;
        }

        RackRow row = rows[hit.Row];
        bool picking = !right && hit.Part == Part.Name && (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (picking) Pick(hit.Row, one: (Keyboard.Modifiers & ModifierKeys.Control) != 0);
        else if (!picked.Contains(KeyOf(row)) || (!right && hit.Part != Part.Light)) picked.Clear();
        focusRow = hit.Row;
        focusCell = hit.Cell;
        AutomationProperties.SetItemStatus(this, Status());   // a click on a name changes no step, so nothing else says the new place
        e.Handled = true;
        InvalidateVisual();
        switch (hit.Part)
        {
            case Part.Light:
                if (!right && !locked && Picked is { Count: > 1 } lights) host.Many(lights, row.Mute ? RackMany.Unmute : RackMany.Mute);
                else if (row.Kind != RackRowKind.Closed && !(row.Inside && locked)) host.Light(row, right);
                return;
            case Part.Name when picking: return;
            case Part.Name:
                if (right) Menu(row);
                else if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) host.Hear(row);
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
            case Part.Pan or Part.Level when row.Mixer is not null && !row.Inside && right:
                host.KnobMenu(row, hit.Part == Part.Pan, this);
                return;
            case Part.Pan or Part.Level or Part.Mix when row.Mixer is { } mixer && !row.Inside && !locked && !right:
                (double? level, int? pan) = host.Strip(row);
                double? from = hit.Part == Part.Mix ? mixer.Lane : hit.Part == Part.Pan ? pan : level;
                if (hit.Part != Part.Mix && e.ClickCount == 2)
                {
                    host.ResetStrip(row, hit.Part == Part.Pan);
                    return;
                }

                if (from is not { } start) return;   // a curve moves it: it is changed there

                drag = new Drag(hit.Row, hit.Part, e.ChangedButton) { Y = e.GetPosition(this).Y, From = start, Value = start };
                CaptureMouse();
                return;
            case Part.Body when row.Steps is not null:
                if (locked || hit.Cell < 0) return;
                if (strengths && !right)
                {
                    drag = new Drag(hit.Row, Part.Body, e.ChangedButton) { Strengths = [], Last = hit.Cell };
                    TakeStrength(drag, row, hit.Cell, e.GetPosition(this).Y);
                    CaptureMouse();
                    return;
                }

                drag = new Drag(hit.Row, Part.Body, e.ChangedButton) { Paint = RackGestures.PaintValue(right, row.Steps[hit.Cell].Value, RackGestures.Nectar), Last = hit.Cell };
                drag.Cells.Add(hit.Cell);
                CaptureMouse();
                return;
            case Part.Body when row.Kind == RackRowKind.Block:
                if (right) Menu(row);
                else if (HeadAt(row, e.GetPosition(this).X) is { } button && !(locked && button is not (RackHead.Pattern or RackHead.Loop))) host.Head(row, button, this);
                return;
            case Part.Body:
                host.Open(row, notes: true);
                return;
        }
    }

    private void TakeStrength(Drag d, RackRow row, int cell, double y)
    {
        if (row.Steps is not { } steps || cell >= steps.Count || !SequenceSteps.IsHit(steps[cell].Value)) return;
        int strength = StrengthAt(y, d.Row * RowHeight);
        d.Strengths![cell] = strength;
        ToolTip = $"Strength {strength}";
        InvalidateVisual();
    }

    private int hoverRow = -1;

    private void HoverRow(int row)
    {
        if (!StudioMaterials.On || row == hoverRow) return;
        bool heads = IsHead(row) || IsHead(hoverRow);   // only the rows of a drum block show something else
        hoverRow = row;
        if (heads) InvalidateVisual();

        bool IsHead(int r) => r >= 0 && r < rows.Count && (rows[r].Kind == RackRowKind.Block || rows[r].Inside);
    }

    /// <inheritdoc/>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        HoverRow(-1);
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (hand.Held && Scroller is { } scroller)
        {
            HandTo(e.GetPosition(scroller));
            return;
        }

        Point at = e.GetPosition(this);
        if (drag is not { } d)
        {
            (int Row, Part Part, int Cell)? under = Hit(at);
            ToolTip = under is { } over ? Tip(over.Row, over.Part) : null;
            HoverRow(under?.Row ?? -1);
            return;
        }

        if (d is { Part: Part.Body, Strengths: not null })
        {
            if (CellAt(rows[d.Row], at.X) is not (>= 0 and var cell)) return;
            for (int i = Math.Min(cell, d.Last); i <= Math.Max(cell, d.Last); i++) TakeStrength(d, rows[d.Row], i, at.Y);
            d.Last = cell;
        }
        else if (d.Part == Part.Body)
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
                Part.Mix => Math.Clamp(d.From + Math.Round(up / 12), 0, host.Strips(rows[d.Row]) - 1),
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
        if (hand.Held)
        {
            e.Handled = true;
            if (e.ChangedButton == MouseButton.Middle) ReleaseMouseCapture();
            return;
        }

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
        if (hand.Drop()) Cursor = null;
        PutAside();
    }

    /// <summary>Does a command of the rack with the chosen row.</summary>
    /// <param name="command">The id of the command.</param>
    internal void Do(string command)
    {
        RackRow row = rows[focusRow];
        if (command == "rack-deselect")
        {
            focusCell = -1;
            picked.Clear();
        }
        else if (command == "rack-hear") host.Hear(row);
        else if (command == "rack-copy") host.Steps(row, command);
        else if (locked) return;
        else if (command is "rack-duplicate" or "rack-clone" && Picked is { Count: > 1 } copies) host.Many(copies, RackMany.Duplicate);
        else if (command is "rack-left" or "rack-right" && Picked is { Count: > 1 } turned)
            host.Many(turned, command == "rack-left" ? RackMany.Left : RackMany.Right);
        else if (command is "rack-duplicate" or "rack-clone") host.Duplicate(row);
        else if (command is "rack-up" or "rack-down")
        {
            follow = (row.Block, row.Name, row.Kind);
            host.MoveRow(row, command == "rack-up");
        }
        else host.Steps(row, command);
    }

    /// <summary>Gets the voices or channels that are chosen together, from the top down.</summary>
    internal IReadOnlyList<RackRow> Picked => picked.Count == 0 ? [] : [.. rows.Where(r => picked.Contains(KeyOf(r)))];

    /// <summary>Chooses rows together: from the row that has the keys up to this one, or this one more or less.</summary>
    /// <param name="row">The place of the row.</param>
    /// <param name="one">Whether only this row changes.</param>
    internal void Pick(int row, bool one)
    {
        if (!CanPick(rows[row])) return;
        bool same = CanPick(rows[focusRow]) && rows[focusRow].Block == rows[row].Block;
        if (!same) picked.Clear();   // a change of several rows is a change of one block
        if (one)
        {
            if (same && picked.Count == 0) picked.Add(KeyOf(rows[focusRow]));
            if (!picked.Remove(KeyOf(rows[row]))) picked.Add(KeyOf(rows[row]));
            return;
        }

        picked.Clear();
        (int from, int to) = same ? (Math.Min(focusRow, row), Math.Max(focusRow, row)) : (row, row);
        for (int i = from; i <= to; i++) if (CanPick(rows[i])) picked.Add(KeyOf(rows[i]));
    }

    private static bool CanPick(RackRow row) => row.Kind is RackRowKind.Voice or RackRowKind.Channel;

    private static (string Block, string Name, RackRowKind Kind) KeyOf(RackRow row) => (row.Block, row.Name, row.Kind);

    /// <summary>Chooses a row, as a click on its name does (a test).</summary>
    /// <param name="row">The place of the row.</param>
    internal void Focus(int row) => focusRow = Math.Clamp(row, 0, Math.Max(0, rows.Count - 1));

    /// <summary>Gets the place of the chosen row (a test).</summary>
    internal int FocusedRow => focusRow;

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
            Do(command.Id);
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
                int to = focusRow;
                do to += e.Key == Key.Down ? 1 : -1;
                while (to >= 0 && to < rows.Count && rows[to].Kind == RackRowKind.Group);
                if (to >= 0 && to < rows.Count) focusRow = to;
                focusCell = rows[focusRow].Steps is { } next ? Math.Min(focusCell, next.Count - 1) : -1;
                break;
            case Key.Right when focusCell < steps - 1: focusCell++; break;
            case Key.Left when focusCell >= 0: focusCell--; break;
            case Key.Enter when focusCell >= 0 && !locked:
                RackCell cell = row.Steps![focusCell];
                host.SetSteps(row, [cell], RackGestures.ClickValue(cell.Value, Keyboard.Modifiers == ModifierKeys.Shift, key: true), painted: false);
                break;
            case >= Key.D1 and <= Key.D9 when Keyboard.Modifiers == ModifierKeys.None && focusCell >= 0 && !locked && row.Steps is { } hits && SequenceSteps.IsHit(hits[focusCell].Value):
                host.SetStrengths(row, [(hits[focusCell], e.Key - Key.D0)]);
                break;
            case Key.Enter: host.Open(row, notes: false); break;
            case Key.F2 when !locked: host.Rename(row); break;
            case Key.Delete when !locked && focusCell < 0: DeleteRow(); break;
            case Key.Escape when picked.Count > 0: picked.Clear(); break;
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
        if (e.ViewportWidthChange != 0) FitSteps();
    }

    private void Finish(RackRow row, Drag d)
    {
        switch (d.Part)
        {
            case Part.Body when d.Strengths is { } hard && row.Steps is { } played:
                List<(RackCell, int)> other = [.. hard.Where(h => h.Key < played.Count && ChannelRack.Level(played[h.Key].Value) != h.Value).Select(h => (played[h.Key], h.Value))];
                if (other.Count > 0) host.SetStrengths(row, other);
                return;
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
        bool rows = Picked is { Count: > 1 } && picked.Contains(KeyOf(row));
        if (strips && row.Mixer is { } mixer)
        {
            AddStrips(menu, row, mixer.Lane);
        }
        else
        {
            if (rows && Picked is { } many) host.FillManyMenu(many, menu);
            else host.FillMenu(row, menu);
            if (StudioMaterials.On && !locked && !row.Inside && row.Mixer is { } own)
            {
                // the row shows no number of a strip here, so its menu has them
                MenuItem to = new() { Header = "Strip of the mixer" };
                AddStrips(to, row, own.Lane);
                menu.Items.Add(to);
            }
        }

        ThingMenu.Open(menu, strips ? "plain" : rows ? "rack-rows" : "rack-row");
    }

    // every input of the mixer; more than 16 stand in groups of 16
    private void AddStrips(ItemsControl to, RackRow row, int now)
    {
        int count = host.Strips(row);
        ItemsControl at = to;
        for (int i = 0; i < count; i++)
        {
            int lane = i;
            if (count > 16 && i % 16 == 0)
            {
                at = new MenuItem { Header = $"Strips {i + 1} to {Math.Min(count, i + 16)}", IsChecked = now / 16 == i / 16 };
                to.Items.Add(at);
            }

            MenuItem item = new() { Header = $"Strip {i + 1}", IsChecked = i == now };
            item.Click += (_, _) => { if (lane != now) host.MoveStrip(row, lane); };
            at.Items.Add(item);
        }
    }

    private (int Row, Part Part, int Cell)? Hit(Point at)
    {
        int row = (int)Math.Floor(at.Y / RowHeight);
        if (row < 0 || row >= rows.Count || at.X < 0 || rows[row].Kind == RackRowKind.Group) return null;
        Part part = StudioMaterials.On ? at.X < KnobX - KnobRadius - 1 ? Part.Light
                : at.X < NameX - 2 ? HasSwing(rows[row]) ? Part.Pan : rows[row].Mixer is null ? Part.Mix : Part.Level
                : at.X < NameX + NameSize ? Part.Name : Part.Body
            : at.X < PanX - KnobRadius - 3 ? Part.Light : at.X < PanX + KnobRadius + 3 ? Part.Pan : at.X < MixX - 2 ? Part.Level : at.X < NameX - 4 ? Part.Mix
            : at.X < NameX + NameSize ? Part.Name : Part.Body;
        return (row, part, part == Part.Body && rows[row].Steps is not null ? CellAt(rows[row], at.X) : -1);
    }

    private int CellAt(RackRow row, double x)
    {
        if (row.Steps is not { Count: > 0 } steps) return -1;
        int guess = Math.Clamp((int)((x - StepsX) / (stepWidth + StepGap)), 0, steps.Count - 1);
        while (guess > 0 && StepLeft(row, guess) > x) guess--;
        return x >= StepLeft(row, guess) && x < StepLeft(row, guess) + stepWidth + StepGap ? guess : -1;
    }

    private string? Tip(int at, Part part)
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
            Part.Name => row.Kind == RackRowKind.Closed ? row.Why : $"{row.NoSound ?? row.Name + "."} Click opens it, Ctrl+click plays it, Shift+click chooses several, right click gives the menu.",
            _ when row.Now is not null => NowTip(row, CellAt(row, Mouse.GetPosition(this).X)),
            _ when row.Steps is not null => RackGestures.Nectar
                ? "Click to set a step, right-click to clear it. Shift+click changes the strength." : "Click to change the strength, right-click to clear.",
            _ when row.Kind == RackRowKind.Block => HeadTip(row, HeadAt(row, Mouse.GetPosition(this).X)),
            _ => row.Why.Length > 0 ? row.Why : row.Kind == RackRowKind.Sound ? host.About(row) : $"Open the notes of {row.Clip ?? row.Name}",
        };
    }

    /// <summary>What a step of an older checkpoint says about the song of now.</summary>
    /// <param name="row">The row.</param>
    /// <param name="cell">The step, or -1.</param>
    /// <returns>The words, or null when the step is the same.</returns>
    internal static string? NowTip(RackRow row, int cell)
    {
        if (cell < 0 || !row.Differs(cell)) return null;
        static string Of(char value) => ChannelRack.Level(value) is > 0 and var level ? $"on, strength {level}" : "off";
        return $"Here {Of(row.Steps![cell].Value)}. Now {Of(row.Now![cell])}.";
    }

    private string HeadTip(RackRow row, RackHead? part) => part switch
    {
        RackHead.Pattern => "The pattern that is shown: click for the list",
        RackHead.New => "A new pattern, with empty steps",
        RackHead.Sound => "Adds a sound: a row of its own under this one",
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
        string place = string.Empty;
        if (focusCell >= 0 && row.Steps is { } steps)
        {
            place = $", step {focusCell + 1} {(SequenceSteps.IsHit(steps[focusCell].Value) ? "on" : "off")}";
            if (row.Differs(focusCell)) place += ", different now";
        }

        return $"{rows.Count} rows; {row.Block} {row.Name}{place}";
    }

    private void DrawRow(DrawingContext dc, int r, Brush panel, Brush text, Brush muted, Brush line, Brush accent, double dpi)
    {
        RackRow row = rows[r];
        double top = r * RowHeight, mid = top + (RowHeight / 2);
        if (row.Kind == RackRowKind.Group)
        {
            DrawGroup(dc, row, top, dpi);
            return;
        }

        Drag? mine = drag?.Row == r ? drag : null;
        bool metal = StudioMaterials.On;
        if (metal)
        {
            // the left part of a row is a plate, the steps lie in a well; the colour of the group runs along the edge
            dc.DrawRectangle(StudioMaterials.RowBack, null, new Rect(0, top, ActualWidth, RowHeight - 1));
            if (row.Steps is null && row.Kind != RackRowKind.Block) StudioMaterials.Well(dc, new Rect(StepsX - 3, top + 1, Math.Max(0, ActualWidth - StepsX + 1), RowHeight - 2));
            DrawChosen(dc, row, top);
        }
        else
        {
            dc.DrawRectangle(panel, null, new Rect(2, top + 1, ActualWidth - 4, RowHeight - 2));
        }

        // the light and the swing of one voice show under the mouse, with the keys, and when they are not what the block says
        bool own = !metal || !row.Inside || r == hoverRow || (r == focusRow && IsKeyboardFocused) || mine is not null || row.Mute || row.Swing is not null;
        if (row.Kind != RackRowKind.Closed && own)
        {
            bool heard = host.Heard(row);
            if (metal) StudioMaterials.Led(dc, new Point(LightX, mid), row.Inside ? 3.5 : 5, heard ? StudioMaterials.Green : null);
            else dc.DrawEllipse(heard ? LightOn : LightOff, new Pen(line, 1), new Point(LightX, mid), 5, 5);
        }

        if (!row.Inside) DrawStrip(dc, row, mine, mid, text, line, accent, dpi);
        else if (own && HasSwing(row))
        {
            double swing = mine?.Part == Part.Pan ? mine.Value : row.Swing ?? host.Swing(row);
            Knob(dc, new Point(KnobX, mid), swing / 60, line, row.Swing is null && mine is null ? line : accent, 0, row.Swing is null && mine is null ? null : ColourOf(row));   // grey: that of the block
        }

        double indent = row.Inside ? 10 : 0;
        Rect name = metal ? new(NameX + indent, top + 1.5, NameSize - indent, RowHeight - 4) : new(NameX + indent, top + 4, NameSize - indent, RowHeight - 8);
        bool chosen = (r == focusRow && focusCell < 0 && IsKeyboardFocused) || picked.Contains(KeyOf(row));
        if (metal)
        {
            if (!row.Inside)
            {
                StudioMaterials.Key(dc, name, null);
                dc.DrawRectangle(StudioMaterials.Solid(ColourOf(row)), null, new Rect(name.X, name.Y + 1, 4, name.Height - 2));
            }

            if (chosen) dc.DrawRoundedRectangle(null, StudioMaterials.Chosen, name, 3, 3);
        }
        else
        {
            dc.DrawRoundedRectangle(Res("Field"), new Pen(chosen ? accent : line, 1), name, 3, 3);
        }

        Brush nameInk = row.NoSound is not null ? Res("Warning") : row.Kind != RackRowKind.Closed ? text : metal ? StudioMaterials.DimInkBrush : muted;
        FormattedText label = Label(row.Name, 12, nameInk, dpi, name.Width - (metal ? 16 : 12));
        dc.DrawText(label, new Point(name.X + (metal ? 10 : 6), name.Y + ((name.Height - label.Height) / 2)));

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
                int strength = mine?.Strengths?.TryGetValue(i, out int drawn) == true ? drawn : ChannelRack.Level(value);
                Rect box = metal ? new(StepLeft(row, i), top + 2, stepWidth, RowHeight - 5) : new(StepLeft(row, i), top + 4, stepWidth, RowHeight - 8);
                if (box.Right < left || box.Left > right) continue;   // a long pattern draws what is in view
                dc.PushOpacity(row.Mute ? 0.5 : 1);
                if (strengths)
                {
                    if (metal) StudioMaterials.Step(dc, box, StudioMaterials.StepLight(ColourOf(row), 0), cell.Step / perBeat % 2 == 1);
                    else dc.DrawRoundedRectangle(cell.Step / perBeat % 2 == 1 ? StepOdd : StepEven, null, box, 2, 2);
                    double high = (box.Height - 2) * strength / 9;
                    if (strength > 0) dc.DrawRectangle(metal ? StudioMaterials.Solid(ColourOf(row)) : accent, null, new Rect(box.X + 2, box.Bottom - 1 - high, Math.Max(1, box.Width - 4), high));
                }
                else if (metal) StudioMaterials.Step(dc, box, StudioMaterials.StepLight(ColourOf(row), strength), cell.Step / perBeat % 2 == 1);
                else dc.DrawRoundedRectangle(cell.Step / perBeat % 2 == 1 ? StepOdd : StepEven, null, box, 2, 2);
                if (strength > 0 && !metal && !strengths)
                {
                    dc.PushOpacity(0.35 + (0.65 * strength / 9.0));
                    dc.DrawRoundedRectangle(accent, null, box, 2, 2);
                    dc.Pop();
                }

                dc.Pop();
                if (row.Differs(i)) dc.DrawRoundedRectangle(null, new Pen(Res("Warning"), 2), Rect.Inflate(box, -1, -1), 2, 2);   // another step in the song of now
                if (r == focusRow && i == focusCell && IsKeyboardFocused) dc.DrawRoundedRectangle(null, new Pen(text, 1), box, 2, 2);
            }

            return;
        }

        if (row.Kind == RackRowKind.Block)
        {
            string shown = rows.Skip(r + 1).FirstOrDefault(n => n.Block == row.Block)?.Pattern is { Length: > 0 } p ? p : "none";
            if (row.Type == "drums" && shown == DrumPatternSet.Main) shown = "main pattern";
            // AMPLE Metal shows the pattern and how a sound is added, and the other controls when the row is under the mouse or has the keys
            bool all = !metal || r == hoverRow || (r == focusRow && IsKeyboardFocused);
            foreach ((RackHead part, double x, double wide) in HeadParts(row))
            {
                if (!all && part is not (RackHead.Pattern or RackHead.Sound)) continue;
                string says = part switch
                {
                    RackHead.Pattern => shown + " ▾",
                    RackHead.New => "+",
                    RackHead.Sound => "+ Sound ▾",
                    RackHead.Steps => rows.Skip(r + 1).FirstOrDefault(n => n.Block == row.Block && n.Kind is RackRowKind.Voice or RackRowKind.Channel) is { } inside
                        ? $"{inside.Width * inside.Bars} steps ▾" : "steps",
                    RackHead.Swing => $"swing {host.Swing(row)}% ▾",
                    RackHead.Loop => "▶ Loop",
                    _ => "Clear",
                };
                Rect box = metal ? new(x, top + 2, wide, RowHeight - 5) : new(x, top + 4, wide, RowHeight - 8);
                if (!metal) dc.DrawRoundedRectangle(Res("Field"), new Pen(line, 1), box, 3, 3);
                FormattedText said = Label(says, 11, metal ? muted : text, dpi, wide - 10);   // quiet words in AMPLE Metal: the steps under them are the keys
                dc.DrawText(said, new Point(x + 5, mid - (said.Height / 2)));
            }

            return;
        }

        if (metal && row.Kind != RackRowKind.Closed)
        {
            DrawArt(dc, r, top, muted, dpi);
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
        if (!thumbs.TryGetValue(key, out (IReadOnlyList<ThumbNote> Notes, int Bars) thumb))
        {
            string written = host.NotesOf(row);
            int bars = row.Kind == RackRowKind.Channel ? row.Bars
                : written.Length == 0 || !RowRollWindow.Playable(written) ? 1
                : RowRoll.Read(written).Select(n => n.Bar).DefaultIfEmpty(1).Max();
            thumbs[key] = thumb = (PatternThumb.Notes([written], bars, beats), bars);
        }

        Rect picture = new(StepsX, top + 4, Math.Min(room, 420), RowHeight - 8);
        Brush ink = metal ? StudioMaterials.Solid(ColourOf(row)) : accent;
        if (metal) StudioMaterials.Display(dc, picture);
        else dc.DrawRectangle(Res("Field"), null, picture);
        if (thumb.Notes.Count == 0) dc.DrawText(Label(host.About(row), 11, muted, dpi, picture.Width - 12), new Point(picture.X + 6, picture.Y + 2));
        else pictures[r] = (picture, 0, thumb.Bars);
        foreach (ThumbNote n in thumb.Notes)
        {
            dc.DrawRectangle(ink, null, new Rect(picture.X + (n.X * picture.Width), picture.Y + 1 + (n.Y * (picture.Height - 5)), Math.Max(1, n.Width * picture.Width), 3));
        }
    }

    // the head of a group: its name in its colour under a thin line, and how many sounds it has
    private void DrawGroup(DrawingContext dc, RackRow row, double top, double dpi)
    {
        Color colour = groups.OfBlock(row.Text) ?? StudioMaterials.LightInk;
        double left = Scroller?.HorizontalOffset ?? 0, wide = Scroller is { ViewportWidth: > 0 } view ? view.ViewportWidth : ActualWidth;
        dc.DrawRectangle(StudioMaterials.GroupBack, null, new Rect(0, top, ActualWidth, RowHeight - 1));
        dc.DrawRectangle(StudioMaterials.Solid(colour), null, new Rect(0, top, ActualWidth, 1));
        FormattedText name = Label(row.Name, 12, StudioMaterials.Solid(StudioMaterials.ReadsOn(StudioMaterials.GroupColor, colour)), dpi, Math.Max(40, wide - 60));
        name.SetFontWeight(FontWeights.SemiBold);
        dc.DrawText(name, new Point(left + 8, top + ((RowHeight - name.Height) / 2)));
        FormattedText count = Label(row.Index.ToString(CultureInfo.InvariantCulture), 11, StudioMaterials.DimInkBrush, dpi);
        dc.DrawText(count, new Point(left + wide - count.Width - 10, top + ((RowHeight - count.Height) / 2)));
    }

    // the notes of a row as marks in the colour of its group, from the first bar with a note; as many bars in every row, so that they can be compared
    private void DrawArt(DrawingContext dc, int r, double top, Brush muted, double dpi)
    {
        RackRow row = rows[r];
        double end = Math.Min(ActualWidth, (Scroller?.HorizontalOffset ?? 0) + (Scroller is { ViewportWidth: > 0 } view ? view.ViewportWidth : ActualWidth));
        Rect place = new(StepsX, top + 3, Math.Max(20, end - StepsX - 6), RowHeight - 7);
        if (host.ArtOf(row) is not { Marks.Count: > 0 } art)
        {
            dc.DrawText(Label(host.About(row), 11, muted, dpi, place.Width - 8), new Point(place.X + 4, place.Y + 1));
            return;
        }

        double from = Math.Floor(art.Marks[0].At / art.BeatsPerBar) * art.BeatsPerBar, span = BarsShown * art.BeatsPerBar;
        pictures[r] = (place, from / art.BeatsPerBar, BarsShown);
        for (int bar = 1; bar * art.BeatsPerBar < span; bar++)
        {
            double x = Math.Round(place.X + (bar * art.BeatsPerBar / span * place.Width)) + 0.5;
            dc.DrawLine(StudioMaterials.Edge, new Point(x, place.Y - 1), new Point(x, place.Bottom + 1));
        }

        // the part ends before the picture does: what is behind it is darker
        double ends = ((Math.Max(1, art.Bars) * art.BeatsPerBar) - from) / span;
        if (ends < 1) dc.DrawRectangle(StudioMaterials.Solid(Color.FromArgb(0x60, 0, 0, 0)), null, new Rect(place.X + (ends * place.Width), place.Y, (1 - ends) * place.Width, place.Height));

        Brush ink = StudioMaterials.Solid(ColourOf(row));
        foreach (NoteMark mark in art.Marks)
        {
            double at = (mark.At - from) / span;
            if (at >= 1) break;
            dc.DrawRectangle(ink, null, new Rect(place.X + (at * place.Width), place.Y + 1 + (mark.Row * (place.Height - 5)), Math.Max(2, (Math.Min(1 - at, mark.Length / span) * place.Width) - 1), 3));
        }
    }

    private void DrawStrip(DrawingContext dc, RackRow row, Drag? mine, double mid, Brush text, Brush line, Brush accent, double dpi)
    {
        if (StudioMaterials.On)
        {
            if (row.Mixer is null)
            {
                Rect plug = new(KnobX - 8, mid - 8, 16, 16);
                StudioMaterials.Key(dc, plug, StudioMaterials.Pink);
                FormattedText plus = Label("+", 12, StudioMaterials.DarkInkBrush, dpi);
                dc.DrawText(plus, new Point(plug.X + ((plug.Width - plus.Width) / 2), plug.Y + ((plug.Height - plus.Height) / 2)));
                return;
            }

            double? gain = host.Strip(row).Level;
            double shownDb = mine?.Part == Part.Level ? mine.Value : gain ?? 0;
            Knob(dc, new Point(KnobX, mid), (shownDb + 60) / 72, line, accent, 0, gain is null ? null : ColourOf(row));
            return;
        }

        if (row.Mixer is not { } mixer)
        {
            FormattedText words = Label("connect", 11, StudioMaterials.On ? StudioMaterials.SoftPinkBrush : accent, dpi);
            dc.DrawText(words, new Point(NameX - words.Width - 8, mid - (words.Height / 2)));
            return;
        }

        (double? level, int? pan) = host.Strip(row);
        double at = mine?.Part == Part.Pan ? mine.Value : pan ?? 0, db = mine?.Part == Part.Level ? mine.Value : level ?? 0;
        Knob(dc, new Point(PanX, mid), (at + 32) / 64, line, pan is null ? line : accent, 0.5, pan is null ? null : ColourOf(row));
        Knob(dc, new Point(VolX, mid), (db + 60) / 72, line, level is null ? line : accent, 0, level is null ? null : ColourOf(row));
        Rect box = new(MixX, mid - 9, MixWidth, 18);
        bool moved = mine?.Part == Part.Mix && !mine.Value.Equals(mine.From), metal = StudioMaterials.On;
        if (metal)
        {
            StudioMaterials.Display(dc, box);
            if (moved) dc.DrawRoundedRectangle(null, StudioMaterials.Chosen, box, 3, 3);
        }
        else
        {
            dc.DrawRoundedRectangle(Res("Field"), new Pen(moved ? accent : line, 1), box, 3, 3);
        }

        FormattedText number = Label(((mine?.Part == Part.Mix ? (int)mine.Value : mixer.Lane) + 1).ToString(CultureInfo.InvariantCulture), 11, metal ? StudioMaterials.CyanBrush : text, dpi);
        dc.DrawText(number, new Point(box.X + ((box.Width - number.Width) / 2), box.Y + ((box.Height - number.Height) / 2)));
    }

    // lit: the colour of the arc in AMPLE Metal, null for a knob that something else moves
    private static void Knob(DrawingContext dc, Point centre, double share, Brush line, Brush hand, double from, Color? lit)
    {
        if (StudioMaterials.On)
        {
            StudioMaterials.Knob(dc, centre, KnobRadius, Math.Clamp(share, 0, 1), from, lit ?? StudioMaterials.Pink, dim: lit is null, marks: false);
            return;
        }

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

        public Dictionary<int, int>? Strengths { get; init; }

        public char Paint { get; init; } = 'x';

        public int Last { get; set; } = -1;

        public double Y { get; init; }

        public double From { get; init; }

        public double Value { get; set; }

        public bool Moved { get; set; }
    }
}
