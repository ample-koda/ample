using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Ample.Serendipity.Controls;

/// <summary>How the pads of a device lie: which pad is where, and the note each one sends by itself. It is data of a profile; it names no port.</summary>
/// <param name="Id">The name in a preset.</param>
/// <param name="Name">The name for the person.</param>
/// <param name="Rows">The rows.</param>
/// <param name="Columns">The columns.</param>
/// <param name="Places">The row (from the top) and the column of each pad, from pad 1.</param>
/// <param name="Notes">The note of each pad.</param>
public sealed record PadLayout(string Id, string Name, int Rows, int Columns, IReadOnlyList<(int Row, int Column)> Places, IReadOnlyList<int> Notes)
{
    /// <summary>Gets the pads of a device without a profile: 2 rows of 8, notes 36 to 51.</summary>
    public static PadLayout Generic { get; } = TwoByEight("generic-16", "16 pads", [.. Enumerable.Range(36, 16)]);

    /// <summary>
    /// Gets the pads of the Launchkey Mini 37 MK4 in Drum mode: the lower row is 36 to 39 and 44 to 47, the upper row 40 to 43 and 48 to 51 (two blocks of
    /// four by two, as its Programmer's Reference Guide numbers them).
    /// </summary>
    public static PadLayout LaunchkeyMini37 { get; } =
        TwoByEight("launchkey-mini-37", "Launchkey Mini 37", [36, 37, 38, 39, 44, 45, 46, 47, 40, 41, 42, 43, 48, 49, 50, 51]);

    /// <summary>Two rows of eight, pad 1 at the bottom left.</summary>
    /// <param name="id">The name in a preset.</param>
    /// <param name="name">The name for the person.</param>
    /// <param name="notes">The note of each of the 16 pads.</param>
    /// <returns>The layout.</returns>
    public static PadLayout TwoByEight(string id, string name, IReadOnlyList<int> notes)
    {
        ArgumentNullException.ThrowIfNull(notes);
        if (notes.Count != 16) throw new ArgumentException("a note for each of the 16 pads", nameof(notes));
        return new PadLayout(id, name, 2, 8, [.. Enumerable.Range(0, 16).Select(i => (i < 8 ? 1 : 0, i % 8))], notes);
    }

    /// <summary>The pad that sends a note, from 0.</summary>
    /// <param name="note">The note.</param>
    /// <returns>The pad, or -1.</returns>
    public int PadOf(int note)
    {
        for (int i = 0; i < Notes.Count; i++) if (Notes[i] == note) return i;
        return -1;
    }
}

/// <summary>What a pad is doing.</summary>
public enum PadFaceState
{
    /// <summary>Nothing is on it.</summary>
    Free,

    /// <summary>Something is on it.</summary>
    Assigned,

    /// <summary>Something is on it that makes no sound now.</summary>
    Silent,

    /// <summary>It waits for a hit (MIDI Learn), or its clip waits for the bar.</summary>
    Waiting,

    /// <summary>Its clip plays.</summary>
    Playing,

    /// <summary>It records.</summary>
    Recording,
}

/// <summary>What a pad shows.</summary>
/// <param name="Title">What it plays, or an empty text.</param>
/// <param name="State">What it is doing.</param>
/// <param name="Colour">The colour of the pad on the device, 0xRRGGBB, or null.</param>
/// <param name="Own">Whether the person chose it (it can be reset).</param>
/// <param name="Tip">The tooltip, or null for the title.</param>
public sealed record PadFace(string Title, PadFaceState State = PadFaceState.Assigned, uint? Colour = null, bool Own = false, string? Tip = null)
{
    /// <summary>The word of the state for a person who does not see the sign, or an empty text.</summary>
    /// <returns>The word.</returns>
    public string Word() => State switch
    {
        PadFaceState.Free => "free",
        PadFaceState.Silent => "no sound",
        PadFaceState.Waiting => "waiting",
        PadFaceState.Playing => "playing",
        PadFaceState.Recording => "recording",
        _ => string.Empty,
    };

    /// <summary>The sign of the state: a state is never only a colour.</summary>
    /// <returns>The sign, or an empty text.</returns>
    public string Sign() => State switch
    {
        PadFaceState.Silent => "∅",
        PadFaceState.Waiting => "…",
        PadFaceState.Playing => "▶",
        PadFaceState.Recording => "●",
        _ => string.Empty,
    };
}

