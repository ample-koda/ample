using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>The pattern on screen: it draws only the rows and channels that can be seen, from the state of <see cref="TrackerController"/>. It holds no state of the song itself.</summary>
public sealed partial class TrackerGrid : FrameworkElement
{
    private static readonly string[] Fonts = ["Cascadia Mono", "Consolas", "Courier New"];

    private readonly TrackerController controller;
    private readonly Dictionary<(string Text, Brush Colour), GlyphRun?> runs = [];
    private readonly HashSet<(int Row, int Channel)> filled = [];
    private TrackerModule? cellsOf;
    private int cellsPattern = -1;
    private string[][] cells = [];   // the words of the visible pattern, by row and channel, made when they are first drawn
    private TrackerColors? colours;
    private GlyphTypeface? face;
    private TrackerGridLayout? layout;
    private double fontSize = 13;
    private TrackerRowTime? playing;

    /// <summary>Initializes a new instance of the <see cref="TrackerGrid"/> class.</summary>
    /// <param name="controller">The editor it belongs to.</param>
    public TrackerGrid(TrackerController controller)
    {
        this.controller = controller ?? throw new ArgumentNullException(nameof(controller));
        Focusable = true;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        FocusVisualStyle = null;   // the frame of the cursor and the border of the area show the focus
        System.Windows.Automation.AutomationProperties.SetAutomationId(this, "TrackerGrid");
        System.Windows.Automation.AutomationProperties.SetName(this, "Pattern");
        controller.Changed += Read;
        controller.Moved += Show;
        SizeChanged += (_, _) => Fit();
        Loaded += (_, _) => Restyle();
        LostKeyboardFocus += (_, _) => LetGo();
        GotKeyboardFocus += (_, _) => InvalidateVisual();
        MakeTip();
    }

    /// <summary>Gets or sets the size of the text, 9 to 24.</summary>
    public double FontSize
    {
        get => fontSize;
        set
        {
            fontSize = Math.Clamp(value, 9, 24);
            Restyle();
        }
    }

    /// <summary>Gets or sets the row that sounds, or null.</summary>
    public TrackerRowTime? Playing
    {
        get => playing;
        set
        {
            if (playing == value) return;
            playing = value;
            InvalidateVisual();
        }
    }

    /// <summary>Gets the measures of the grid, or null before there is a module.</summary>
    public TrackerGridLayout? Places => layout;

    /// <summary>Reads the colours and the font of the theme again.</summary>
    public void Restyle()
    {
        colours = null;
        face = null;
        runs.Clear();
        Read();
    }

    /// <summary>Where a cell is drawn, in this control.</summary>
    /// <param name="place">The place.</param>
    /// <returns>The rectangle; it can lie outside what is shown.</returns>
    public Rect BoxOf(TrackerGridPlace place)
    {
        if (layout is not { } l) return Rect.Empty;
        TrackerGridBox box = l.BoxOf(place);
        return new Rect(box.X - (controller.Grid.FirstChannel * l.ChannelWidth), box.Y - (controller.Grid.FirstRow * l.RowHeight), box.Width, box.Height);
    }