/// <summary>
/// The pads of a device as they lie on it. A pad shows its place (1 to 16), what it plays, its colour and its state; a hit lights it with a bar for how hard it was.
/// The arrow keys go from pad to pad, Enter picks one.
/// </summary>
public sealed class PadGrid : Grid
{
    /// <summary>The kind of data that can be dropped on a pad: a text (the name of a drum, the id of a clip).</summary>
    public const string DropFormat = "ample.pad";

    // the narrowest pad (its number still fits), the one without a name, the one a grid grows to, and the widest a long name gets
    private const double Narrowest = 36, Usual = 56, Roomy = 120, Widest = 160;

    private readonly PadLayout layout;
    private readonly Pad[] pads;
    private int selected = -1;

    /// <summary>Initializes a new instance of the <see cref="PadGrid"/> class.</summary>
    /// <param name="layout">How the pads lie.</param>
    public PadGrid(PadLayout layout)
    {
        this.layout = layout ?? throw new ArgumentNullException(nameof(layout));
        for (int r = 0; r < layout.Rows; r++) RowDefinitions.Add(new RowDefinition { MinHeight = 44 });
        for (int c = 0; c < layout.Columns; c++) ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Usual) });
        AutomationProperties.SetName(this, layout.Name);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.None);   // the arrows go by the layout, below
        pads = [.. layout.Places.Select((_, i) => new Pad(i + 1))];
        for (int i = 0; i < pads.Length; i++)
        {
            int at = i;
            Pad pad = pads[i];
            SetRow(pad, layout.Places[i].Row);
            SetColumn(pad, layout.Places[i].Column);
            pad.Click += (_, _) => Pick(at);
            pad.AllowDrop = true;
            pad.DragOver += (_, e) =>
            {
                bool file = FileDropped is not null && e.Data.GetDataPresent(DataFormats.FileDrop);
                e.Effects = file || e.Data.GetDataPresent(DropFormat) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            pad.Drop += (_, e) =>
            {
                if (e.Data.GetData(DropFormat) is string what)
                {
                    e.Handled = true;
                    Dropped?.Invoke(at, what);
                }
                else if (FileDropped is { } take && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
                {
                    e.Handled = true;
                    take(at, files);
                }
            };
            pad.ContextMenuOpening += (_, e) =>
            {
                Selected = at;
                pad.ContextMenu = MenuFor?.Invoke(at);
                if (pad.ContextMenu is { } menu) ThingMenu.Open(menu, "plain");
                e.Handled = true;
            };
            pad.ContextMenu = new ContextMenu();   // without one WPF never asks
            Children.Add(pad);
        }

        PreviewKeyDown += Moved;
    }

    /// <summary>Raised when a pad was clicked or chosen with the keyboard, from 0.</summary>
    public event Action<int>? Picked;

    /// <summary>Raised when an arrow key, Home or End went to another pad, from 0: it is chosen, not clicked.</summary>
    public event Action<int>? Walked;

    /// <summary>Raised when something was dropped on a pad: the pad and the text.</summary>
    public event Action<int, string>? Dropped;

    /// <summary>Gets or sets what takes files that are dropped on a pad (from Windows or the Explorer of the Studio), or null when no pad takes one.</summary>
    public Action<int, IReadOnlyList<string>>? FileDropped { get; set; }

    /// <summary>Gets or sets what gives the menu of a pad, or null for none.</summary>
    public Func<int, ContextMenu?>? MenuFor { get; set; }

    /// <summary>Gets or sets a value indicating whether the pads take the room there is, up to a size; else they are as wide as the longest name needs.</summary>
    public bool Grows { get; set; }

    /// <summary>Gets how the pads lie.</summary>
    public PadLayout Layout => layout;

    /// <summary>Gets or sets the chosen pad, or -1; setting it raises nothing.</summary>
    public int Selected
    {
        get => selected;
        set
        {
            selected = value >= 0 && value < pads.Length ? value : -1;
            for (int i = 0; i < pads.Length; i++) pads[i].Choose(i == selected);
        }
    }

    /// <summary>Sets what a pad shows.</summary>
    /// <param name="pad">The pad, from 0.</param>
    /// <param name="face">What.</param>
    public void SetFace(int pad, PadFace face)
    {
        ArgumentNullException.ThrowIfNull(face);
        if (pad < 0 || pad >= pads.Length || pads[pad].Face == face) return;
        pads[pad].Show(face);
        InvalidateMeasure();   // the longest name can be another one
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size constraint)
    {
        double names = pads.Max(p => p.Needs), room = constraint.Width / layout.Columns;
        double width = Math.Floor(Math.Clamp(Math.Min(room, Math.Max(names, Grows ? Roomy : Usual)), Narrowest, Widest));
        foreach (ColumnDefinition column in ColumnDefinitions) if (column.Width.Value != width) column.Width = new GridLength(width);
        foreach (Pad pad in pads) pad.Fit(width);
        return base.MeasureOverride(constraint);
    }

    /// <summary>What a pad shows now, or null.</summary>
    /// <param name="pad">The pad, from 0.</param>
    /// <returns>The face.</returns>
    public PadFace? FaceOf(int pad) => pad >= 0 && pad < pads.Length ? pads[pad].Face : null;

    /// <summary>A pad was hit: it lights, with a bar for how hard.</summary>
    /// <param name="pad">The pad, from 0.</param>
    /// <param name="velocity">1 to 127.</param>
    public void Hit(int pad, int velocity) => Light(pad, velocity);

    /// <summary>A pad that is down is pressed harder or softer.</summary>
    /// <param name="pad">The pad, from 0.</param>
    /// <param name="value">0 to 127.</param>
    public void Press(int pad, int value) => Light(pad, Math.Max(1, value));

    /// <summary>A pad went up.</summary>
    /// <param name="pad">The pad, from 0.</param>
    public void Release(int pad) => Light(pad, 0);

    /// <summary>How hard a pad is lit now, 0 for not.</summary>
    /// <param name="pad">The pad, from 0.</param>
    /// <returns>0 to 127.</returns>
    public int LitOf(int pad) => pad >= 0 && pad < pads.Length ? pads[pad].Lit : 0;

    /// <summary>The pad beside another one, by how they lie.</summary>
    /// <param name="pad">The pad, from 0.</param>
    /// <param name="key">An arrow key, Home or End.</param>
    /// <returns>The pad; the same one at an edge.</returns>
    public int Beside(int pad, Key key)
    {
        if (pad < 0 || pad >= pads.Length) return 0;
        (int row, int column) = layout.Places[pad];
        (int Row, int Column) wanted = key switch
        {
            Key.Left => (row, column - 1),
            Key.Right => (row, column + 1),
            Key.Up => (row - 1, column),
            Key.Down => (row + 1, column),
            Key.Home => (row, 0),
            Key.End => (row, layout.Columns - 1),
            _ => (row, column),
        };
        for (int i = 0; i < pads.Length; i++) if (layout.Places[i] == wanted) return i;
        return pad;
    }

    private void Light(int pad, int value)
    {
        if (pad >= 0 && pad < pads.Length) pads[pad].Light(Math.Clamp(value, 0, 127));
    }

    private void Pick(int pad)
    {
        Selected = pad;
        Picked?.Invoke(pad);
    }

    private void Moved(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End)) return;
        int from = Array.FindIndex(pads, p => p.IsKeyboardFocusWithin);
        if (from < 0) return;
        e.Handled = true;
        int to = Beside(from, e.Key);
        Selected = to;
        pads[to].Focus();
        Walked?.Invoke(to);
    }

    /// <summary>One pad.</summary>
    private sealed class Pad : Button
    {
        private readonly int place;
        private readonly TextBlock title = NeonParts.Label(string.Empty, "Text", 12);
        private readonly TextBlock sign = NeonParts.Label(string.Empty, "Text", 11);
        private readonly Border colour = new() { Height = 5, VerticalAlignment = VerticalAlignment.Top };
        private readonly Border force = new() { Height = 3, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        private readonly Border ring = new() { BorderThickness = new Thickness(2), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        private readonly Polygon own = new()
        {
            Points = [new Point(0, 0), new Point(7, 0), new Point(7, 7)],
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
        };
        // the pad that is chosen: a corner and a frame in the colour of the text, which no drum has
        private readonly Polygon mark = new()
        {
            Points = [new Point(0, 0), new Point(0, 10), new Point(10, 10)],
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        private readonly Grid face = new() { MinHeight = 38 };
        private bool chosen;

        public Pad(int place)
        {
            this.place = place;
            SetResourceReference(StyleProperty, typeof(Button));
            (Margin, Padding, MinHeight) = (new Thickness(0, 0, 4, 4), new Thickness(0), 40);
            (HorizontalContentAlignment, VerticalContentAlignment) = (HorizontalAlignment.Stretch, VerticalAlignment.Stretch);
            TextBlock number = NeonParts.Label(place.ToString(System.Globalization.CultureInfo.InvariantCulture), "Muted", 10.5);
            DockPanel top = new() { Margin = new Thickness(5, 4, 8, 0) };
            DockPanel.SetDock(sign, Dock.Right);
            top.Children.Add(sign);
            top.Children.Add(number);
            (title.TextAlignment, title.Margin) = (TextAlignment.Center, new Thickness(4, 0, 4, 0));   // clear of the ring of a chosen pad
            StackPanel words = new();
            words.Children.Add(top);
            words.Children.Add(title);
            foreach (UIElement part in new UIElement[] { words, colour, force, own, ring, mark }) face.Children.Add(part);
            // the template of a button centres what it holds: the face takes the size of the button itself
            SizeChanged += (_, _) => face.Height = Math.Max(0, ActualHeight - 2);   // its width is that of the column (Fit)
            Content = face;
            force.SetResourceReference(Border.BackgroundProperty, "Accent");
            own.SetResourceReference(Shape.FillProperty, "Accent");
            mark.SetResourceReference(Shape.FillProperty, "Text");
            Show(new PadFace(string.Empty, PadFaceState.Free));
        }

        public PadFace Face { get; private set; } = new(string.Empty, PadFaceState.Free);

        public int Lit { get; private set; }

        /// <summary>Gets the width of the column in which the whole name is read.</summary>
        public double Needs
        {
            get
            {
                Typeface face = new(title.FontFamily, title.FontStyle, title.FontWeight, title.FontStretch);
                double name = new FormattedText(
                    title.Text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, title.FontSize, Brushes.Black,
                    VisualTreeHelper.GetDpi(this).PixelsPerDip).WidthIncludingTrailingWhitespace;
                return Math.Ceiling(name) + title.Margin.Left + title.Margin.Right + Margin.Right + 6;   // the border of the button, and what the letters are rounded by
            }
        }

        /// <summary>Fills a column. A fixed size of before would keep the pad from getting narrower.</summary>
        /// <param name="column">The width of the column.</param>
        public void Fit(double column) => face.Width = Math.Max(0, column - Margin.Right - 2);

        public void Show(PadFace face)
        {
            Face = face;
            title.Text = face.Title;
            title.SetResourceReference(TextBlock.ForegroundProperty, face.State is PadFaceState.Silent or PadFaceState.Free ? "Muted" : "Text");
            sign.Text = face.Sign();
            sign.SetResourceReference(TextBlock.ForegroundProperty, face.State == PadFaceState.Recording ? "Error" : "Text");
            own.Visibility = face.Own ? Visibility.Visible : Visibility.Collapsed;
            if (face.Colour is { } rgb) colour.Background = ControlPaint.Solid(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            else colour.SetResourceReference(Border.BackgroundProperty, "Line");
            ToolTip = face.Tip ?? (face.Title.Length > 0 ? face.Title : "Free");
            AutomationProperties.SetName(this, string.Join(", ", new[] { "Pad " + place, face.Title, face.Word() }.Where(t => t.Length > 0)));
            Ring();
        }

        public void Choose(bool on)
        {
            chosen = on;
            AutomationProperties.SetItemStatus(this, on ? "chosen" : string.Empty);
            Ring();
        }

        public void Light(int value)
        {
            Lit = value;
            force.Width = Math.Max(0, ActualWidth - 2) * value / 127;
            Ring();
        }

        private void Ring()
        {
            // chosen is the frame with the corner; a hit is a thin frame with the bar below it. The colours of the drums are on neither
            bool waits = Face.State == PadFaceState.Waiting;
            mark.Visibility = chosen ? Visibility.Visible : Visibility.Collapsed;
            ring.Visibility = chosen || waits || Lit > 0 ? Visibility.Visible : Visibility.Collapsed;
            ring.BorderThickness = new Thickness(chosen || waits ? 2 : 1);
            ring.SetResourceReference(Border.BorderBrushProperty, waits ? "Warning" : "Text");
        }
    }
}