    /// <summary>The place under a point of this control.</summary>
    /// <param name="point">The point.</param>
    /// <returns>The place, or null before there is a module.</returns>
    public TrackerGridPlace? PlaceAt(Point point)
    {
        if (layout is not { } l) return null;
        double x = point.X < l.Gutter ? point.X : point.X + (controller.Grid.FirstChannel * l.ChannelWidth);
        return l.PlaceAt(x, Math.Max(0, point.Y) + (controller.Grid.FirstRow * l.RowHeight));
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        TrackerColors c = colours ??= TrackerColors.For(this);
        drawingContext.DrawRectangle(c.Back, null, new Rect(RenderSize));
        if (controller.Module is not { } module || layout is not { } l) return;
        TrackerGridModel g = controller.Grid;
        int rows = Math.Min(l.Rows - g.FirstRow, (int)Math.Ceiling(ActualHeight / l.RowHeight));
        int channels = Math.Min(l.Channels - g.FirstChannel, (int)Math.Ceiling(Math.Max(0, ActualWidth - l.Gutter) / l.ChannelWidth));
        double right = l.Gutter + (channels * l.ChannelWidth);
        bool sounds = playing is { } p && p.Pattern == g.Pattern && (g.Order == p.Order || !Named(module, g));
        for (int i = 0; i < rows; i++)
        {
            int row = g.FirstRow + i;
            double y = i * l.RowHeight;
            int accent = TrackerGridModel.Accent(module, g.Pattern, row);
            if (accent > 0) drawingContext.DrawRectangle(accent == 2 ? c.Bar : c.Beat, null, new Rect(0, y, right, l.RowHeight));
            if (sounds && playing!.Value.Row == row) drawingContext.DrawRectangle(c.Playing, null, new Rect(0, y, right, l.RowHeight));
            Write(drawingContext, row.ToString(CultureInfo.InvariantCulture).PadLeft(l.GutterChars - 2), c.Muted, l.CharWidth, y);
        }

        if (g.Selection is not null) DrawSelection(drawingContext, c, l, g, channels, rows);
        for (int i = 0; i < rows; i++)
        {
            for (int k = 0; k < channels; k++) DrawCell(drawingContext, c, l, module, g, g.FirstRow + i, g.FirstChannel + k + 1);
        }

        for (int k = 0; k <= channels; k++)
        {
            double x = Math.Floor(l.Gutter + (k * l.ChannelWidth)) + 0.5;
            drawingContext.DrawLine(c.Line, new Point(x, 0), new Point(x, rows * l.RowHeight));
        }

        Rect cursor = BoxOf(new TrackerGridPlace(g.Row, g.Channel, g.Column));
        cursor.Inflate(1, 0);
        // without the focus the cursor is a thin line, so a person sees where typing goes
        drawingContext.DrawRectangle(null, IsKeyboardFocused ? c.Cursor : c.Line, cursor);
    }

    // an order list that does not name the pattern on screen cannot say which order is meant
    private static bool Named(TrackerModule module, TrackerGridModel g) =>
        g.Sequence < module.Sequences.Length && g.Order < module.Sequences[g.Sequence].Orders.Length && module.Sequences[g.Sequence].Orders[g.Order] == g.Pattern;

    private void DrawSelection(DrawingContext dc, TrackerColors c, TrackerGridLayout l, TrackerGridModel g, int channels, int rows)
    {
        TrackerSelection s = g.Range();
        Rect from = BoxOf(new TrackerGridPlace(s.Row1, s.Channel1, s.Column1)), to = BoxOf(new TrackerGridPlace(s.Row2, s.Channel2, s.Column2));
        Rect all = Rect.Union(from, to);
        all.Intersect(new Rect(l.Gutter, 0, channels * l.ChannelWidth, rows * l.RowHeight));
        if (!all.IsEmpty) dc.DrawRectangle(c.Selection, null, all);
    }

    private void DrawCell(DrawingContext dc, TrackerColors c, TrackerGridLayout l, TrackerModule module, TrackerGridModel g, int row, int channel)
    {
        string[] words = WordsOf(module, g.Pattern, row, channel);
        double left = l.Gutter + ((channel - 1 - g.FirstChannel) * l.ChannelWidth), y = (row - g.FirstRow) * l.RowHeight;
        for (int i = 0; i < 4; i++)
        {
            string word = words[i];
            Brush colour = word.TrimStart('-', '.').Length == 0 ? c.Muted : i switch { 0 => c.Text, 1 => c.Instrument, 2 => c.Volume, _ => c.Effect };
            Write(dc, word, colour, left + (l.StartOf((TrackerColumn)i) * l.CharWidth), y);
        }

        if (!filled.Contains((row, channel))) return;
        dc.DrawLine(c.Filled, new Point(left + l.CharWidth, y + l.RowHeight - 1.5), new Point(left + l.ChannelWidth - l.CharWidth, y + l.RowHeight - 1.5));
    }

    private string[] WordsOf(TrackerModule module, int pattern, int row, int channel)
    {
        int at = (row * Math.Max(1, layout!.Channels)) + channel - 1;
        if (at < 0 || at >= cells.Length) return ["...", "..", "...", "..."];
        if (cells[at] is { } known) return known;
        string[] words = [.. TrackerCells.Words(TrackerCells.At(module, pattern, row, channel), module.Profile.Format)];
        words[1] = words[1].PadLeft(layout.InstrumentDigits, words[1].StartsWith('.') || words[1].StartsWith('-') ? words[1][0] : ' ');
        return cells[at] = words;
    }

    private void Write(DrawingContext dc, string text, Brush colour, double x, double y)
    {
        if (!runs.TryGetValue((text, colour), out GlyphRun? run))
        {
            if (runs.Count > 4096) runs.Clear();
            run = runs[(text, colour)] = RunOf(text);
        }

        if (run is null) return;
        dc.PushTransform(new TranslateTransform(Math.Round(x), Math.Round(y + ((layout!.RowHeight - (fontSize * 1.2)) / 2) + fontSize)));
        dc.DrawGlyphRun(colour, run);
        dc.Pop();
    }

    private GlyphRun? RunOf(string text)
    {
        if (Face() is not { } typeface || text.Length == 0) return null;
        ushort[] glyphs = new ushort[text.Length];
        double[] widths = new double[text.Length];
        double wide = CharWidth();
        for (int i = 0; i < text.Length; i++)
        {
            glyphs[i] = typeface.CharacterToGlyphMap.TryGetValue(text[i], out ushort glyph) ? glyph : (ushort)0;
            widths[i] = wide;   // every sign is as wide as the next: a missing one keeps the columns straight
        }

        return new GlyphRun(typeface, 0, false, fontSize, (float)VisualTreeHelper.GetDpi(this).PixelsPerDip, glyphs, default, widths, null, null, null, null, null, null);
    }

    private GlyphTypeface? Face()
    {
        if (face is not null) return face;
        foreach (string name in Fonts)
        {
            if (new Typeface(name).TryGetGlyphTypeface(out face) && face is not null) return face;
        }

        return face;
    }

    private double CharWidth() => Face() is { } typeface && typeface.CharacterToGlyphMap.TryGetValue('0', out ushort zero) ? typeface.AdvanceWidths[zero] * fontSize : fontSize * 0.6;

    // the module, or its text, is another one
    private void Read()
    {
        if (controller.Module is not { } module)
        {
            layout = null;
            InvalidateVisual();
            return;
        }

        cellsOf = null;
        Show();
    }

    // the cursor or the pattern on screen is another one
    private void Show()
    {
        if (controller.Module is { } module && (!ReferenceEquals(module, cellsOf) || controller.Grid.Pattern != cellsPattern))
        {
            cellsOf = module;
            cellsPattern = controller.Grid.Pattern;
            int rows = controller.Grid.Rows(module), channels = Math.Max(1, module.Channels.Length);
            layout = new TrackerGridLayout(fontSize, CharWidth(), rows, channels, Math.Max(module.Instruments.Length, module.Samples.Length) > 99);
            cells = new string[rows * channels][];
            filled.Clear();
            if (controller.Document is { IsText: true } document)
            {
                foreach (TrackerFillStatement fill in TrackerFill.Statements(document.Text))
                {
                    if (fill.Pattern != cellsPattern) continue;
                    for (int row = Math.Max(0, fill.From); row <= Math.Min(fill.To, rows - 1); row++)
                    {
                        if (!TrackerCells.At(module, cellsPattern, row, fill.Channel).IsEmpty) filled.Add((row, fill.Channel));
                    }
                }
            }

            Fit();
        }

        InvalidateVisual();
        Announce();
    }

    // how many rows and channels fit: the model scrolls by it
    private void Fit()
    {
        if (layout is not { } l || ActualHeight <= 0) return;
        int rows = Math.Max(1, (int)Math.Floor(ActualHeight / l.RowHeight)), channels = Math.Max(1, (int)Math.Floor(Math.Max(0, ActualWidth - l.Gutter) / l.ChannelWidth));
        if (rows != controller.Grid.RowsShown || channels != controller.Grid.ChannelsShown) controller.Set(g => g with { RowsShown = rows, ChannelsShown = channels });
        InvalidateVisual();
    }
}
