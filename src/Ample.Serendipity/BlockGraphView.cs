using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// The native board, styled as a dark designer surface: draws the blocks, their ports and links with WPF's drawing context in one pass (no element
/// per block, so a large song stays fast). Blocks are coloured by role (source, effect, mix, MIDI, other), ports and links by type (audio, MIDI,
/// control). A left drag on an empty spot draws a selection rectangle (Ctrl or Shift adds to the selection), a middle or right drag pans, the wheel
/// zooms around the mouse, F fits. A click selects a block or a link (Ctrl toggles, Shift adds), a drag moves the selected blocks (snapped to a 10 px
/// grid, Alt for free placement; the new places are written to the song when the button is let go), a drag from an output to an input makes a link
/// (the inputs that accept it light up), Delete removes the chosen link or blocks, a double click opens the block's line in the source, a right click
/// opens a menu. The buttons in the bottom right corner zoom. While a song plays, the blocks that play at the current bar light up. A block whose sound goes
/// nowhere (<see cref="BlockGraph.Unconnected"/>) has an amber "!" in its header; hovering it says why.
/// </summary>
public sealed partial class BlockGraphView : FrameworkElement
{
    // Visual Studio 2022 dark palette
    private static readonly Brush BoardBack = StudioTheme.BoardBack();
    private static readonly Brush Dot = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x33, 0x33, 0x37)));
    private static readonly Brush CardFill = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x26, 0x2D, 0x35)));   // --panel2 of the web
    private static readonly Brush ToolFill = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x22, 0x29, 0x31)));
    private static readonly Brush WellFill = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1B, 0x21, 0x28)));
    private static readonly Pen WellPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x36, 0x40, 0x4A)), 1));   // --line of the web
    private static readonly Brush LedOff = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x5A, 0x65, 0x70)));
    private static readonly Brush LedOn = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x7E, 0xD5, 0x6F)));
    private static readonly Pen PowerOn = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x7E, 0xD5, 0x6F)), 2.2));
    private static readonly Pen PowerOff = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x5A, 0x65, 0x70)), 2.2));
    private static readonly Pen VersionPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x7E, 0xD5, 0x6F)), 1.2));
    private static readonly Brush ButtonFill = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x2A, 0x32, 0x3B)));
    private static readonly Brush ButtonHover = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x34, 0x3E, 0x49)));
    private static readonly Brush PlayGlyph = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xD9, 0xE0, 0xE7)));
    private static readonly Brush HeadFill = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1D, 0x27, 0x33)));
    private static readonly Brush HeadLine = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x3F, 0x3F, 0x46)));
    private static readonly Brush LitTint = Frozen(new SolidColorBrush(StudioTheme.Argb(0x66, 0x00, 0x7A, 0xCC)));
    private static readonly Brush ShadowNear = Frozen(new SolidColorBrush(StudioTheme.Argb(0x48, 0x00, 0x00, 0x00)));
    private static readonly Brush ShadowFar = Frozen(new SolidColorBrush(StudioTheme.Argb(0x22, 0x00, 0x00, 0x00)));
    private static readonly Brush TextBrush = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)));
    private static readonly Brush Muted = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x9D, 0x9D, 0x9D)));
    private static readonly Brush PortHole = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1E, 0x1E, 0x1E)));
    private static readonly Brush TipFill = Frozen(new SolidColorBrush(StudioTheme.Argb(0xF2, 0x25, 0x25, 0x26)));
    private static readonly Brush OverlayFill = Frozen(new SolidColorBrush(StudioTheme.Argb(0xE6, 0x2D, 0x2D, 0x30)));
    private static readonly Brush OverlayOn = Frozen(new SolidColorBrush(StudioTheme.Argb(0x60, 0x00, 0x7A, 0xCC)));
    private static readonly Brush OverlayOnLine = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x00, 0x7A, 0xCC)));
    private static readonly Brush OverlayHover = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x3E, 0x3E, 0x40)));
    private static readonly Brush MarqueeFill = Frozen(new SolidColorBrush(StudioTheme.Argb(0x22, 0x00, 0x7A, 0xCC)));
    private static readonly Brush MenuBack = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1B, 0x1B, 0x1C)));
    private static readonly Brush MenuEdge = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x33, 0x33, 0x37)));
    private static readonly Pen CardPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x3F, 0x3F, 0x46)), 1));
    private static readonly Pen HoverPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x5A, 0x5A, 0x62)), 1));
    private static readonly Pen SelectedPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x00, 0x7A, 0xCC)), 2));
    private static readonly Pen SelectedHalo = Frozen(new Pen(new SolidColorBrush(StudioTheme.Argb(0x40, 0x00, 0x7A, 0xCC)), 6));
    private static readonly Pen MarqueePen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x00, 0x7A, 0xCC)), 1));
    private static readonly Pen OverlayPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x3F, 0x3F, 0x46)), 1));
    private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface SmallFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface BadgeFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Brush BadgeFill = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xCC, 0xA7, 0x00)));   // the warning amber of the Error List
    private static readonly Brush BadgeInfoFill = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x37, 0x94, 0xFF)));   // the information blue (not a palette grey)
    private static readonly Brush BadgeErrorFill = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xE5, 0x14, 0x00)));   // the error red
    private static readonly Brush BadgeText = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1E, 0x1E, 0x1E)));
    private static readonly Pen BadgeHalo = Frozen(new Pen(new SolidColorBrush(StudioTheme.Argb(0x60, 0xCC, 0xA7, 0x00)), 3));

    private static readonly Brush Quiet = StudioMaterials.On ? StudioMaterials.DimInkBrush : Muted;   // the small text on a card

    // Text styles for the FormattedText cache: (face, size, brush)
    private static readonly (Typeface Face, double Size, Brush Brush)[] Styles =
    [
        (Face, 13.5, Frozen(new SolidColorBrush(StudioTheme.Rgb(0x5F, 0xB3, 0xFF)))),   // 0 block name, in the accent blue of the web
        (SmallFace, 10.5, Quiet),     // 1 block type
        (SmallFace, 10, Quiet),       // 2 port label
        (SmallFace, 11, TextBrush),   // 3 overlay and tip text
        (SmallFace, 11, Muted),       // 4 tip type
        (SmallFace, 13, Muted),       // 5 empty board hint
        (BadgeFace, 11, BadgeText),   // 6 the mark of a warning badge
        (SmallFace, 11, Frozen(new SolidColorBrush(StudioTheme.Rgb(0x7E, 0xD5, 0x6F)))),   // 7 the version pill
        (BadgeFace, 10.5, TextBrush),   // 8 the source button
        (new Typeface(new FontFamily("Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 11, Muted),   // 9 the pin of a pinned block
        (BadgeFace, 11, Frozen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)))),   // 10 the mark of an information or error badge
        (SmallFace, 8, Quiet),   // 11 the value under a dial of a card's face
        (SmallFace, 9, StudioMaterials.On ? StudioMaterials.DimInkBrush : Frozen(new SolidColorBrush(StudioTheme.Rgb(0x76, 0x80, 0x8B)))),   // 12 the block a port of a group card belongs to, dimmed
        (Face, 13.5, StudioMaterials.DarkInkBrush),    // 13 the name on a head in the colour of a group
        (Face, 13.5, StudioMaterials.LightInkBrush),   // 14 the name on a head of metal
        (new Typeface(new FontFamily("Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 11, StudioMaterials.DarkInkBrush),   // 15 the pin on a head in a colour
        (BadgeFace, 10.5, StudioMaterials.DarkInkBrush),   // 16 the arrow on a head in a colour
        (SmallFace, 10.5, StudioMaterials.LightInkBrush),   // 17 the type and the version over a waveform
        (SmallFace, 10, StudioMaterials.LightInkBrush),     // 18 a port label over a waveform
        (BadgeFace, 10.5, Brushes.White),     // 19 LIVE on its red lamp
        (BadgeFace, 10, Brushes.Black),       // 20 APPROX on amber
    ];

    private const int TitleStyle = 0, TypeStyle = 1, PortStyle = 2, TipStyle = 3, TipMutedStyle = 4, HintStyle = 5, BadgeStyle = 6, VersionStyle = 7, ButtonStyle = 8, PinStyle = 9;
    private const int PortBlockStyle = 12;
    private const int InkTitleStyle = 13, MetalTitleStyle = 14, InkPinStyle = 15, InkButtonStyle = 16;
    private const int InfoBadgeStyle = 10, WaveTypeStyle = 17, WavePortStyle = 18, LampStyle = 19, AmberStyle = 20;

    // Port and link colours by port family (audio, midi, control, unknown)
    private static readonly Ink AudioInk = MakeInk(StudioTheme.Rgb(0x5F, 0xB3, 0xFF));     // --audio of the web
    private static readonly Ink MidiInk = MakeInk(StudioTheme.Rgb(0x7E, 0xD5, 0x6F));      // --midi
    private static readonly Ink ControlInk = MakeInk(StudioTheme.Rgb(0xF0, 0xC8, 0x69));   // --text-c
    private static readonly Ink OtherInk = MakeInk(StudioTheme.Rgb(0x9A, 0xA3, 0xAD));     // --any

    // Block colours by category (strip on the left edge, tint over the header)
    private static readonly Role SourceRole = MakeRole(StudioTheme.Rgb(0x7E, 0xD5, 0x6F));   // the green frame of an instrument card on the web
    private static readonly Role EffectRole = MakeRole(StudioTheme.Rgb(0x4E, 0xC9, 0xB0));
    private static readonly Role MixRole = MakeRole(StudioTheme.Rgb(0xD7, 0xBA, 0x7D));
    private static readonly Role MidiRole = MakeRole(StudioTheme.Rgb(0xC5, 0x86, 0xC0));
    private static readonly Role OtherRole = MakeRole(StudioTheme.Rgb(0x86, 0x86, 0x8C));


    private const double PortRadius = 5;
    private const double Corner = 6;
    private const double Strip = 4;
    private const double GridStep = 10;
    private const double BadgeRadius = 7;

    private readonly HashSet<string> selected = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Text, int Style, int Width), FormattedText> texts = [];

    // each cached text as a drawing of its glyphs: FormattedText lays its line out again at every draw (most of a frame of a big board)
    private readonly Dictionary<FormattedText, Drawing> textDrawings = new(ReferenceEqualityComparer.Instance);
    private double textDpi;

    private BlockGraph graph = BlockGraph.Empty;
    private double zoom = 1, panX, panY;

    /// <summary>Gets or sets how far every board zooms out and in (the setting "Board zoom out to" and "Board zoom in to"; 20 % to 200 % by default).</summary>
    public static (double Min, double Max) ZoomLimits { get; set; } = (0.2, 2.0);
    private Point? panFrom;
    private Point? rightDown;
    private DragState? dragging;
    private (string Block, string Output, Point Mouse)? linking;   // Output is the port the drag started at; with linkFromInput it is an input port
    private bool linkFromInput;
    private readonly Dictionary<string, (WavePeaks Peaks, StreamGeometry Shape)> waves = [];   // the waveform of each block that has sound, as a shape in a 1 x 2 box

    /// <summary>Gets or sets whether the waveforms of the blocks are drawn on their cards.</summary>
    public bool ShowWaveforms { get; set; } = true;

    /// <summary>Gives the board the waveforms of the blocks of the song that was built (an empty set takes them away).</summary>
    /// <param name="peaks">The waveform by block name.</param>
    public void SetWaveforms(IReadOnlyDictionary<string, WavePeaks> peaks)
    {
        ArgumentNullException.ThrowIfNull(peaks);
        Dictionary<string, (WavePeaks Peaks, StreamGeometry Shape)> before = new(waves, StringComparer.Ordinal);
        waves.Clear();
        foreach ((string block, WavePeaks p) in peaks)
        {
            if (block.Length == 0 || p.Columns < 2) continue;   // the master is not a block of the board
            // UI-LAG: the shape of a waveform that did not change is kept (Fuse and Pulse give the board the whole set again for every new take)
            waves[block] = before.TryGetValue(block, out var had) && ReferenceEquals(had.Peaks, p) ? had : (p, p.Fold(WaveColumns).Outline());   // a card is about 200 wide
        }

        InvalidateVisual();
    }

    /// <summary>The columns of the waveform of a card (the well of a card is about 200 board units wide; the player strip keeps the fine waveform).</summary>
    public const int WaveColumns = 200;

    private static readonly Brush WaveFill = Frozen(new SolidColorBrush(StudioTheme.Argb(0xC0, 0x5F, 0xB3, 0xFF)));   // the audio blue of the web

    /// <summary>Draws the waveform of a block in the body of its card, behind the ports (the layout of the card does not change).</summary>
    private void DrawWave(DrawingContext dc, string block, Rect body)
    {
        if (!ShowWaveforms || zoom < 0.3 || !waves.TryGetValue(block, out (WavePeaks Peaks, StreamGeometry Shape) wave)) return;
        double height = body.Height - 6;
        if (height < 8) return;
        // the shape is 1 wide and 2 high with the middle at 1: it is stretched over the body and the cut that is wanted is the whole of it
        dc.PushTransform(new MatrixTransform(body.Width, 0, 0, height / 2, body.Left, body.Top + 3));
        dc.DrawGeometry(WaveFill, null, wave.Shape);
        dc.Pop();
    }

    /// <summary>
    /// Gets or sets the control scheme of the mouse on the empty board. Off (the Studio scheme): a drag selects with a rectangle and the middle or right button moves the view.
    /// On (the web scheme): a drag with the left button moves the view and Shift+drag draws the selection rectangle (the middle button moves the view in both).
    /// </summary>
    public bool WebControls { get; set; }
    private (Point From, Point To, HashSet<string> Before)? marquee;
    private Dictionary<string, Point> moved = [];

    // what the drawing needs from the graph, made once per graph and not on every draw
    private Derived derived = new(BlockGraph.Empty);
    private (double Step, double X, double Y, DrawingBrush Brush)? gridBrush;

    private sealed class Derived(BlockGraph graph)
    {
        public Dictionary<string, GraphNode> ByName { get; } = graph.Nodes.ToDictionary(n => n.Name, StringComparer.Ordinal);

        private (string Block, HashSet<string> Names)? way;

        /// <summary>The blocks before and after a block, with itself: all that its sound comes from and goes to.</summary>
        public HashSet<string> WayOf(string block)
        {
            if (way is { } kept && kept.Block == block) return kept.Names;
            HashSet<string> names = new(StringComparer.Ordinal) { block };
            Follow(l => l.From, l => l.To);
            Follow(l => l.To, l => l.From);
            way = (block, names);
            return names;

            void Follow(Func<GraphLink, string> from, Func<GraphLink, string> to)
            {
                ILookup<string, string> next = graph.Links.ToLookup(from, to, StringComparer.Ordinal);
                HashSet<string> seen = new(StringComparer.Ordinal) { block };
                Stack<string> open = new([block]);
                while (open.TryPop(out string? at)) foreach (string n in next[at]) if (seen.Add(n)) open.Push(n);
                names.UnionWith(seen);
            }
        }

        public HashSet<string> UsedIn { get; } = [.. graph.Links.Select(l => l.To + "\n" + l.Input)];

        public HashSet<string> UsedOut { get; } = [.. graph.Links.Select(l => l.From + "\n" + l.Output)];
    }

    /// <summary>The dot grid as a brush that tiles the whole window: kept while the step and the pan do not change.</summary>
    private Brush GridBrush(double step, double offsetX, double offsetY)
    {
        if (gridBrush is { } kept && kept.Step == step && kept.X == offsetX && kept.Y == offsetY) return kept.Brush;
        GeometryDrawing dot = new(Dot, null, new RectangleGeometry(new Rect(0, 0, 1.5, 1.5)));
        DrawingGroup tile = new();
        tile.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, step, step))));
        tile.Children.Add(dot);
        tile.Freeze();
        DrawingBrush brush = new(tile)
        {
            TileMode = TileMode.Tile,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(offsetX, offsetY, step, step),
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, step, step),
        };
        brush.Freeze();
        gridBrush = (step, offsetX, offsetY, brush);
        return brush;
    }

    /// <summary>Raised when a block type is dropped from the Toolbox: the type text and the board position of the drop.</summary>
    public event Action<string, Point>? TypeDropped;

    /// <summary>Raised when a file or folder is dropped: its full path, the board point and the block it was dropped on (or null).</summary>
    public event Action<string, Point, string?>? FileDropped;

    /// <inheritdoc/>
    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        e.Effects = e.Data.GetDataPresent(ToolboxPanel.DragFormat) || e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>Whether a block card lies at a point of this view.</summary>
    internal bool HasBlockAt(Point at) => HitTest(at) is not null;

    /// <inheritdoc/>
    protected override void OnDrop(DragEventArgs e)
    {
        base.OnDrop(e);
        if (e.Data.GetData(ToolboxPanel.DragFormat) is string type && type.Length > 0) TypeDropped?.Invoke(type, ToBoard(e.GetPosition(this)));
        else if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            // a file (of the project or from the desktop) on a card points that block at it, elsewhere it makes a block
            FileDropped?.Invoke(files[0], ToBoard(e.GetPosition(this)), HitTest(e.GetPosition(this))?.Name);
        }
        e.Handled = true;
    }
    private double? playBar;
    private string? hoverBlock;
    private (string Block, string Port, bool Output)? hoverPort;
    private int hoverButton = -1;
    private string? hoverBadge;

    /// <summary>A block was dragged to a new place (board coordinates of its top left corner); raised once per moved block.</summary>
    public event Action<string, double, double>? BlockMoved;

    /// <summary>The person asks to rename a block (F2 or the menu), with the place of its name on the screen (where the name field goes).</summary>
    public event Action<GraphNode, Rect>? BlockRenameRequested;

    /// <summary>Asks to rename a block: raises <see cref="BlockRenameRequested"/> with the header of its card on the screen.</summary>
    /// <param name="name">The block.</param>
    public void RequestRename(string name)
    {
        if (!derived.ByName.TryGetValue(name, out GraphNode? node)) return;
        Point at = Where(node);
        Rect header = new(ToScreen(at), ToScreen(new Point(at.X + BlockGraph.NodeWidth, at.Y + BlockGraph.HeadHeight)));
        BlockRenameRequested?.Invoke(node, header);
    }

    /// <summary>A block was double-clicked (or "Open source" was chosen).</summary>
    public event Action<GraphNode>? BlockOpened;

    /// <summary>Raised when the line of a block is asked for: the button with the brackets on its card, or "Show source" in its menu.</summary>
    public event Action<GraphNode>? SourceRequested;

    /// <summary>The selection changed (the primary selected block name, or null).</summary>
    public event Action<string?>? SelectionChanged;

    /// <summary>The block that was chosen already was clicked again: no change of the selection, but a person points at it.</summary>
    public event Action<string>? ChosenAgain;

    /// <summary>A link was drawn from an output to an input.</summary>
    public event Action<GraphLink>? LinkRequested;

    /// <summary>A selected block should be removed (Delete); raised once per block.</summary>
    public event Action<string>? BlockRemoveRequested;

    /// <summary>The chosen link should be removed (Delete).</summary>
    public event Action<GraphLink>? LinkRemoveRequested;

    /// <summary>Gets the selected block (the primary one when several are selected), or null.</summary>
    public string? SelectedBlock { get; private set; }

    /// <summary>Raised when a block is chosen that has no card here: one of a closed group, or of a text the board does not show yet.</summary>
    public event Action<string>? HiddenChosen;

    /// <summary>Gets or sets the group card that holds the chosen block, or null: it has a line around it.</summary>
    public string? Holder
    {
        get => holder;
        set
        {
            if (holder == value) return;
            holder = value;
            InvalidateVisual();
        }
    }

    private string? holder;

    /// <summary>Gets the chosen link, or null.</summary>
    public GraphLink? SelectedLink
    {
        get => selectedLink;
        private set
        {
            selectedLink = value;
            Announce();
        }
    }

    /// <inheritdoc/>
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new BoardPeer(this);   // with a list item per block card (Z29)

    /// <summary>Gets the names of the blocks on the board, in the order of the graph (the cards UI Automation lists).</summary>
    internal IReadOnlyList<string> BlockNames => [.. graph.Nodes.Select(n => n.Name)];

    private GraphLink? selectedLink;
    private bool keyboardUsed;   // the focus ring shows after a key, not after a click (like :focus-visible)

    // what UI Automation (and a screen reader) reads as the state of the board: the selected block or link
    private void Announce() => System.Windows.Automation.AutomationProperties.SetItemStatus(this,
        selectedLink is { } l ? $"link {l.From}.{l.Output} -> {l.To}.{l.Input}" : SelectedBlock is { } b ? "block " + b : string.Empty);

    // the boxes of the blocks in board coordinates
    /// <summary>Where the card of a block is drawn, in the coordinates of this view (null when there is no such block or the card is out of view): the end of a line of Koda.</summary>
    public Rect? CardRectInView(string block)
    {
        GraphNode? node = graph.Nodes.FirstOrDefault(n => n.Name == block);
        if (node is null) return null;
        Point at = Where(node);
        Rect card = new(ToScreen(at), ToScreen(new Point(at.X + BlockGraph.NodeWidth, at.Y + node.Height)));
        return card.IntersectsWith(new Rect(0, 0, ActualWidth, ActualHeight)) ? card : null;
    }

    private IEnumerable<(string Item, Rect Box)> Boxes() => graph.Nodes.Select(n => (n.Name, new Rect(Where(n), new Size(BlockGraph.NodeWidth, n.Height))));

    // keyboard: Tab and Shift+Tab go through the blocks in rows (past the last one the focus leaves the board), the arrows go to the nearest block that way,
    // L and Shift+L go through the links of the selected block (Delete then removes the link); the block that is chosen is scrolled into view
    private bool KeyboardSelect(Key key, ModifierKeys mods)
    {
        if (graph.Nodes.Count == 0) return false;
        bool shift = (mods & ModifierKeys.Shift) != 0;
        if (key == Key.Tab && (mods & (ModifierKeys.Control | ModifierKeys.Alt)) == 0)
        {
            string? next = KeyboardNav.Step(KeyboardNav.TabOrder(Boxes()), SelectedBlock, shift);
            ChooseBlock(next);
            return next is not null;
        }

        if (BoardKeys.Owns(key, mods))
        {
            List<GraphLink> links = [.. graph.Links.Where(l => SelectedBlock is null || l.From == SelectedBlock || l.To == SelectedBlock)];
            if (links.Count == 0) return true;
            int at = SelectedLink is { } now ? links.IndexOf(now) : -1;
            SelectedLink = links[((at < 0 ? (shift ? 0 : -1) : at) + (shift ? -1 : 1) + links.Count) % links.Count];
            InvalidateVisual();
            return true;
        }

        if (mods != ModifierKeys.None || key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return false;
        if (SelectedBlock is null || !derived.ByName.TryGetValue(SelectedBlock, out GraphNode? node))
        {
            ChooseBlock(KeyboardNav.TabOrder(Boxes()).FirstOrDefault());
            return true;
        }

        NavDirection direction = key switch { Key.Left => NavDirection.Left, Key.Right => NavDirection.Right, Key.Up => NavDirection.Up, _ => NavDirection.Down };
        if (KeyboardNav.Nearest(Boxes(), new Rect(Where(node), new Size(BlockGraph.NodeWidth, node.Height)), direction) is { } target) ChooseBlock(target);
        return true;
    }

    private void ChooseBlock(string? name)
    {
        selected.Clear();
        if (name is not null) selected.Add(name);
        SelectedLink = null;
        Select(name);
        if (name is not null && derived.ByName.TryGetValue(name, out GraphNode? node))
        {
            // scroll the block into view when it is (partly) outside it
            Point at = Where(node);
            Rect screen = new(ToScreen(at), ToScreen(new Point(at.X + BlockGraph.NodeWidth, at.Y + node.Height)));
            if (!new Rect(0, 0, ActualWidth, ActualHeight).Contains(screen))
            {
                panX += (ActualWidth / 2) - (screen.X + (screen.Width / 2));
                panY += (ActualHeight / 2) - (screen.Y + (screen.Height / 2));
            }
        }

        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        keyboardUsed = InputManager.Current.MostRecentInputDevice is KeyboardDevice;   // reached by Tab: show the ring at once
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    /// <summary>Shows another graph (after an edit or another song); the view, the zoom and the selection stay when the block is still there.</summary>
    public void Show(BlockGraph next)
    {
        graph = next;
        derived = new Derived(next);
        dialLetGo.Clear();   // the graph of a newer text: its dials say what is written
        moved = [];
        HashSet<string> names = new(graph.Nodes.Select(n => n.Name), StringComparer.Ordinal);
        if (pendingSelection is { } wanted && wanted.Any(names.Contains))
        {
            // blocks that were just pasted or duplicated are chosen once the board shows them
            selected.Clear();
            selected.UnionWith(wanted.Where(names.Contains));
            Select(wanted.LastOrDefault(names.Contains));
            pendingSelection = null;
        }

        selected.RemoveWhere(n => !names.Contains(n));
        if (SelectedBlock is not null && !names.Contains(SelectedBlock)) Select(selected.FirstOrDefault());
        if (SelectedLink is not null && !graph.Links.Contains(SelectedLink)) SelectedLink = null;
        if (hoverBlock is not null && !names.Contains(hoverBlock)) hoverBlock = null;
        if (hoverPort is { } hp && !names.Contains(hp.Block)) hoverPort = null;
        if (hoverBadge is not null && !graph.Badges.ContainsKey(hoverBadge)) hoverBadge = null;
        // the list of cards for UI Automation follows the blocks (only when a client asked for the peer: nothing to do without one)
        System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(this)?.ResetChildrenCache();
        InvalidateVisual();
    }

    private IReadOnlyList<string>? pendingSelection;

    /// <summary>Gets the chosen blocks, in the order of the board.</summary>
    public IReadOnlyList<string> SelectedBlocks => [.. graph.Nodes.Select(n => n.Name).Where(selected.Contains)];

    /// <summary>Gets where a block is on the board now (its layout line or the place the board gave it), or null.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The place.</returns>
    public (double X, double Y)? PlaceOf(string block) => derived.ByName.TryGetValue(block, out GraphNode? node) ? (Where(node).X, Where(node).Y) : null;

    /// <summary>Chooses these blocks as soon as the board shows them (blocks that were just pasted are not on the board until the song is checked).</summary>
    /// <param name="blocks">The blocks.</param>
    public void SelectWhenShown(IReadOnlyList<string> blocks) => pendingSelection = blocks;

    /// <summary>Moves the board so that the cards of blocks are in view; it stays where it is when they are.</summary>
    /// <param name="blocks">The blocks.</param>
    public void BringIntoView(IReadOnlyList<string> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        Rect all = Rect.Empty;
        foreach (string name in blocks)
        {
            if (!derived.ByName.TryGetValue(name, out GraphNode? node)) continue;
            Point at = Where(node);
            all.Union(new Rect(ToScreen(at), ToScreen(new Point(at.X + BlockGraph.NodeWidth, at.Y + node.Height))));
        }

        if (all.IsEmpty || ActualWidth <= 0 || new Rect(0, 0, ActualWidth, ActualHeight).Contains(all)) return;
        if (all.Width > ActualWidth || all.Height > ActualHeight)
        {
            Fit();
            return;
        }

        panX += (ActualWidth / 2) - (all.X + (all.Width / 2));
        panY += (ActualHeight / 2) - (all.Y + (all.Height / 2));
        InvalidateVisual();
    }

    /// <summary>A command of the board from its menu (the same ids as the keys of the key map: board-copy, board-paste, board-duplicate, ...).</summary>
    public event Action<string>? BoardCommandRequested;

    /// <summary>Sets the bar that plays now (1-based, with a fraction), or null when nothing plays: the blocks that play there light up.</summary>
    public void SetPlayBar(double? bar)
    {
        if (playBar is null && bar is null) return;
        // what the board shows of the play position (the lit header and the light of a block) changes only when a new bar starts: a redraw on every tick of the
        // play timer redrew every card thirty times a second while the song played, which made dragging slow (owner, 2026-11-25)
        bool sameBar = playBar is { } before && bar is { } now && Math.Floor(before) == Math.Floor(now);
        playBar = bar;
        if (!sameBar) InvalidateVisual();
    }

    /// <summary>The board point in the middle of the view (where a new block goes).</summary>
    public Point ViewCentre => ToBoard(new Point(ActualWidth / 2, ActualHeight / 2));

    /// <summary>Zooms and pans so every block is in view.</summary>
    public void Fit()
    {
        if (graph.Nodes.Count == 0 || ActualWidth <= 0) return;
        double left = graph.Nodes.Min(n => n.X), top = graph.Nodes.Min(n => n.Y);
        double right = graph.Nodes.Max(n => n.X) + BlockGraph.NodeWidth, bottom = graph.Nodes.Max(n => n.Y + n.Height);
        double fitted = Math.Min((ActualWidth - 80) / Math.Max(1, right - left), (ActualHeight - 80) / Math.Max(1, bottom - top));
        zoom = Math.Clamp(fitted, ZoomLimits.Min, Math.Max(ZoomLimits.Min, Math.Min(1.5, ZoomLimits.Max)));   // Fit never goes past the limits
        panX = 40 - (left * zoom);
        panY = 40 - (top * zoom);
        InvalidateVisual();
    }

    /// <summary>The first look at a board: as <see cref="Fit"/>. AMPLE Metal puts it in the middle and keeps the names readable: a board that is too large
    /// then starts at the chosen block, or else at its last one, the master.</summary>
    internal void FitToRead()
    {
        Fit();
        if (!StudioMaterials.On || graph.Nodes.Count == 0 || ActualWidth <= 0) return;
        zoom = Math.Max(zoom, Math.Min(StudioSizes.LeastZoom, ZoomLimits.Max));
        double left = graph.Nodes.Min(n => n.X), top = graph.Nodes.Min(n => n.Y);
        double right = graph.Nodes.Max(n => n.X) + BlockGraph.NodeWidth, bottom = graph.Nodes.Max(n => n.Y + n.Height);
        double wide = (right - left) * zoom, high = (bottom - top) * zoom;
        GraphNode at = graph.Nodes.FirstOrDefault(n => n.Name == SelectedBlock) ?? graph.Nodes.MaxBy(n => n.X)!;
        panX = Side(ActualWidth, wide, left, right, at.X + (BlockGraph.NodeWidth / 2));
        panY = Side(ActualHeight, high, top, bottom, at.Y + (at.Height / 2));

        // one direction: all of it in the middle, or the block in the middle with no more than 40 units of room past the ends of the board
        double Side(double room, double size, double from, double to, double middle) => size <= room - 80
            ? ((room - size) / 2) - (from * zoom)
            : Math.Clamp((room / 2) - (middle * zoom), room - 40 - (to * zoom), 40 - (from * zoom));
        InvalidateVisual();
    }

    /// <summary>For a picture: every block in view, also below the smallest zoom a person can choose.</summary>
    public void FitForPicture()
    {
        if (graph.Nodes.Count == 0 || ActualWidth <= 0) return;
        double left = graph.Nodes.Min(n => n.X), top = graph.Nodes.Min(n => n.Y);
        double right = graph.Nodes.Max(n => n.X) + BlockGraph.NodeWidth, bottom = graph.Nodes.Max(n => n.Y + n.Height);
        zoom = Math.Clamp(Math.Min((ActualWidth - 40) / Math.Max(1, right - left), (ActualHeight - 40) / Math.Max(1, bottom - top)), 0.01, 1.5);
        panX = 20 - (left * zoom);
        panY = 20 - (top * zoom);
        InvalidateVisual();
    }

    /// <summary>Selects a block by name (null: none).</summary>
    /// <summary>Selects a block and brings it into view (a Ctrl+click on its name in the source editor).</summary>
    /// <param name="block">The block.</param>
    public void ShowBlock(string block) => ChooseBlock(block);

    /// <summary>Adds a block to the chosen blocks (as Ctrl+click does), for UI Automation: a screen reader or a test chooses several blocks without keys.</summary>
    /// <param name="block">The block.</param>
    public void AddToSelection(string block)
    {
        if (!graph.Nodes.Any(n => n.Name == block)) return;
        if (SelectedBlock is { } first) selected.Add(first);
        selected.Add(block);
        SelectedLink = null;
        Select(SelectedBlock ?? block);
        InvalidateVisual();
    }

    /// <summary>Takes a block out of the chosen blocks.</summary>
    /// <param name="block">The block.</param>
    public void RemoveFromSelection(string block)
    {
        selected.Remove(block);
        if (SelectedBlock == block) Select(selected.Count > 0 ? SelectedBlocks.FirstOrDefault() : null);
        InvalidateVisual();
    }

    public void SelectBlock(string? block)
    {
        if (block is not null && HiddenChosen is { } hidden && graph.Nodes.All(n => n.Name != block))
        {
            hidden(block);   // no card: the song keeps the choice
            return;
        }

        selected.Clear();
        if (block is not null) selected.Add(block);
        Select(block);
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        long renderStart = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            RenderBoard(dc);
        }
        finally
        {
            RenderTrace.Note("board", renderStart);
        }
    }

    private bool cardNoted;

    private void RenderBoard(DrawingContext dc)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.DrawRectangle(BoardBack, null, new Rect(0, 0, ActualWidth, ActualHeight));
        double step = 20 * zoom;
        while (step < 14) step *= 2;   // the grid stays readable when zoomed far out (and the loop ends for any positive zoom)
        // the dots are one tiled brush (one draw call) instead of a rectangle per dot (about two thousand in a window)
        dc.DrawRectangle(GridBrush(step, ((panX % step) + step) % step, ((panY % step) + step) % step), null, new Rect(0, 0, ActualWidth, ActualHeight));

        dc.PushTransform(new MatrixTransform(zoom, 0, 0, zoom, panX, panY));
        Dictionary<string, GraphNode> byName = derived.ByName;
        Rect visible = new(ToBoard(new Point(0, 0)), ToBoard(new Point(ActualWidth, ActualHeight)));   // in board coordinates: what is outside it is not drawn

        long linksStart = System.Diagnostics.Stopwatch.GetTimestamp();
        // links, under the blocks. AMPLE Metal dims what is not on the way of the chosen block, and draws the links between two groups as one cable
        HashSet<string>? way = StudioMaterials.On && ChosenCard(byName) is { } one ? derived.WayOf(one) : null;
        if (StudioMaterials.On) DrawCables(dc, byName, visible, way, dpi);
        foreach (GraphLink link in graph.Links)
        {
            if (StudioMaterials.On && link != SelectedLink && IsCable(link, byName)) continue;
            if (LinkEnds(link, byName) is not { } ends) continue;
            double reach = Math.Max(40, Math.Abs(ends.End.X - ends.Start.X) / 2);   // a curve bends outwards by this much at most
            Point low = new(Math.Min(ends.Start.X, ends.End.X) - reach, Math.Min(ends.Start.Y, ends.End.Y) - 4);
            Point high = new(Math.Max(ends.Start.X, ends.End.X) + reach, Math.Max(ends.Start.Y, ends.End.Y) + 4);
            Rect around = new(low, high);
            if (!around.IntersectsWith(visible) && link != SelectedLink) continue;
            Ink ink = InkOf(byName[link.From].OutputType(link.Output));
            StreamGeometry curve = Curve(ends.Start, ends.End);
            if (link == SelectedLink)
            {
                dc.DrawGeometry(null, ink.Glow, curve);
                dc.DrawGeometry(null, ink.Chosen, curve);
            }
            else
            {
                bool hot = hoverBlock is not null && (link.To == hoverBlock || link.From == hoverBlock);
                bool aside = !hot && way is not null && !(way.Contains(link.From) && way.Contains(link.To));
                if (aside) dc.PushOpacity(StudioSizes.OffTheWay);
                dc.DrawGeometry(null, hot ? ink.Hot : ink.Link, curve);
                if (aside) dc.Pop();
            }
        }

        // the link being drawn, and the type it carries (for the highlighted inputs)
        string? draftType = null;
        if (linking is { } draft && byName.TryGetValue(draft.Block, out GraphNode? source))
        {
            draftType = linkFromInput ? source.InputType(draft.Output) : source.OutputType(draft.Output);
            Point p = Where(source);
            if (linkFromInput)
            {
                if (source.InputAt(draft.Output, p.X, p.Y) is { } inputEnd)
                {
                    Point start = ToBoard(draft.Mouse);
                    if (hoverPort is { Output: true } from && byName.TryGetValue(from.Block, out GraphNode? origin) && from.Block != draft.Block
                        && Accepts(origin.OutputType(from.Port), draftType))
                    {
                        Point q = Where(origin);
                        if (origin.OutputAt(from.Port, q.X, q.Y) is { } c) start = new Point(c.X, c.Y);
                    }

                    dc.DrawGeometry(null, InkOf(draftType).Draft, Curve(start, new Point(inputEnd.X, inputEnd.Y)));
                }
            }
            else if (source.OutputAt(draft.Output, p.X, p.Y) is { } o)
            {
                Point end = ToBoard(draft.Mouse);
                if (hoverPort is { } target && !target.Output && byName.TryGetValue(target.Block, out GraphNode? into) && target.Block != draft.Block
                    && Accepts(draftType, into.InputType(target.Port)))
                {
                    Point q = Where(into);
                    if (into.InputAt(target.Port, q.X, q.Y) is { } c) end = new Point(c.X, c.Y);
                }

                dc.DrawGeometry(null, InkOf(draftType).Draft, Curve(new Point(o.X, o.Y), end));
            }
        }

        RenderTrace.Note("board links", linksStart);
        long nodesStart = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (GraphNode node in graph.Nodes)
        {
            Point at = Where(node);
            if (!new Rect(at.X - 12, at.Y - 12, BlockGraph.NodeWidth + 24, node.Height + 24).IntersectsWith(visible)) continue;   // outside the view: not drawn
            bool aside = way is not null && !way.Contains(node.Name) && linking is null;
            if (aside) dc.PushOpacity(StudioSizes.OffTheWay);
            DrawNode(dc, node, derived.UsedIn, derived.UsedOut, draftType, dpi);
            if (aside) dc.Pop();
        }

        RenderTrace.Note("board cards", nodesStart);
        DrawGhosts(dc, dpi);   // R3: the blocks a draft of Koda would add, dashed
        dc.Pop();

        // the keyboard focus: a thin ring inside the edge, shown after a key (not after a click)
        if (ShotFocus.Shows(this) && keyboardUsed) dc.DrawRectangle(null, MarqueePen, new Rect(1.5, 1.5, Math.Max(0, ActualWidth - 3), Math.Max(0, ActualHeight - 3)));

        // screen-space overlays: the selection rectangle, the port tip, the zoom buttons
        if (marquee is { } m)
        {
            Rect r = new(m.From, m.To);
            dc.DrawRectangle(MarqueeFill, MarqueePen, new Rect(Math.Round(r.X) + 0.5, Math.Round(r.Y) + 0.5, Math.Round(r.Width), Math.Round(r.Height)));
        }

        if (hoverPort is { } tip && byName.TryGetValue(tip.Block, out GraphNode? tipNode))
        {
            Point tp = Where(tipNode);
            (double X, double Y)? c = tip.Output ? tipNode.OutputAt(tip.Port, tp.X, tp.Y) : tipNode.InputAt(tip.Port, tp.X, tp.Y);
            string type = tip.Output ? tipNode.OutputType(tip.Port) : tipNode.InputType(tip.Port);
            string said = tip.Output ? tipNode.OutputTip(tip.Port) : tipNode.InputTip(tip.Port);
            if (c is { } cc) DrawPortTip(dc, ToScreen(new Point(cc.X, cc.Y)), said.Length > 0 ? said : tip.Port, type, tip.Output, dpi);
        }
        else if (hoverLinkTip is { } linkTip)
        {
            DrawPortTip(dc, linkTip.At, linkTip.Text, string.Empty, true, dpi);   // a link bundled into a collapsed point: the port it really ends at
        }

        if (hoverBadge is not null && byName.TryGetValue(hoverBadge, out GraphNode? badgeNode))
        {
            Point at = Where(badgeNode);
            Rect card = new(ToScreen(at), ToScreen(new Point(at.X + BlockGraph.NodeWidth, at.Y + badgeNode.Height)));
            DrawBadgeHint(dc, card, Badge(hoverBadge), dpi);
        }

        if (graph.Nodes.Count == 0 && ActualWidth > 0)
        {
            FormattedText hint = Text("Add a block from the toolbox to start", HintStyle, 400, dpi);
            DrawText(dc, hint, new Point((ActualWidth - hint.Width) / 2, (ActualHeight - hint.Height) / 2));
        }

        if (RenderTrace.On && !cardNoted && graph.Nodes.Count > 0 && IsLoaded && ActualWidth > 0)
        {
            cardNoted = true;   // where the first card is on the screen, for a measurement script that drags it
            GraphNode first = graph.Nodes[0];
            Point grab = PointToScreen(ToScreen(new Point(Where(first).X + 50, Where(first).Y + (BlockGraph.HeadHeight / 2))));
            RenderTrace.Line(FormattableString.Invariant($"card {first.Name} screen {grab.X:0} {grab.Y:0}"));
            if (graph.Nodes.FirstOrDefault(n => n.HasAudio) is { } sounding)
            {
                Rect play = PlayRect(sounding, Where(sounding));
                Rect well = WellRect(sounding, Where(sounding));
                Point button = PointToScreen(ToScreen(new Point(play.X + (play.Width / 2), play.Y + (play.Height / 2))));
                Point middle = PointToScreen(ToScreen(new Point(well.X + (well.Width / 2), well.Y + (well.Height / 2))));
                RenderTrace.Line(FormattableString.Invariant($"play {sounding.Name} screen {button.X:0} {button.Y:0} wave {middle.X:0} {middle.Y:0}"));
            }
        }

        DrawZoomButtons(dc, dpi);
        long mapStart = System.Diagnostics.Stopwatch.GetTimestamp();
        DrawMiniMap(dc);
        RenderTrace.Note("board minimap", mapStart);
        DrawCrumbs(dc, dpi);
        long overlay = System.Diagnostics.Stopwatch.GetTimestamp();
        Drawn?.Invoke();   // an overlay that follows the board (the play lights) puts its marks back
        RenderTrace.Note("overlay", overlay);
    }

    /// <summary>Gets or sets the colours of the groups of the song (AMPLE Metal).</summary>
    internal GroupColours Groups
    {
        get => groupColours;
        set
        {
            if (ReferenceEquals(value, groupColours)) return;
            groupColours = value;
            InvalidateVisual();
        }
    }

    private GroupColours groupColours = GroupColours.None;

    // the colour of the head of a card in AMPLE Metal: the tint the person gave it, else that of its group
    private Color? HeadColour(GraphNode node) => TintPen(node.Tint)?.Brush is SolidColorBrush own ? own.Color
        : node.IsGroupPart ? groupColours.OfGroup(node.Name) : groupColours.OfBlock(node.Name);

    // a button of a card: a key in AMPLE Metal
    private static void DrawCardButton(DrawingContext dc, Rect box, bool hover, double corner)
    {
        if (!StudioMaterials.On)
        {
            dc.DrawRoundedRectangle(hover ? ButtonHover : ButtonFill, WellPen, box, corner, corner);
            return;
        }

        StudioMaterials.Key(dc, box, null);
        if (hover) dc.DrawRoundedRectangle(null, StudioMaterials.Mark, box, 3, 3);
    }

    private void DrawNode(DrawingContext dc, GraphNode node, HashSet<string> usedIn, HashSet<string> usedOut, string? draftType, double dpi)
    {
        if (node.IsGroupPart)
        {
            DrawGroupCard(dc, node, usedIn, usedOut, draftType, dpi);
            return;
        }

        Point p = Where(node);
        double w = BlockGraph.NodeWidth;
        Rect box = new(p.X, p.Y, w, node.Height);
        Rect head = new(p.X, p.Y, w, BlockGraph.HeadHeight);
        Role role = RoleOf(node.Category);
        bool isSelected = selected.Contains(node.Name);

        // drop shadow: two offset rounded rectangles with a low alpha
        dc.DrawRoundedRectangle(ShadowFar, null, new Rect(p.X + 1, p.Y + 5, w + 2, node.Height + 2), Corner + 2, Corner + 2);
        dc.DrawRoundedRectangle(ShadowNear, null, new Rect(p.X + 1, p.Y + 2, w, node.Height), Corner, Corner);
        if (isSelected) dc.DrawRoundedRectangle(null, SelectedHalo, box, Corner + 1, Corner + 1);

        // the card of the web Studio: a dark header with the name in the middle, a tool row, the ports, and a footer with a play button and the waveform for a block that sounds
        CardBuildState? build = buildStates.GetValueOrDefault(node.Name);
        bool off = !node.Enabled || build?.Kind == CardBuildKind.Stale;
        if (off) dc.PushOpacity(node.Enabled ? 0.7 : 0.55);   // switched off, or built from an older text: faded, as on the web
        Rect tools = new(p.X, p.Y + BlockGraph.HeadHeight, w, BlockGraph.ToolbarHeight);
        if (!Clips.TryGetValue(box, out RectangleGeometry? clip))
        {
            if (Clips.Count > 4096) Clips.Clear();
            clip = new RectangleGeometry(box, Corner, Corner);
            clip.Freeze();
            Clips[box] = clip;
        }

        dc.PushClip(clip);
        bool metal = StudioMaterials.On;
        Color? colour = metal ? HeadColour(node) : null;
        if (metal)
        {
            StudioMaterials.Plate(dc, box, StudioMaterials.StripFace(colour), grain: zoom >= 0.7);
            StudioMaterials.Head(dc, head, colour);
        }
        else
        {
            dc.DrawRectangle(CardFill, null, box);
            dc.DrawRectangle(HeadFill, null, head);
        }

        if (!metal && TintBrush(node.Tint) is { } tintFill) dc.DrawRectangle(tintFill, null, new Rect(p.X, p.Y, w, 3));   // the tint: a strip on top, as on the web
        if (Plays(node) && !metal) dc.DrawRectangle(LitTint, null, head);   // the metal head shows it with its light

        dc.DrawRectangle(metal ? StudioMaterials.Shade : ToolFill, null, tools);
        if (node.HasAudio) DrawWaveOnCard(dc, node, p, colour is not null);
        dc.DrawRectangle(HeadLine, null, new Rect(p.X, tools.Bottom - 1, w, 1));
        dc.DrawRectangle(HeadLine, null, new Rect(p.X, p.Y + BlockGraph.HeadHeight - 1, w, 1));
        if (build?.Kind == CardBuildKind.Running) dc.DrawRectangle(BuildBarBrush, null, new Rect(p.X, box.Bottom - 3, w * Math.Max(0.04, build.Fraction), 3));   // how far it is
        dc.Pop();
        if (build?.Kind == CardBuildKind.Running) dc.DrawRoundedRectangle(null, BuildGlowPen, box, Corner + 1, Corner + 1);
        graph.Badges.TryGetValue(node.Name, out BlockBadge? problems);   // made once per check (BlockBadges.For), only looked up here
        bool failed = build?.Kind is CardBuildKind.Failed or CardBuildKind.Blocked || problems?.Errors > 0;   // an error in the block's lines: a red frame
        Pen frame = failed ? FailedPen : TintPen(node.Tint) ?? role.Frame;
        dc.DrawRoundedRectangle(null, isSelected || node.Name == holder ? SelectedPen : node.Name == hoverBlock ? HoverPen : frame, box, Corner, Corner);
        if (node.HasAudio && zoom >= 0.3 && BlockWaves.InRow) DrawFooter(dc, node, p, w);
        if (off) dc.Pop();

        DrawPorts(dc, node, p, usedIn, usedOut, draftType, dpi);

        if (zoom >= 0.55 && FaceOf(node) is { Count: > 0 } face)
        {
            DrawFace(dc, face, box, colour ?? StudioMaterials.Pink, dpi);   // F5: the dials of a component's layout; a dial being turned shows where the hand has it
        }

        // a block with errors or warnings in its lines, or whose sound goes nowhere: a badge at the right end of the header with the count
        // of its errors (red) or warnings (amber), or a blue "i" (it stays visible when zoomed far out); the colour follows the Error List (Z17)
        bool badged = problems is not null;
        if (problems is not null) DrawBadge(dc, node, problems, dpi);

        if (zoom < 0.3) return;   // far out a block is a card without text
        if (!node.Enabled) dc.PushOpacity(0.55);
        // header: a status light on the left (lit while its part plays), the name in the middle, the power ring on the right
        if (node.HasAudio && !BlockWaves.InRow) DrawHeadPlay(dc, node, p);
        else
        {
            Brush light = Plays(node) ? LedOn : LedOf(buildStates.GetValueOrDefault(node.Name));
            dc.DrawEllipse(light, metal ? StudioMaterials.Edge : null, new Point(p.X + 14, p.Y + (BlockGraph.HeadHeight / 2)), 3.5, 3.5);
        }

        Rect power = PowerRect(p);
        if (pins.Contains(node.Name))
        {
            FormattedText pin = Text("\uE718", colour is null ? PinStyle : InkPinStyle, 20, dpi);   // the pin of Segoe MDL2 Assets: this block stays where it is
            DrawText(dc, pin, new Point(power.X - 4 - pin.WidthIncludingTrailingWhitespace, p.Y + ((BlockGraph.HeadHeight - pin.Height) / 2)));
        }

        if (metal) StudioMaterials.Led(dc, new Point(power.X + (power.Width / 2), power.Y + (power.Height / 2)), 5.5, node.Enabled ? StudioMaterials.Green : null);
        else dc.DrawEllipse(null, node.Enabled ? PowerOn : PowerOff, new Point(power.X + (power.Width / 2), power.Y + (power.Height / 2)), 7, 7);
        if (!node.Enabled && !metal) dc.DrawLine(PowerOff, new Point(power.Left + 4, power.Bottom - 4), new Point(power.Right - 4, power.Top + 4));
        // tool row: the type and the version on the left, the source button on the right
        double ty = p.Y + BlockGraph.HeadHeight + (BlockGraph.ToolbarHeight / 2);
        bool overWave = TextOverWave(node.Name);
        FormattedText kind = Text(node.Type, overWave ? WaveTypeStyle : TypeStyle, 110, dpi);
        DrawText(dc, kind, new Point(p.X + 10, ty - (kind.Height / 2)));
        double used = p.X + 10 + kind.WidthIncludingTrailingWhitespace;   // the right end of what the tool row shows on its left
        if (node.Version.Length > 0)
        {
            FormattedText version = Text("v" + node.Version.TrimStart('v'), overWave ? WaveTypeStyle : VersionStyle, 60, dpi);
            Rect pill = new(p.X + 18 + kind.WidthIncludingTrailingWhitespace, ty - 8, version.WidthIncludingTrailingWhitespace + 12, 16);
            dc.DrawRoundedRectangle(null, VersionPen, pill, 8, 8);
            DrawText(dc, version, new Point(pill.X + 6, ty - (version.Height / 2)));
            used = pill.Right;
        }

        if (node.Baked)
        {
            FormattedText baked = Text("baked", overWave ? WaveTypeStyle : VersionStyle, 60, dpi);
            double bx = used + 6;
            Rect bakedPill = new(bx, ty - 8, baked.WidthIncludingTrailingWhitespace + 12, 16);
            dc.DrawRoundedRectangle(null, VersionPen, bakedPill, 8, 8);
            DrawText(dc, baked, new Point(bakedPill.X + 6, ty - (baked.Height / 2)));
            used = bakedPill.Right;
        }

        Rect source = SourceRect(p);
        Rect leftmost = source;
        if (HasAvatar(node.Type))
        {
            Rect avatar = AvatarRect(p);
            leftmost = avatar;
            bool outNow = AvatarOut?.Invoke(node.Name) == true;
            DrawCardButton(dc, avatar, hoverButton2 == (node.Name, "avatar") || outNow, 4);
            FormattedText glyph = Text(node.Type == "miauw" ? "🐱" : "🦙", ButtonStyle, 40, dpi);
            DrawText(dc, glyph, new Point(avatar.X + ((avatar.Width - glyph.WidthIncludingTrailingWhitespace) / 2), avatar.Y + ((avatar.Height - glyph.Height) / 2)));
        }

        // how the block plays: a chip beside the buttons, or in the head when the row is full
        double right = leftmost.X - 6, headLeft = 0;
        if (FuseSettings.Current.ShowBadges && fuseStates.TryGetValue(node.Name, out FuseKind fuse) && zoom >= 0.45)
        {
            FormattedText word = Text(FuseBadge(fuse), fuse == FuseKind.Realtime ? LampStyle : fuse == FuseKind.Approximation ? AmberStyle : PortStyle, 48, dpi);
            (Rect chip, bool inHead) = FuseChip(p, used + 6, right, node.HasAudio && !BlockWaves.InRow ? 30 : 22, new Size(word.WidthIncludingTrailingWhitespace, word.Height));
            if (fuse == FuseKind.Realtime) DrawLamp(dc, chip);
            else dc.DrawRoundedRectangle(FuseFill(fuse), null, chip, 3, 3);
            DrawText(dc, word, new Point(chip.X + 4, chip.Y + (fuse == FuseKind.Realtime ? -0.5 : 0.5)));   // the capitals in the middle of the lamp
            if (inHead) headLeft = chip.Right + 4 - p.X;
            else right = chip.X - 6;
        }

        // the name in the middle of the head, clear of what stands at both ends
        double room = Math.Min(w - (badged ? 114 : 60), w - (2 * headLeft));
        FormattedText title = Text(node.Title.Length > 0 ? node.Title : node.Name, !metal ? TitleStyle : colour is null ? MetalTitleStyle : InkTitleStyle, Math.Max(20, room), dpi);
        DrawText(dc, title, new Point(p.X + ((w - title.WidthIncludingTrailingWhitespace) / 2), p.Y + ((BlockGraph.HeadHeight - title.Height) / 2)));

        // the build state in the room left between the pills and the buttons (the light of the card still shows it when there is none)
        double stateRoom = Math.Min(90, right - used - 8);
        if (buildStates.GetValueOrDefault(node.Name) is { Text.Length: > 0 } said && stateRoom >= 28)
        {
            FormattedText state = Text(said.Text, overWave ? WaveTypeStyle : TypeStyle, stateRoom, dpi);
            DrawText(dc, state, new Point(right - state.WidthIncludingTrailingWhitespace, ty - (state.Height / 2)));
        }

        DrawCardButton(dc, source, hoverButton2 == (node.Name, "source"), 4);
        FormattedText code = Text("</>", ButtonStyle, 40, dpi);
        DrawText(dc, code, new Point(source.X + ((source.Width - code.WidthIncludingTrailingWhitespace) / 2), source.Y + ((source.Height - code.Height) / 2)));
        if (!node.Enabled) dc.Pop();
    }

    // the input ports on the left edge and the output ports on the right edge of a card, with their names when zoomed in enough
    private void DrawPorts(DrawingContext dc, GraphNode node, Point p, HashSet<string> usedIn, HashSet<string> usedOut, string? draftType, double dpi)
    {
        bool labels = zoom >= 0.45;
        for (int i = 0; i < node.Inputs.Count; i++)
        {
            string port = node.Inputs[i];
            (double x, double y) = node.InputAt(port, p.X, p.Y)!.Value;
            string type = i < node.InputTypes.Count ? node.InputTypes[i] : "";
            bool hot = hoverPort is { } h && !h.Output && h.Block == node.Name && h.Port == port;
            bool ownInput = linkFromInput && linking is { } own1 && own1.Block == node.Name && own1.Output == port;
            // a port that fits the output being dragged (never a collapsed point)
            bool accept = !linkFromInput && draftType is not null && linking is { } d && d.Block != node.Name && Accepts(draftType, type) && TakesNewLinks(node);
            bool dim = draftType is not null && !accept && !ownInput;
            if (dim) dc.PushOpacity(0.3);
            bool usedPoint = node.PortsCollapsed && UsesPoint(usedIn, node.Name, port);   // a collapsed point with links
            DrawPort(dc, new Point(x, y), type, usedIn.Contains(node.Name + "\n" + port) || usedPoint || ownInput, hot || ownInput, accept);
            if (labels) DrawPortLabel(dc, node.InputLabel(port), node.InputBlock(port), x + Strip + 7, y - 7, input: true, dpi, TextOverWave(node.Name));
            if (dim) dc.Pop();
        }

        for (int i = 0; i < node.Outputs.Count; i++)
        {
            string port = node.Outputs[i];
            (double x, double y) = node.OutputAt(port, p.X, p.Y)!.Value;
            string type = i < node.OutputTypes.Count ? node.OutputTypes[i] : "";
            bool hot = hoverPort is { } h && h.Output && h.Block == node.Name && h.Port == port;
            bool own = !linkFromInput && linking is { } d && d.Block == node.Name && d.Output == port;
            // an output that fits the input being dragged (never a collapsed point)
            bool take = linkFromInput && draftType is not null && linking is { } from && from.Block != node.Name && Accepts(type, draftType) && TakesNewLinks(node);
            bool dim = draftType is not null && !own && !take;
            if (dim) dc.PushOpacity(0.3);
            bool usedPoint = node.PortsCollapsed && UsesPoint(usedOut, node.Name, port);   // a collapsed point with links
            DrawPort(dc, new Point(x, y), type, usedOut.Contains(node.Name + "\n" + port) || usedPoint || own, hot || own, take);
            if (labels) DrawPortLabel(dc, node.OutputLabel(port), node.OutputBlock(port), x - 9, y - 7, input: false, dpi, TextOverWave(node.Name));

            if (dim) dc.Pop();
        }
    }

    // F5.1: a dial of a card's face turned by a vertical drag (150 px is the whole turn); written as one change on release, Esc puts it back
    private (string Block, int Index, double StartY, double StartPart, double Part)? dialTurn;

    private CardFaceItem? dialItem;
    private readonly DialAudition dialHeard = new();

    // dials let go at a value that is written but not yet in the graph (the check of the text lands later, much later in a big song): they stay where the hand
    // left them until the next graph, instead of going back to the value before the turn and forward again
    private readonly Dictionary<(string Block, int Index), (double Part, string Property)> dialLetGo = [];

    /// <summary>A dial that was let go was not written (the edit was refused, or changed nothing): it shows what the graph has again.</summary>
    /// <param name="block">The block.</param>
    /// <param name="property">The property of the dial.</param>
    internal void DialNotWritten(string block, string property)
    {
        foreach ((string Block, int Index) key in dialLetGo.Where(d => d.Key.Block == block && d.Value.Property == property).Select(d => d.Key).ToList())
        {
            dialLetGo.Remove(key);
        }

        InvalidateVisual();
    }

    /// <summary>The dials of a card as they are shown: a dial that is turned where the hand has it, one that was let go where it was let go.</summary>
    /// <param name="node">The card.</param>
    /// <returns>The dials, or an empty list.</returns>
    internal IReadOnlyList<CardFaceItem> FaceOf(GraphNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (CardFace?.Invoke(node) is not { Count: > 0 } face) return [];
        List<CardFaceItem>? shown = null;
        for (int i = 0; i < face.Count; i++)
        {
            double? part = dialTurn is { } t && t.Block == node.Name && t.Index == i ? t.Part : dialLetGo.TryGetValue((node.Name, i), out var left) ? left.Part : null;
            if (part is not { } at) continue;
            shown ??= [.. face];
            shown[i] = face[i] with { Part = at, Value = Serendipity.CardFace.ValueAt(face[i], at) };
        }

        return shown ?? face;
    }

    /// <summary>Raised while a dial on a card turns, at each new value (the block, the property and the value as text): the live chain hears it before it is written.</summary>
    public event Action<string, string, string>? CardDialMoved;

    // a turn that is given up: the chain hears the written value again
    private void HearDialBack(string block)
    {
        if (dialItem is { } item && dialHeard.Cancelled() is { } back)
        {
            CardDialMoved?.Invoke(block, item.Property, back);
            KnobTape.Cancel(block, item.Property);   // a recording forgets the movement that was taken back
        }
    }

    /// <summary>Raised for a right click on a dial of a card (the block and the property): it has the menu of MIDI Learn.</summary>
    public event Action<string, string>? DialMenuRequested;

    /// <summary>Opens an empty menu at the pointer, to be filled at once.</summary>
    /// <returns>The menu.</returns>
    internal static System.Windows.Controls.ContextMenu OpenMenuAtPointer() => new() { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint, IsOpen = true };

    /// <summary>Raised when a dial on a card is let go at a new value (the block, the property and the value as text).</summary>
    public event Action<string, string, string>? CardDialChanged;

    // the dial of a card under a point (the same places DrawFace uses)
    private (GraphNode Node, int Index, CardFaceItem Item)? DialAt(Point screen)
    {
        if (zoom < 0.55 || CardFace is null) return null;
        Point b = ToBoard(screen);
        for (int n = graph.Nodes.Count - 1; n >= 0; n--)
        {
            GraphNode node = graph.Nodes[n];
            Point p = Where(node);
            if (!new Rect(p.X, p.Y, BlockGraph.NodeWidth, node.Height).Contains(b)) continue;
            IReadOnlyList<CardFaceItem> face = FaceOf(node);   // a second turn starts where the first was let go
            for (int i = 0; i < face.Count; i++)
            {
                if (face[i].Property.Length > 0 && FaceDialRect(face.Count, i, new Rect(p.X, p.Y, BlockGraph.NodeWidth, node.Height)).Contains(b)) return (node, i, face[i]);
            }

            return null;
        }

        return null;
    }

    private static Rect FaceDialRect(int count, int i, Rect box)
    {
        const double Dial = 9, Step = 34;
        double left = box.X + ((box.Width - (count * Step)) / 2) + (Step / 2);
        double y = box.Y + BlockGraph.HeadHeight + BlockGraph.ToolbarHeight + Dial + 4;
        return new Rect(left + (i * Step) - (Step / 2), y - Dial - 2, Step, (Dial * 2) + 14);
    }

    /// <summary>Gets or sets what gives the dials of a card's face (F5: the knobs and sliders of a component's layout), or null for none.</summary>
    public Func<GraphNode, IReadOnlyList<CardFaceItem>>? CardFace { get; set; }

    // F5: the face of a card: small dials in a row in the middle of the body, under the toolbar, each with its value
    private void DrawFace(DrawingContext dc, IReadOnlyList<CardFaceItem> face, Rect box, Color colour, double dpi)
    {
        const double Dial = 9, Step = 34;
        double width = face.Count * Step;
        double left = box.X + ((box.Width - width) / 2) + (Step / 2);
        double y = box.Y + BlockGraph.HeadHeight + BlockGraph.ToolbarHeight + Dial + 4;
        Pen ring = FaceRing, arc = FaceArc;
        for (int i = 0; i < face.Count; i++)
        {
            Point c = new(left + (i * Step), y);
            if (StudioMaterials.On)
            {
                StudioMaterials.Knob(dc, c, Dial, face[i].Part, 0, colour, marks: false);
            }
            else
            {
                dc.DrawEllipse(FaceFill, ring, c, Dial, Dial);
                double angle = (-225 + (270 * face[i].Part)) * Math.PI / 180;
                dc.DrawLine(arc, c, new Point(c.X + (Math.Cos(angle) * (Dial - 2)), c.Y + (Math.Sin(angle) * (Dial - 2))));
            }

            FormattedText value = Text(face[i].Value, 11, Step - 2, dpi);   // the cached text: a card is drawn at every frame
            DrawText(dc, value, new Point(c.X - (value.WidthIncludingTrailingWhitespace / 2), c.Y + Dial + 1));
        }
    }

    private static readonly Brush FaceFill = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x2D, 0x2D, 0x30)));
    private static readonly Pen FaceRing = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x55, 0x55, 0x5C)), 1));
    private static readonly Pen FaceArc = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x5F, 0xB3, 0xFF)), 1.6));

    // the footer of a block that sounds: a play button and a well with its waveform
    private void DrawFooter(DrawingContext dc, GraphNode node, Point p, double w)
    {
        Rect play = PlayRect(node, p);
        bool metal = StudioMaterials.On, sounds = node.Name == soloBlock;
        if (metal && sounds) StudioMaterials.Key(dc, play, StudioMaterials.Green);
        else DrawCardButton(dc, play, hoverButton2 == (node.Name, "play"), 5);
        double cx = play.X + (play.Width / 2) + 1, cy = play.Y + (play.Height / 2);
        if (sounds) dc.DrawRectangle(metal ? StudioMaterials.DarkInkBrush : PlayGlyph, null, new Rect(cx - 6, cy - 5, 10, 10));   // it plays on its own: the button stops it
        else
        {
            dc.PushTransform(new TranslateTransform(cx, cy));
            dc.DrawGeometry(PlayGlyph, null, PlayTriangle);
            dc.Pop();
        }
        Rect well = WellRect(node, p);
        if (metal) StudioMaterials.Display(dc, well);
        else dc.DrawRoundedRectangle(WellFill, WellPen, well, 5, 5);
        DrawWave(dc, node.Name, new Rect(well.X + 2, well.Y + 1, well.Width - 4, well.Height - 2));
    }

    // the places of the buttons of a card (board coordinates)
    private static readonly Brush BuildBarBrush = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x7E, 0xD5, 0x6F)));   // --ok of the web
    private static readonly Pen BuildGlowPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Argb(0x70, 0x7E, 0xD5, 0x6F)), 5));
    private static readonly Pen FailedPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0xF0, 0x65, 0x4D)), 2));   // --bad of the web
    private static readonly Brush LedWaiting = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xF0, 0xC8, 0x69)));
    private static readonly Brush LedCached = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x5F, 0xB3, 0xFF)));
    private static readonly Brush LedFailed = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xF0, 0x65, 0x4D)));

    // the light of a card: green while its part plays or it is built, amber waiting, blue from the cache, red failed, grey otherwise
    private static Brush LedOf(CardBuildState? state) => state?.Kind switch
    {
        CardBuildKind.Running or CardBuildKind.Done => LedOn,
        CardBuildKind.Waiting => LedWaiting,
        CardBuildKind.Cached => LedCached,
        CardBuildKind.Failed or CardBuildKind.Blocked => LedFailed,
        _ => LedOff,
    };

    // made when a colour is first seen; the UI thread only
    private readonly Dictionary<string, (Brush? Fill, Pen? Frame)> tintsSeen = new(StringComparer.Ordinal);

    private (Brush? Fill, Pen? Frame) TintOf(string tint)
    {
        if (tintsSeen.TryGetValue(tint, out (Brush? Fill, Pen? Frame) seen)) return seen;
        return tintsSeen[tint] = BlockTints.ColourOf(tint) is { } c
            ? (Frozen(new SolidColorBrush(c)), Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0xA6, c.R, c.G, c.B)), 1.5)))
            : (null, null);
    }

    private Brush? TintBrush(string tint) => TintOf(tint).Fill;

    private Pen? TintPen(string tint) => TintOf(tint).Frame;

    internal static Rect PowerRect(Point p) => new(p.X + BlockGraph.NodeWidth - 25, p.Y + 6, 18, 18);

    private static Rect SourceRect(Point p) => new(p.X + BlockGraph.NodeWidth - 40, p.Y + BlockGraph.HeadHeight + 4, 32, BlockGraph.ToolbarHeight - 8);

    // the avatar button of a Delay Llama or a cat card: left of the source button
    private static Rect AvatarRect(Point p) => new(p.X + BlockGraph.NodeWidth - 76, p.Y + BlockGraph.HeadHeight + 4, 32, BlockGraph.ToolbarHeight - 8);

    /// <summary>Whether a block of this type has an avatar the card can call out (the Delay Llama and the cat).</summary>
    public static bool HasAvatar(string type) => type is "delay-llama" or "miauw";

    /// <summary>Gets or sets whether the avatar of a block is out (the button shows it pressed), or null.</summary>
    public Func<string, bool>? AvatarOut { get; set; }

    /// <summary>The person presses the avatar button of a card (the llama or the cat comes out or goes back).</summary>
    public event Action<string>? BlockAvatarRequested;

    // the waveform well of the footer of a card (board coordinates)
    private static Rect WellRect(GraphNode node, Point p)
    {
        if (ChoiceOf(node) is var choice && choice != Ample.Storage.Projects.ProjectBlockWaves.Row) return BlockWaves.Area(choice, new Rect(p.X, p.Y, BlockGraph.NodeWidth, node.Height));
        Rect play = PlayRect(node, p);
        return new Rect(play.Right + 8, play.Y, (p.X + BlockGraph.NodeWidth - 10) - (play.Right + 8), play.Height);
    }

    /// <summary>Gets the waveform well of a card in board coordinates (where the play position of a block that plays on its own is drawn), or null.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The well, or null when the block has no footer or is not on the board.</returns>
    public Rect? WaveWellRect(string block) =>
        derived.ByName.TryGetValue(block, out GraphNode? node) && node.HasAudio ? WellRect(node, Where(node)) : null;

    private string? soloBlock;

    /// <summary>Tells the board which block plays on its own (its play button shows stop), or null.</summary>
    /// <param name="block">The block, or null.</param>
    public void SetSoloBlock(string? block)
    {
        if (soloBlock == block) return;
        soloBlock = block;
        InvalidateVisual();
    }

    /// <summary>The person clicks or drags in the waveform of a card: the block plays on its own from that part (0 to 1).</summary>
    public event Action<GraphNode, double>? BlockScrubbed;

    private string? scrubbing;

    private (GraphNode Node, double Part)? WaveAt(Point screen)
    {
        if (zoom < 0.3) return null;
        Point b = ToBoard(screen);
        for (int n = graph.Nodes.Count - 1; n >= 0; n--)
        {
            GraphNode node = graph.Nodes[n];
            Point p = Where(node);
            if (!new Rect(p.X, p.Y, BlockGraph.NodeWidth, node.Height).Contains(b)) continue;
            if (!node.HasAudio) return null;
            Rect well = WellRect(node, p);
            return well.Contains(b) ? (node, Math.Clamp((b.X - well.X) / well.Width, 0, 1)) : null;
        }

        return null;
    }

    internal static Rect PlayRect(GraphNode node, Point p) => BlockWaves.InRow
        ? new(p.X + 10, p.Y + node.Height - BlockGraph.FooterHeight + 6, 30, BlockGraph.FooterHeight - 12)
        : new(p.X + 6, p.Y + 6, 19, 18);

    private (string Block, string Button)? hoverButton2;

    /// <summary>
    /// The button of a card under a screen point: "power" (switch the block on or off), "source" (open its text), "avatar" (the llama or the cat comes out or goes
    /// back) or "play" (play from its part).
    /// </summary>
    private (GraphNode Node, string Button)? CardButtonAt(Point screen)
    {
        if (zoom < 0.3) return null;
        Point b = ToBoard(screen);
        for (int n = graph.Nodes.Count - 1; n >= 0; n--)   // the block drawn last is on top
        {
            GraphNode node = graph.Nodes[n];
            Point p = Where(node);
            if (!new Rect(p.X, p.Y, BlockGraph.NodeWidth, node.Height).Contains(b)) continue;
            if (node.IsGroupPart)
            {
                if (node.Type != BlockGraph.GroupCardType) return null;
                if (PowerRect(p).Contains(b)) return (node, "contents");   // the arrow that shows or hides the contents
                if (PortsRect(p).Contains(b)) return (node, "ports");   // the button that collapses or shows the ports
                return SourceRect(p).Contains(b) ? (node, "open") : null;
            }

            if (PowerRect(p).Contains(b)) return (node, "power");
            if (SourceRect(p).Contains(b)) return (node, "source");
            if (HasAvatar(node.Type) && AvatarRect(p).Contains(b)) return (node, "avatar");
            if (node.HasAudio && PlayRect(node, p).Contains(b)) return (node, "play");
            if (buildStates.GetValueOrDefault(node.Name)?.Kind is CardBuildKind.Failed or CardBuildKind.Blocked
                && (node.HasAudio && !BlockWaves.InRow ? FailedRect(node, p) : LedRect(p)).Contains(b)) return (node, "led");
            return null;
        }

        return null;
    }

    /// <summary>The person switches a block on or off with the power ring of its card (the block and whether it is to be on).</summary>
    public event Action<string, bool>? BlockEnableRequested;

    /// <summary>The person presses the play button of a card: the song plays from the first bar of the block.</summary>
    public event Action<GraphNode>? BlockPlayRequested;

    /// <summary>The person clicks the red light of a failed card (BL4): the Build Log shows the failed line of that block.</summary>
    public event Action<GraphNode>? BlockFailureRequested;

    // the light of a card, a little bigger than it is drawn so it can be hit
    internal static Rect LedRect(Point p) => new(p.X + 6, p.Y + (BlockGraph.HeadHeight / 2) - 8, 16, 16);

    private static void DrawPort(DrawingContext dc, Point c, string type, bool used, bool hot, bool accept)
    {
        Ink ink = InkOf(type);
        double r = hot ? PortRadius + 2.5 : accept ? PortRadius + 1 : PortRadius;
        if (hot || accept) dc.DrawEllipse(null, ink.Halo, c, r + 2.5, r + 2.5);
        dc.DrawEllipse(used || hot ? ink.Fill : PortHole, ink.Ring, c, r, r);
    }

    private void DrawPortTip(DrawingContext dc, Point at, string port, string type, bool output, double dpi)
    {
        FormattedText name = Text(port, TipStyle, 220, dpi);
        FormattedText? kind = type.Length > 0 ? Text(type, TipMutedStyle, 120, dpi) : null;
        double width = name.WidthIncludingTrailingWhitespace + (kind is null ? 0 : 8 + kind.WidthIncludingTrailingWhitespace) + 20;
        double height = Math.Max(name.Height, kind?.Height ?? 0) + 6;
        double x = output ? at.X + (12 * Math.Max(1, zoom)) : at.X - (12 * Math.Max(1, zoom)) - width;
        x = Math.Clamp(x, 2, Math.Max(2, ActualWidth - width - 2));
        double y = Math.Clamp(at.Y - (height / 2), 2, Math.Max(2, ActualHeight - height - 2));
        Ink ink = InkOf(type);
        dc.DrawRoundedRectangle(ShadowNear, null, new Rect(x + 1, y + 2, width, height), 4, 4);
        dc.DrawRoundedRectangle(TipFill, OverlayPen, new Rect(x, y, width, height), 4, 4);
        dc.DrawEllipse(ink.Fill, null, new Point(x + 9, y + (height / 2)), 3.5, 3.5);
        DrawText(dc, name, new Point(x + 16, y + 3));
        if (kind is not null) DrawText(dc, kind, new Point(x + 16 + name.WidthIncludingTrailingWhitespace + 8, y + 3));
    }

    /// <summary>The hint of the "!" badge (screen coordinates of the badge centre): a small amber-marked box under the badge.</summary>
    private void DrawBadgeHint(DrawingContext dc, Rect card, BlockBadge said, double dpi)
    {
        FormattedText text = HintText(said.Text, dpi);
        Rect place = HintPlace(card, new Size(text.WidthIncludingTrailingWhitespace + 24, text.Height + 6), new Size(ActualWidth, ActualHeight));
        (double x, double y, double width, double height) = (place.X, place.Y, place.Width, place.Height);
        dc.DrawRoundedRectangle(ShadowNear, null, new Rect(x + 1, y + 2, width, height), 4, 4);
        dc.DrawRoundedRectangle(TipFill, OverlayPen, new Rect(x, y, width, height), 4, 4);
        dc.DrawEllipse(BadgeFillOf(said.Severity), null, new Point(x + 9, y + 3 + (hintLine / 2)), 3.5, 3.5);   // beside the first line
        dc.DrawText(text, new Point(x + 16, y + 3));
    }

    /// <summary>
    /// Where the hint of a card's badge goes (view coordinates): beside the card, never over it. Right of the card when it fits in the view, else left of it,
    /// else below it, else above it; beside the card it starts at the card's top and is moved up or down to stay in the view. When none fits it goes below
    /// the card, past the bottom of the view if it must, but never over the card.
    /// </summary>
    /// <param name="card">The card, in view coordinates.</param>
    /// <param name="hint">The size of the hint.</param>
    /// <param name="view">The size of the view.</param>
    /// <returns>The hint's box.</returns>
    internal static Rect HintPlace(Rect card, Size hint, Size view)
    {
        const double Gap = 8, Edge = 2;
        double top = Math.Clamp(card.Top, Edge, Math.Max(Edge, view.Height - hint.Height - Edge));
        double left = Math.Clamp(card.Left, Edge, Math.Max(Edge, view.Width - hint.Width - Edge));
        if (card.Right + Gap + hint.Width <= view.Width - Edge) return new Rect(card.Right + Gap, top, hint.Width, hint.Height);
        if (card.Left - Gap - hint.Width >= Edge) return new Rect(card.Left - Gap - hint.Width, top, hint.Width, hint.Height);
        if (card.Bottom + Gap + hint.Height <= view.Height - Edge) return new Rect(left, card.Bottom + Gap, hint.Width, hint.Height);
        if (card.Top - Gap - hint.Height >= Edge) return new Rect(left, card.Top - Gap - hint.Height, hint.Width, hint.Height);
        return new Rect(left, card.Bottom + Gap, hint.Width, hint.Height);
    }

    // the badge at the right end of a card's header: the count of errors (red) or warnings (amber), "9+" as a pill, or a blue "i"
    private void DrawBadge(DrawingContext dc, GraphNode node, BlockBadge problems, double dpi)
    {
        Point badge = BadgeCentre(node);
        if (node.Name == hoverBadge) dc.DrawEllipse(null, BadgeHalo, badge, BadgeRadius + 2, BadgeRadius + 2);
        string markText = BlockBadges.Mark(problems);
        if (markText.Length > 1)
        {
            // "9+": a pill as tall as the dot, wide enough for two characters
            Rect pill = new(badge.X - BadgeRadius - 3, badge.Y - BadgeRadius, (BadgeRadius * 2) + 6, BadgeRadius * 2);
            dc.DrawRoundedRectangle(BadgeFillOf(problems.Severity), null, pill, BadgeRadius, BadgeRadius);
        }
        else
        {
            dc.DrawEllipse(BadgeFillOf(problems.Severity), null, badge, BadgeRadius, BadgeRadius);
        }

        if (zoom >= 0.3)
        {
            int style = problems.Severity == Ample.Language.Severity.Warning ? BadgeStyle : InfoBadgeStyle;   // dark on amber, light on red and blue
            FormattedText mark = Text(markText, style, 24, dpi);
            DrawText(dc, mark, new Point(badge.X - (mark.WidthIncludingTrailingWhitespace / 2), badge.Y - (mark.Height / 2)));
        }
    }

    // the hint of the hovered badge: one line per message (at most 12, then an ellipsis), made again only when the hint or the dpi changes
    private (string Text, double Dpi, FormattedText Formatted)? hint;
    private double hintLine;

    private FormattedText HintText(string text, double dpi)
    {
        if (hint is { } h && h.Dpi == dpi && ReferenceEquals(h.Text, text)) return h.Formatted;
        (Typeface face, double size, Brush brush) = Styles[TipStyle];
        FormattedText formatted = new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, dpi)
        {
            MaxTextWidth = 560,
            Trimming = TextTrimming.CharacterEllipsis,
            MaxLineCount = 12,
        };
        hintLine = new FormattedText("Ag", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, dpi).Height;
        hint = (text, dpi, formatted);
        return formatted;
    }

    /// <summary>Hovers the badge of a card, so its hint is drawn (picture mode only).</summary>
    public void HoverBadgeForPicture()
    {
        // the first group card with an error, else the first card with an error, else the first with any badge
        hoverBadge = graph.Nodes.Where(n => n.Type == BlockGraph.GroupCardType).Select(n => n.Name).FirstOrDefault(n => graph.Badges.GetValueOrDefault(n)?.Errors > 0)
            ?? graph.Nodes.Select(n => n.Name).FirstOrDefault(n => graph.Badges.GetValueOrDefault(n)?.Errors > 0)
            ?? graph.Nodes.Select(n => n.Name).FirstOrDefault(n => graph.Badges.ContainsKey(n));
        InvalidateVisual();
    }

    // the badge of a block that is not heard (a graph made without a song has none: information with the plain hint)
    private BlockBadge Badge(string block) => graph.Badges.GetValueOrDefault(block) ?? new BlockBadge(Ample.Language.Severity.Info, BlockBadges.NotHeard);

    private static Brush BadgeFillOf(Ample.Language.Severity severity) => severity switch
    {
        Ample.Language.Severity.Error => BadgeErrorFill,
        Ample.Language.Severity.Warning => BadgeFill,
        _ => BadgeInfoFill,
    };

    private static readonly Pen IconOn = IconPen(TextBrush), IconOff = IconPen(Muted);

    private static Pen IconPen(Brush ink) => Frozen(new Pen(ink, 1.3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round });

    private void DrawZoomButtons(DrawingContext dc, double dpi)
    {
        (Rect Box, string Act)[] buttons = ZoomButtons();
        if (buttons.Length == 0) return;
        Rect all = Rect.Union(buttons[0].Box, buttons[^1].Box);
        dc.DrawRoundedRectangle(ShadowNear, null, new Rect(all.X + 1, all.Y + 2, all.Width, all.Height), 4, 4);
        dc.DrawRoundedRectangle(OverlayFill, OverlayPen, all, 4, 4);
        for (int i = 0; i < buttons.Length; i++)
        {
            (Rect box, string act) = buttons[i];
            bool? on = act switch { "map" => ShowMiniMap, "lights" => LightsOn, "waves" => ShowWaveforms, _ => null };   // null: a button that is no switch
            Rect face = new(box.X + 1, box.Y + 1, box.Width - 2, box.Height - 2);
            if (i == hoverButton) dc.DrawRectangle(OverlayHover, null, face);
            if (on == true)
            {
                // over the hover: a switch that is on looks different from one that is off also while the mouse is on it
                dc.DrawRectangle(OverlayOn, null, face);
                dc.DrawRectangle(OverlayOnLine, null, new Rect(face.X, face.Bottom - 2, face.Width, 2));
            }

            if (i > 0) dc.DrawRectangle(HeadLine, null, new Rect(box.X, box.Y + 4, 1, box.Height - 8));
            if (BoardIcons.Of(act) is { } icon)
            {
                dc.PushTransform(new TranslateTransform(box.X + ((box.Width - BoardIcons.Size) / 2), box.Y + ((box.Height - BoardIcons.Size) / 2)));
                dc.DrawGeometry(null, on == false ? IconOff : IconOn, icon);
                dc.Pop();
                continue;
            }

            string label = act switch
            {
                "-" or "+" => act,
                _ => (zoom * 100).ToString("0", CultureInfo.InvariantCulture) + "%",
            };
            FormattedText text = Text(label, on == false ? TipMutedStyle : TipStyle, box.Width, dpi);
            DrawText(dc, text, new Point(box.X + ((box.Width - text.WidthIncludingTrailingWhitespace) / 2), box.Y + ((box.Height - text.Height) / 2)));
        }
    }

    private (Rect Box, string Act)[] ZoomButtons() => ZoomBar(ActualWidth, ActualHeight);

    /// <summary>The buttons of the zoom bar at the lower right of a board of this size, in the order of the web, with the waveforms after the lights.</summary>
    internal static (Rect Box, string Act)[] ZoomBar(double width, double height)
    {
        if (width < 200 || height < 80) return [];
        double[] widths = [28, 52, 28, 32, 32, 32, 32];
        string[] acts = ["-", "100", "+", "map", "lights", "waves", "fit"];
        double h = 24, y = height - 12 - h, x = width - 12 - widths.Sum();
        (Rect, string)[] result = new (Rect, string)[widths.Length];
        for (int i = 0; i < widths.Length; i++)
        {
            result[i] = (new Rect(x, y, widths[i], h), acts[i]);
            x += widths[i];
        }

        return result;
    }

    /// <summary>Raised when several blocks or cards were dragged together: the new place of each (one change for the song, so one Undo).</summary>
    public event Action<IReadOnlyList<(string Name, double X, double Y)>>? BlocksMoved;

    private bool miniDragging;
    private MiniFrame? miniFrame;
    private IReadOnlyList<string> crumbs = [];
    private readonly List<Rect> crumbBoxes = [];
    private static readonly Brush MiniBack = Frozen(new SolidColorBrush(StudioTheme.Argb(0xF4, 0x1B, 0x1B, 0x1C)));
    private static readonly Pen MiniEdge = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x3F, 0x3F, 0x46)), 1));
    private static readonly Brush MiniCard = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x6B, 0x6B, 0x70)));
    private static readonly Brush MiniChosen = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x4C, 0x9B, 0xFF)));
    private static readonly Pen MiniLink = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x55, 0x55, 0x5A)), 1));
    private static readonly Pen MiniView = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0xE0, 0xE0, 0xE0)), 1.5));
    private static readonly Brush CrumbBack = Frozen(new SolidColorBrush(StudioTheme.Argb(0xD8, 0x25, 0x25, 0x26)));

    /// <summary>Gets or sets whether the boards show their minimap (the Map button of the zoom bar and the setting "Minimap on the board").</summary>
    public static bool MiniMapOn { get; set; } = true;

    /// <summary>Raised when the person switches the minimap with the Map button (so the setting is kept).</summary>
    public static event Action<bool>? MiniMapSwitched;

    /// <summary>Gets or sets whether the play lights are on (the Lights button of the zoom bar and the setting "Play lights").</summary>
    public static bool LightsOn { get; set; } = true;

    /// <summary>Raised when the person switches the play lights with the Lights button (so the setting is kept).</summary>
    public static event Action<bool>? LightsSwitched;

    /// <summary>Raised when the person switches the waveforms with the button of the zoom bar (so the setting is kept).</summary>
    public static event Action<bool>? WavesSwitched;

    /// <summary>Gets or sets whether the minimap shows at the lower right of the board, above the zoom bar (as on the web).</summary>
    public bool ShowMiniMap
    {
        get => MiniMapOn;
        set
        {
            MiniMapOn = value;
            InvalidateVisual();
        }
    }

    /// <summary>Raised when the person clicks a breadcrumb that is not the last one: its index (0 is the song).</summary>
    public event Action<int>? CrumbClicked;

    /// <summary>Sets the breadcrumb: the song first, then each level the board went into (a group); one redraw.</summary>
    /// <param name="path">The names, the song first.</param>
    public void SetCrumbs(IReadOnlyList<string> path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (crumbs.SequenceEqual(path)) return;
        crumbs = [.. path];
        InvalidateVisual();
    }

    /// <summary>Gets the breadcrumb as it shows (for a test).</summary>
    public IReadOnlyList<string> Crumbs => crumbs;

    /// <summary>Gets whether the map is drawn now.</summary>
    internal bool MapSeen => MiniRect() is not null;

    private bool AllInView()
    {
        Rect view = MiniMap.Visible(panX, panY, zoom, ActualWidth, ActualHeight);
        return graph.Nodes.All(n => view.Contains(new Rect(Where(n), new Size(BlockGraph.NodeWidth, n.Height))));
    }

    // the minimap box: lower right, right above the zoom bar and as wide as it (as on the web)
    private Rect? MiniRect()
    {
        if (!ShowMiniMap || graph.Nodes.Count == 0 || ActualWidth <= 260 || ActualHeight <= 200 || ZoomButtons() is not { Length: > 0 } bar) return null;
        if (StudioMaterials.On && AllInView()) return null;   // it would only cover blocks
        Rect all = Rect.Union(bar[0].Box, bar[^1].Box);
        return new Rect(all.Right - Math.Max(180, all.Width), all.Top - 8 - 120, Math.Max(180, all.Width), 120);
    }

    private void DrawMiniMap(DrawingContext dc)
    {
        miniFrame = null;
        if (MiniRect() is not { } box) return;
        Dictionary<string, GraphNode> byName = derived.ByName;
        miniFrame = MiniMap.Fit(graph.Nodes.Select(n => new Rect(Where(n), new Size(BlockGraph.NodeWidth, n.Height))), box.Width, box.Height);
        if (miniFrame is not { } f) return;
        dc.DrawRoundedRectangle(MiniBack, MiniEdge, box, 4, 4);
        dc.PushClip(new RectangleGeometry(box));
        dc.PushTransform(new TranslateTransform(box.X, box.Y));
        foreach (GraphLink link in graph.Links)
        {
            if (!byName.TryGetValue(link.From, out GraphNode? a) || !byName.TryGetValue(link.To, out GraphNode? b)) continue;
            Point pa = Where(a), pb = Where(b);
            Rect from = f.ToMini(new Rect(pa.X + BlockGraph.NodeWidth, pa.Y + 30, 0, 0)), to = f.ToMini(new Rect(pb.X, pb.Y + 30, 0, 0));
            dc.DrawLine(MiniLink, from.TopLeft, to.TopLeft);
        }

        foreach (GraphNode n in graph.Nodes)
        {
            Brush card = StudioMaterials.On && HeadColour(n) is { } own ? StudioMaterials.Solid(own) : MiniCard;
            dc.DrawRectangle(selected.Contains(n.Name) ? MiniChosen : card, null, f.ToMini(new Rect(Where(n), new Size(BlockGraph.NodeWidth, n.Height))));
        }

        dc.DrawRectangle(null, MiniView, f.ToMini(MiniMap.Visible(panX, panY, zoom, ActualWidth, ActualHeight)));
        dc.Pop();
        dc.Pop();
    }

    // a press or drag on the minimap: the view centres on the board point under the mouse
    private void CentreFromMini(Point screen)
    {
        if (MiniRect() is not { } box || miniFrame is not { } f) return;
        Point inside = new(Math.Clamp(screen.X, box.Left, box.Right) - box.X, Math.Clamp(screen.Y, box.Top, box.Bottom) - box.Y);
        (panX, panY) = MiniMap.CentreOn(f.ToBoard(inside), zoom, ActualWidth, ActualHeight);
        InvalidateVisual();
    }

    // the breadcrumb in the upper-left corner: the song, then each level, with › between; the last one is where the board is
    private void DrawCrumbs(DrawingContext dc, double dpi)
    {
        crumbBoxes.Clear();
        if (crumbs.Count == 0 || (StudioMaterials.On && crumbs.Count == 1)) return;   // the bar of the window has the name of the song; the names come back inside a group
        double x = 10;
        for (int i = 0; i < crumbs.Count; i++)
        {
            if (i > 0)
            {
                FormattedText sep = Text("›", TypeStyle, 20, dpi);
                DrawText(dc, sep, new Point(x, 12));
                x += sep.WidthIncludingTrailingWhitespace + 4;
            }

            // a crumb has 330 wide (half more than it had); a longer name is drawn smaller so it shows whole, down to 60 %, and only then ends in "…"
            int style = i == crumbs.Count - 1 ? TitleStyle : TypeStyle;
            FormattedText full = Text(crumbs[i], style, 4000, dpi);
            double scale = CrumbScale(full.WidthIncludingTrailingWhitespace);
            FormattedText name = full.WidthIncludingTrailingWhitespace * scale <= CrumbRoom + 0.5 ? full : Text(crumbs[i], style, CrumbRoom / MinCrumbScale, dpi);
            Rect pill = new(x, 8, (name.WidthIncludingTrailingWhitespace * scale) + 14, 22);
            dc.DrawRoundedRectangle(CrumbBack, MiniEdge, pill, 4, 4);
            if (scale < 1) dc.PushTransform(new ScaleTransform(scale, scale, x + 7, 8 + 11));
            DrawText(dc, name, new Point(x + 7, 8 + ((22 - name.Height) / 2)));
            if (scale < 1) dc.Pop();
            crumbBoxes.Add(pill);
            x = pill.Right + 4;
        }
    }

    // the room of one crumb (the song title and each level), and how small a long name may be drawn before it is cut with "…"
    internal const double CrumbRoom = 330, MinCrumbScale = 0.6;

    /// <summary>How much smaller a crumb of this natural width is drawn: 1 when it fits, else just small enough to fit, never below <see cref="MinCrumbScale"/>.</summary>
    internal static double CrumbScale(double naturalWidth) => Math.Clamp(CrumbRoom / Math.Max(1, naturalWidth), MinCrumbScale, 1);

    private int CrumbAt(Point screen) => crumbBoxes.FindIndex(r => r.Contains(screen));

    /// <summary>The tooltip of a button of the zoom bar.</summary>
    internal static string ZoomTip(string act) => act switch
    {
        "-" => "Zoom out",
        "+" => "Zoom in",
        "fit" => "Fit the board (F)",
        "map" => "Mini map",
        "lights" => "Play lights",
        "waves" => KeyMap.KeysOf(KeyMap.OwnKeys(), "view-waveforms") is { Length: > 0 } keys ? $"Waveforms ({keys})" : "Waveforms",
        _ => "Zoom to 100%",
    };

    private ToolTip? zoomTip;
    private DispatcherTimer? zoomTipDelay;
    private int zoomTipButton = -1;

    /// <summary>Gets how large the board is drawn (1 is 100 %).</summary>
    internal double Zoom => zoom;

    /// <summary>Gets the tooltip of the zoom bar while it is open (for a test).</summary>
    internal ToolTip? OpenZoomTip => zoomTip is { IsOpen: true } open ? open : null;

    // the bar is drawn, so no element carries a tooltip: the hover on a button opens one after the hover time, placed by the shared rule
    // (TipPlacement: never over the button; the bar is at the bottom, so it goes above), and a move off the button closes it
    private void ShowZoomTip(int button)
    {
        zoomTipButton = button;
        zoomTipDelay?.Stop();
        if (zoomTip is { IsOpen: true }) zoomTip.IsOpen = false;
        if (button < 0) return;
        if (zoomTipDelay is null)
        {
            zoomTipDelay = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromMilliseconds(ToolTipService.GetInitialShowDelay(this)) };
            zoomTipDelay.Tick += (_, _) => OpenZoomTipNow();
        }

        zoomTipDelay.Start();
    }

    private void OpenZoomTipNow()
    {
        zoomTipDelay?.Stop();
        (Rect Box, string Act)[] buttons = ZoomButtons();
        if (zoomTipButton < 0 || zoomTipButton >= buttons.Length || PresentationSource.FromVisual(this) is null) return;
        (Rect box, string act) = buttons[zoomTipButton];
        zoomTip ??= new ToolTip { Placement = PlacementMode.Relative, PlacementTarget = this };
        zoomTip.Content = ZoomTip(act);
        zoomTip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Size want = zoomTip.DesiredSize;   // before its first opening a tip may not measure: a safe size keeps it off the button
        if (want.Height < 1) want = new Size(Math.Max(want.Width, 7 * ZoomTip(act).Length + 16), 26);
        TipBox token = new(box.Left, box.Top, box.Right, box.Bottom);
        TipPlace place = TipCallers.ZoomBar(want.Width, want.Height, box.Top, box.Bottom, token, new TipBox(0, 0, ActualWidth, ActualHeight));
        zoomTip.HorizontalOffset = place.Left;
        zoomTip.VerticalOffset = place.Top;
        zoomTip.IsOpen = true;
    }

    private int ZoomButtonAt(Point screen)
    {
        (Rect Box, string Act)[] buttons = ZoomButtons();
        for (int i = 0; i < buttons.Length; i++) if (buttons[i].Box.Contains(screen)) return i;
        return -1;
    }

    private void RunZoomButton(int index)
    {
        (Rect Box, string Act)[] buttons = ZoomButtons();
        if (index < 0 || index >= buttons.Length) return;
        RunZoomAct(buttons[index].Act);
    }

    /// <summary>Runs a button of the zoom bar by its act.</summary>
    internal void RunZoomAct(string act)
    {
        Point centre = new(ActualWidth / 2, ActualHeight / 2);
        switch (act)
        {
            case "-": ZoomTo(zoom / 1.25, centre); break;
            case "+": ZoomTo(zoom * 1.25, centre); break;
            case "fit": Fit(); break;
            case "map":
                ShowMiniMap = !ShowMiniMap;
                MiniMapSwitched?.Invoke(ShowMiniMap);
                break;
            case "lights":
                LightsOn = !LightsOn;
                InvalidateVisual();
                LightsSwitched?.Invoke(LightsOn);
                break;
            case "waves":
                ShowWaveforms = !ShowWaveforms;
                InvalidateVisual();
                WavesSwitched?.Invoke(ShowWaveforms);
                break;
            default: ZoomTo(1, centre); break;
        }
    }

    /// <summary>Shows the board at a zoom with its first blocks at the top left (for a picture).</summary>
    /// <param name="next">The zoom.</param>
    public void ShowAtZoom(double next)
    {
        if (graph.Nodes.Count == 0) return;
        zoom = Math.Clamp(next, 0.2, 3);
        panX = 20 - (graph.Nodes.Min(n => Where(n).X) * zoom);
        panY = 20 - (graph.Nodes.Min(n => Where(n).Y) * zoom);
        InvalidateVisual();
    }

    private void ZoomTo(double next, Point at)
    {
        next = Math.Clamp(next, ZoomLimits.Min, ZoomLimits.Max);
        panX = at.X - ((at.X - panX) * next / zoom);
        panY = at.Y - ((at.Y - panY) * next / zoom);
        zoom = next;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ZoomTo(zoom * Math.Exp(e.Delta * 0.0015), e.GetPosition(this));
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        Focus();
        keyboardUsed = false;   // a click hides the focus ring until the next key
        hoverBadge = null;   // the hint does not follow a drag
        Point at = e.GetPosition(this);
        ModifierKeys mods = Keyboard.Modifiers;
        bool ctrl = (mods & ModifierKeys.Control) != 0, shift = (mods & ModifierKeys.Shift) != 0;

        if (e.ChangedButton == MouseButton.Left && CrumbAt(at) is var crumb and >= 0)
        {
            if (crumb < crumbs.Count - 1) CrumbClicked?.Invoke(crumb);   // the last crumb is where the board is
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Left && MiniRect() is { } miniBox && miniBox.Contains(at) && miniFrame is not null)
        {
            miniDragging = true;   // a press on the minimap centres the view there, a drag follows
            CaptureMouse();
            CentreFromMini(at);
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Left && ZoomButtonAt(at) is var button and >= 0)
        {
            RunZoomButton(button);
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Left && (BlockWaves.InRow ? WaveAt(at) : CardButtonAt(at) is null ? PlayLineAt(at) : null) is { } wave)
        {
            ChooseBlock(wave.Node.Name);
            scrubbing = wave.Node.Name;   // a drag in the waveform keeps scrubbing
            CaptureMouse();
            BlockScrubbed?.Invoke(wave.Node, wave.Part);
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Left && e.ClickCount == 1 && DialAt(at) is { } dial)
        {
            if (KnobLearn.Picking)
            {
                KnobLearn.Learn(new LearnTarget(dial.Node.Name, dial.Item.Property));
                e.Handled = true;
                return;
            }

            ChooseBlock(dial.Node.Name);
            dialTurn = (dial.Node.Name, dial.Index, at.Y, dial.Item.Part, dial.Item.Part);
            dialItem = dial.Item;
            dialHeard.Begin(dial.Item.Value);
            CaptureMouse();
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Left && CardButtonAt(at) is { } pressed)
        {
            ChooseBlock(pressed.Node.Name);
            if (pressed.Button == "power") BlockEnableRequested?.Invoke(pressed.Node.Name, !pressed.Node.Enabled);
            else if (pressed.Button == "source") SourceRequested?.Invoke(pressed.Node);
            else if (pressed.Button == "open") BlockOpened?.Invoke(pressed.Node);
            else if (pressed.Button == "contents") GroupExpandRequested?.Invoke(pressed.Node.Name, !pressed.Node.Expanded);
            else if (pressed.Button == "ports") GroupPortsRequested?.Invoke(pressed.Node.Name, !pressed.Node.PortsCollapsed);
            else if (pressed.Button == "avatar") BlockAvatarRequested?.Invoke(pressed.Node.Name);
            else if (pressed.Button == "led") BlockFailureRequested?.Invoke(pressed.Node);
            else BlockPlayRequested?.Invoke(pressed.Node);
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Left && PortHit(at, outputs: true, inputs: true) is { } shut && !TakesNewLinks(shut.Block))
        {
            e.Handled = true;   // the point of collapsed ports: no new link starts here (its hover text says so)
            return;
        }

        if (e.ChangedButton == MouseButton.Left && OutputHit(at) is { } output)
        {
            linking = (output.Block, output.Port, at);
            linkFromInput = false;
            CaptureMouse();
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        // a link can be drawn from either end: dragging from an input port to an output port makes the same link
        if (e.ChangedButton == MouseButton.Left && InputHit(at) is { } inputPort)
        {
            linking = (inputPort.Block, inputPort.Port, at);
            linkFromInput = true;
            CaptureMouse();
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Middle)
        {
            panFrom = at;
        }
        else if (e.ChangedButton == MouseButton.Right)
        {
            rightDown = at;
            panFrom = at;
        }
        else if (e.ChangedButton == MouseButton.Left && HitTest(at) is { } hit)
        {
            if (e.ClickCount == 2)
            {
                BlockOpened?.Invoke(hit);
                e.Handled = true;
                return;
            }

            SelectedLink = null;
            if (ctrl && selected.Contains(hit.Name))
            {
                selected.Remove(hit.Name);   // Ctrl+click toggles off, no drag
                if (SelectedBlock == hit.Name) Select(selected.FirstOrDefault());
                InvalidateVisual();
                e.Handled = true;
                return;
            }

            if (!ctrl && !shift && !selected.Contains(hit.Name)) selected.Clear();
            selected.Add(hit.Name);
            if (SelectedBlock == hit.Name) ChosenAgain?.Invoke(hit.Name);
            else Select(hit.Name);
            Dictionary<string, Point> starts = new(StringComparer.Ordinal);
            foreach (GraphNode node in graph.Nodes.Where(n => selected.Contains(n.Name) && !pins.Contains(n.Name))) starts[node.Name] = Where(node);   // a pinned block stays
            dragging = new DragState(ToBoard(at), at, hit.Name, starts) { Additive = ctrl || shift };
        }
        else if (e.ChangedButton == MouseButton.Left && LinkHit(at) is { } link)
        {
            selected.Clear();
            Select(null);
            SelectedLink = link;
        }
        else if (e.ChangedButton == MouseButton.Left)
        {
            SelectedLink = null;
            bool add = ctrl || shift;
            if (!add)
            {
                selected.Clear();
                Select(null);
            }

            if (WebControls && !shift) panFrom = at;   // the web scheme: the empty board is dragged along, Shift draws the rectangle
            else marquee = (at, at, new HashSet<string>(selected, StringComparer.Ordinal));
        }
        else
        {
            return;
        }

        CaptureMouse();
        InvalidateVisual();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (dialTurn is { } turn)
        {
            double part = Math.Clamp(turn.StartPart + ((turn.StartY - e.GetPosition(this).Y) / 150), 0, 1);
            dialTurn = turn with { Part = part };
            if (dialItem is { } item && dialHeard.Moved(Serendipity.CardFace.ValueAt(item, part)) is { } heard) CardDialMoved?.Invoke(turn.Block, item.Property, heard);
            InvalidateVisual();
            return;
        }

        if (miniDragging)
        {
            CentreFromMini(e.GetPosition(this));
            return;
        }

        if (scrubbing is { } scrubbed && derived.ByName.TryGetValue(scrubbed, out GraphNode? scrubNode))
        {
            Point b = ToBoard(e.GetPosition(this));
            Rect well = WellRect(scrubNode, Where(scrubNode));
            BlockScrubbed?.Invoke(scrubNode, Math.Clamp((b.X - well.X) / well.Width, 0, 1));
            return;
        }

        Point at = e.GetPosition(this);
        if (linking is { } draft)
        {
            linking = draft with { Mouse = at };
            hoverPort = linkFromInput
                ? OutputHit(at) is { } outputPort ? (outputPort.Block, outputPort.Port, true) : null
                : InputHit(at) is { } input ? (input.Block, input.Port, false) : null;
            hoverBlock = HitTest(at)?.Name;
            InvalidateVisual();
        }
        else if (dragging is { } d)
        {
            DragTo(d, at);
        }
        else if (marquee is { } m)
        {
            marquee = m with { To = at };
            Rect band = new(ToBoard(m.From), ToBoard(at));
            selected.Clear();
            selected.UnionWith(m.Before);
            foreach (GraphNode node in graph.Nodes)
            {
                if (band.IntersectsWith(new Rect(Where(node), new Size(BlockGraph.NodeWidth, node.Height)))) selected.Add(node.Name);
            }

            InvalidateVisual();
        }
        else if (panFrom is { } from)
        {
            panX += at.X - from.X;
            panY += at.Y - from.Y;
            panFrom = at;
            InvalidateVisual();
        }
        else
        {
            UpdateHover(at);
        }
    }

    /// <summary>For a test: drags a card with the mouse path of the board (no real input), from a point of the view to another, without letting go.</summary>
    /// <param name="block">The block whose card is grabbed.</param>
    /// <param name="from">Where it is grabbed, in the view.</param>
    /// <param name="to">Where the mouse is now, in the view.</param>
    internal void DragCardForTest(string block, Point from, Point to)
    {
        GraphNode node = graph.Nodes.First(n => n.Name == block);
        DragState d = new(ToBoard(from), from, block, new Dictionary<string, Point>(StringComparer.Ordinal) { [block] = Where(node) });
        DragTo(d, to);
    }

    /// <summary>Moves the dragged blocks with the mouse: the grabbed block snaps to the grid (unless Alt is held) and the others keep their distance to it.</summary>
    private void DragTo(DragState d, Point at)
    {
        if (!d.Started && (Math.Abs(at.X - d.Screen.X) > 3 || Math.Abs(at.Y - d.Screen.Y) > 3)) d.Started = true;
        if (!d.Started || !d.Starts.TryGetValue(d.Primary, out Point start)) return;
        Point now = ToBoard(at);
        double nx = start.X + (now.X - d.Grab.X), ny = start.Y + (now.Y - d.Grab.Y);
        if ((Keyboard.Modifiers & ModifierKeys.Alt) == 0)
        {
            nx = Math.Round(nx / GridStep) * GridStep;
            ny = Math.Round(ny / GridStep) * GridStep;
        }

        double dx = nx - start.X, dy = ny - start.Y;
        foreach (KeyValuePair<string, Point> s in d.Starts) moved[s.Key] = new Point(s.Value.X + dx, s.Value.Y + dy);
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (dragging is { } d && e.Key == Key.System && e.SystemKey is Key.LeftAlt or Key.RightAlt)
        {
            DragTo(d, Mouse.GetPosition(this));   // Alt let go mid-drag: the blocks snap again
            e.Handled = true;                      // and the menu bar does not take the keyboard
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (dialTurn is { } turned)
        {
            dialTurn = null;
            dialHeard.Released();   // the value is written now (or it did not move): the chain takes it from the text
            ReleaseMouseCapture();
            if (Math.Abs(turned.Part - turned.StartPart) > 0.0001 && derived.ByName.TryGetValue(turned.Block, out GraphNode? node)
                && CardFace?.Invoke(node) is { } face && turned.Index < face.Count)
            {
                dialLetGo[(turned.Block, turned.Index)] = (turned.Part, face[turned.Index].Property);
                CardDialChanged?.Invoke(turned.Block, face[turned.Index].Property, Serendipity.CardFace.ValueAt(face[turned.Index], turned.Part));
            }

            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (miniDragging)
        {
            miniDragging = false;
            ReleaseMouseCapture();
            e.Handled = true;
            return;
        }

        if (scrubbing is not null)
        {
            scrubbing = null;
            ReleaseMouseCapture();
            e.Handled = true;
            return;
        }

        Point at = e.GetPosition(this);
        (string Block, string Output, Point Mouse)? draft = linking;
        DragState? drag = dragging;
        (Point From, Point To, HashSet<string> Before)? band = marquee;
        Point? right = e.ChangedButton == MouseButton.Right ? rightDown : null;
        linking = null;
        dragging = null;
        marquee = null;
        panFrom = null;
        rightDown = null;
        ReleaseMouseCapture();

        if (draft is { } d)
        {
            hoverPort = null;
            if (linkFromInput)
            {
                // started at an input port: it ends at an output port of another block, and the link goes from there to the input
                if (OutputHit(at) is { } source && source.Block != d.Block && TakesNewLinks(source.Block)) LinkRequested?.Invoke(new GraphLink(source.Block, source.Port, d.Block, d.Output));
            }
            else if (InputHit(at) is { } input && input.Block != d.Block && TakesNewLinks(input.Block))
            {
                LinkRequested?.Invoke(new GraphLink(d.Block, d.Output, input.Block, input.Port));
            }
        }
        else if (drag is { Started: true })
        {
            List<(string Name, Point Place)> changes = [];
            foreach (KeyValuePair<string, Point> s in drag.Starts)
            {
                if (moved.TryGetValue(s.Key, out Point place) && (Math.Abs(place.X - s.Value.X) > 0.5 || Math.Abs(place.Y - s.Value.Y) > 0.5))
                {
                    changes.Add((s.Key, place));
                }
            }

            if (changes.Count > 1) BlocksMoved?.Invoke([.. changes.Select(c => (c.Name, c.Place.X, c.Place.Y))]);   // one change, one step of Undo
            else foreach ((string name, Point place) in changes) BlockMoved?.Invoke(name, place.X, place.Y);
        }
        else if (drag is { Started: false, Additive: false } && JumpAt(drag.Primary, at) is { } jump)
        {
            BlockScrubbed?.Invoke(jump.Node, jump.Part);   // a click in the block that plays on its own goes on from there; a drag moves the block
        }
        else if (drag is { Started: false, Additive: false } && selected.Count > 1)
        {
            // a plain click (no drag) on one of several selected blocks keeps only that block
            selected.Clear();
            selected.Add(drag.Primary);
            Select(drag.Primary);
        }
        else if (band is not null)
        {
            Select(SelectedBlock is not null && selected.Contains(SelectedBlock) ? SelectedBlock : selected.FirstOrDefault());
        }
        else if (right is { } down && Math.Abs(at.X - down.X) < 4 && Math.Abs(at.Y - down.Y) < 4)
        {
            if (DialAt(down) is { } of && DialMenuRequested is { } ask) ask(of.Node.Name, of.Item.Property);
            else OpenContextMenu(down);
        }

        UpdateHover(at);
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (dialTurn is { } lost)
        {
            dialTurn = null;   // taken away mid-turn: the dial goes back, nothing is written
            HearDialBack(lost.Block);
            InvalidateVisual();
        }

        if (linking is null && dragging is null && marquee is null && panFrom is null) return;   // a normal release (state already cleared)
        if (dragging is not null) moved = [];   // capture taken away mid-drag: the blocks go back
        linking = null;
        dragging = null;
        marquee = null;
        panFrom = null;
        rightDown = null;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (IsMouseCaptured) return;
        if (hoverBlock is null && hoverPort is null && hoverButton < 0 && hoverBadge is null && hoverLinkTip is null) return;
        hoverLinkTip = null;
        hoverBlock = null;
        hoverPort = null;
        hoverBadge = null;
        hoverButton = -1;
        ShowZoomTip(-1);
        Cursor = null;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (dialTurn is { } cancelled && e.Key == Key.Escape)
        {
            dialTurn = null;
            HearDialBack(cancelled.Block);
            ReleaseMouseCapture();
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        ModifierKeys mods = Keyboard.Modifiers;
        if (linking is null && marquee is null && dragging is null && GroupKeys?.Invoke(e.Key, mods) == true)
        {
            e.Handled = true;   // a key on a group: open it, go back up, ungroup it
            return;
        }

        Point centre = new(ActualWidth / 2, ActualHeight / 2);
        if (dragging is { } drag && e.Key == Key.System && e.SystemKey is Key.LeftAlt or Key.RightAlt)
        {
            DragTo(drag, Mouse.GetPosition(this));   // Alt pressed mid-drag: free placement at once
            e.Handled = true;
        }
        else if (KeyboardSelect(e.Key, mods))
        {
            keyboardUsed = true;
            e.Handled = true;
        }
        else if (e.Key == Key.F && mods == ModifierKeys.None) { Fit(); e.Handled = true; }
        else if (e.Key == Key.Enter && mods == ModifierKeys.None && SelectedBlock is { } asked
            && graph.Nodes.FirstOrDefault(n => n.Name == asked) is { } card) { BlockOpened?.Invoke(card); e.Handled = true; }
        else if (e.Key == Key.F2 && mods == ModifierKeys.None && SelectedBlock is { } renamed) { RequestRename(renamed); e.Handled = true; }
        else if (e.Key == Key.A && mods == ModifierKeys.Control) { SelectAll(); e.Handled = true; }
        else if (e.Key is Key.OemPlus or Key.Add) { ZoomTo(zoom * 1.25, centre); e.Handled = true; }
        else if (e.Key is Key.OemMinus or Key.Subtract) { ZoomTo(zoom / 1.25, centre); e.Handled = true; }
        else if (e.Key is Key.D0 or Key.NumPad0) { ZoomTo(1, centre); e.Handled = true; }
        else if (e.Key == Key.Escape)
        {
            if (linking is not null || marquee is not null || dragging is not null)
            {
                if (dragging is not null) moved = [];
                linking = null;
                marquee = null;
                dragging = null;
                ReleaseMouseCapture();
            }
            else
            {
                selected.Clear();
                Select(null);
                SelectedLink = null;
            }

            InvalidateVisual();
            e.Handled = true;
        }
        else if (e.Key is Key.Delete or Key.Back && DeleteChosen()) e.Handled = true;
    }

    private void SelectAll()
    {
        selected.Clear();
        selected.UnionWith(graph.Nodes.Select(n => n.Name));
        SelectedLink = null;
        Select(SelectedBlock is not null && selected.Contains(SelectedBlock) ? SelectedBlock : selected.FirstOrDefault());
        InvalidateVisual();
    }

    /// <summary>Asks to remove every selected block, the ones that read from another selected block first (a block that is read from is refused).</summary>
    private void RemoveSelected()
    {
        List<string> left = [.. graph.Nodes.Select(n => n.Name).Where(selected.Contains)];
        List<string> order = [];
        while (left.Count > 0)
        {
            string next = left.FirstOrDefault(n => !graph.Links.Any(l => l.From == n && l.To != n && left.Contains(l.To))) ?? left[0];
            order.Add(next);
            left.Remove(next);
        }

        foreach (string name in order) BlockRemoveRequested?.Invoke(name);
    }

    /// <summary>The hover of the pointer at a point of the board (the mouse move of the board runs it).</summary>
    internal void UpdateHover(Point at)
    {
        int button = ZoomButtonAt(at);
        (string Block, string Port, bool Output)? port = null;
        string? block = null, badge = null;
        if (button < 0)
        {
            port = PortHit(at, outputs: true, inputs: true);
            block = HitTest(at)?.Name;
            if (port is null && BadgeHit(at) is { } b && b == block) badge = b;   // a badge under another block does not count
        }

        (string Block, string Button)? card = button < 0 && port is null && CardButtonAt(at) is { } c ? (c.Node.Name, c.Button) : null;
        // a link bundled into a collapsed point says where it really ends (looked for only when a card has collapsed ports)
        (string Text, Point At)? linkTip = button < 0 && port is null && block is null && graph.LinkTips.Count > 0 && LinkHit(at, graph.LinkTips.Keys) is { } l
            && graph.LinkTips.TryGetValue(l, out string? said) ? (said, at) : null;
        if (linkTip?.Text != hoverLinkTip?.Text) InvalidateVisual();
        hoverLinkTip = linkTip;
        if (button == hoverButton && block == hoverBlock && port == hoverPort && badge == hoverBadge && card == hoverButton2) return;
        if (button != hoverButton) ShowZoomTip(button);
        hoverButton = button;
        hoverBlock = block;
        hoverPort = port;
        hoverBadge = badge;
        hoverButton2 = card;
        Cursor = port is { } closed && !TakesNewLinks(closed.Block) ? Cursors.No
            : button >= 0 || card is not null || port is { Output: true } ? Cursors.Hand : null;
        InvalidateVisual();
    }

    /// <summary>The person asks Koda about the block of the context menu (it is selected).</summary>
    public event Action? AskKodaRequested;

    /// <summary>Gets or sets what the menu of a collapsed group card holds (B4: expand, open, rename, ungroup).</summary>
    public Func<GraphNode, IEnumerable<(string Header, string Gesture, Action Run)>>? GroupCardItems { get; set; }

    private void OpenContextMenu(Point at)
    {
        if (HitTest(at) is { } node)
        {
            if (!selected.Contains(node.Name))
            {
                selected.Clear();
                selected.Add(node.Name);
            }

            SelectedLink = null;
            Select(node.Name);
            InvalidateVisual();
            if (node.Type == BlockGraph.GroupCardType)
            {
                ShowMenu("board-group-card", [.. GroupCardItems?.Invoke(node) ?? []]);   // B4: a collapsed group has its own menu, no block commands
                return;
            }

            shown = BlockMenu(node);
            ThingMenu.Open(shown, "board-block");
        }
        else if (LinkHit(at) is { } link)
        {
            selected.Clear();
            Select(null);
            SelectedLink = link;
            InvalidateVisual();
            ShowMenu("plain", ("Delete link", "Del", () => LinkRemoveRequested?.Invoke(link)));
        }
        else
        {
            Point centre = new(ActualWidth / 2, ActualHeight / 2);
            shown = MakeMenu(
                ("Paste", KeyMap.KeysOf(KeyMap.OwnKeys(), "board-paste"), () => BoardCommandRequested?.Invoke("board-paste")),
                ("Paste special…", KeyMap.KeysOf(KeyMap.OwnKeys(), "board-paste-special"), () => BoardCommandRequested?.Invoke("board-paste-special")),
                ("Fit to view", "F", Fit),
                ("Zoom to 100%", "0", () => ZoomTo(1, centre)),
                ("Select all", "Ctrl+A", SelectAll),
                ("Auto format…", string.Empty, () => ArrangeBoardRequested?.Invoke()));
            if (AddMenu?.Invoke(ToBoard(at)) is { } add) shown.Items.Insert(0, add);
            ThingMenu.Open(shown, "board-empty");
        }
    }

    /// <summary>The menu of a block, not arranged yet.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The menu, or null when the board has no such block.</returns>
    internal ContextMenu? MenuOf(string block)
    {
        if (graph.Nodes.FirstOrDefault(n => n.Name == block) is not { } node) return null;
        if (!selected.Contains(block))
        {
            selected.Clear();
            selected.Add(block);
        }

        return BlockMenu(node);
    }

    private ContextMenu BlockMenu(GraphNode node)
    {
        int count = selected.Count;
        (string Header, string Gesture, Action Run)[] items =
        [
            .. OpenItems(node),
            ("Rename…", "F2", () => RequestRename(node.Name)),
            (count > 1 ? $"Duplicate {count} blocks" : "Duplicate", KeyMap.KeysOf(KeyMap.OwnKeys(), "board-duplicate"), () => BoardCommandRequested?.Invoke("board-duplicate")),
            ("Copy", KeyMap.KeysOf(KeyMap.OwnKeys(), "board-copy"), () => BoardCommandRequested?.Invoke("board-copy")),
            ("Cut", KeyMap.KeysOf(KeyMap.OwnKeys(), "board-cut"), () => BoardCommandRequested?.Invoke("board-cut")),
            ("Paste", KeyMap.KeysOf(KeyMap.OwnKeys(), "board-paste"), () => BoardCommandRequested?.Invoke("board-paste")),
            ("Paste special…", KeyMap.KeysOf(KeyMap.OwnKeys(), "board-paste-special"), () => BoardCommandRequested?.Invoke("board-paste-special")),
            ("Delete and disconnect", KeyMap.KeysOf(KeyMap.OwnKeys(), "board-delete-disconnect"), () => BoardCommandRequested?.Invoke("board-delete-disconnect")),
            ("Save selection as template…", string.Empty, () => BoardCommandRequested?.Invoke("board-save-template")),
            ("Show all controls in a window", KeyMap.KeysOf(KeyMap.OwnKeys(), "board-controls-window"), () => BoardCommandRequested?.Invoke("board-controls-window")),
            ("Ask Koda about this block", string.Empty, () => AskKodaRequested?.Invoke()),
            (count > 1 ? $"Delete {count} blocks" : "Delete", "Del", () =>
            {
                if (count > 1) RemoveSelected();
                else BlockRemoveRequested?.Invoke(node.Name);
            }),
            .. PinAndArrangeItems(),
            .. MoreBlockItems?.Invoke(node) ?? [],
        ];
        ContextMenu menu = MakeMenu(items);
        if (ColourItem?.Invoke([.. selected]) is { } colour) menu.Items.Add(colour);
        return menu;
    }

    // the two ways into a block: the one a double click takes stands first
    private IEnumerable<(string Header, string Gesture, Action Run)> OpenItems(GraphNode node)
    {
        bool editor = OpensEditor();
        (string, string, Action) source = ("Show source", editor ? KeyMap.KeysOf(null, "view-source") : "Double-click", () => SourceRequested?.Invoke(node));
        (string, string, Action) window = ("Open editor", editor ? "Double-click" : string.Empty, () => EditorRequested?.Invoke(node));
        return editor ? [window, source] : [source, window];
    }

    /// <summary>Raised when the editor of a block is asked for in its menu.</summary>
    public event Action<GraphNode>? EditorRequested;

    /// <summary>Gets or sets whether a double click opens the editor of a block (else its line in the source): the setting <c>block.open</c>.</summary>
    public Func<bool> OpensEditor { get; set; } = () => false;

    private readonly HashSet<string> pins = new(StringComparer.Ordinal);
    private static readonly Brush LampGlass = Frozen(new LinearGradientBrush(
        [new(Color.FromRgb(0xE0, 0x30, 0x34), 0), new(Color.FromRgb(0xC4, 0x16, 0x1C), 0.5), new(Color.FromRgb(0x8E, 0x0E, 0x14), 1)], 90));

    private static readonly Brush LampShine = Frozen(new LinearGradientBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x08, 0xFF, 0xFF, 0xFF), 90));
    private static readonly Brush LampGlow = Frozen(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0x30, 0x34)));
    private static readonly Pen LampRim = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x4A, 0x06, 0x0A)), 1));
    private static readonly Brush FuseApproxFill = Frozen(new SolidColorBrush(StudioTheme.Argb(0xCC, 0xFF, 0xB0, 0x2D)));
    private static readonly Brush FuseTakeFill = Frozen(new SolidColorBrush(StudioTheme.Argb(0x99, 0x55, 0x55, 0x66)));
    private static readonly Brush FuseRenderFill = Frozen(new SolidColorBrush(StudioTheme.Argb(0xCC, 0x9B, 0x6B, 0xFF)));
    private static readonly Brush FuseStaleFill = Frozen(new SolidColorBrush(StudioTheme.Argb(0xCC, 0xB0, 0x5A, 0x3A)));

    /// <summary>The word of the Fuse badge of a block (W64): LIVE, APPROX, TAKE, RENDER or STALE.</summary>
    /// <param name="kind">The Fuse state.</param>
    /// <returns>The word.</returns>
    internal static string FuseBadge(FuseKind kind) => kind switch
    {
        FuseKind.Realtime => "LIVE",
        FuseKind.Approximation => "APPROX",
        FuseKind.Rendering => "RENDER",
        FuseKind.Stale => "STALE",
        _ => "TAKE",
    };

    // a block that runs live or plays from its take; an approximation is live too but not equal to the build; a take being made; a take older than the text
    private static Brush FuseFill(FuseKind kind) => kind switch
    {
        FuseKind.Realtime => LampGlass,
        FuseKind.Approximation => FuseApproxFill,
        FuseKind.Rendering => FuseRenderFill,
        FuseKind.Stale => FuseStaleFill,
        _ => FuseTakeFill,
    };

    // LIVE is the red lamp of a studio door: glass with a shine at the top, a dark rim and a glow around it
    private static void DrawLamp(DrawingContext dc, Rect chip)
    {
        dc.DrawRoundedRectangle(LampGlow, null, Rect.Inflate(chip, 4, 4), 7, 7);
        dc.DrawRoundedRectangle(LampGlow, null, Rect.Inflate(chip, 2, 2), 5, 5);
        dc.DrawRoundedRectangle(LampGlass, LampRim, chip, 3.5, 3.5);
        dc.DrawRoundedRectangle(LampShine, null, new Rect(chip.X + 1.5, chip.Y + 1, Math.Max(1, chip.Width - 3), chip.Height * 0.3), 2.5, 2.5);
    }

    /// <summary>The place of the Fuse chip: at the right of the tool row, before the buttons, or after the light in the head when the row has no room.</summary>
    /// <param name="card">The left top of the card.</param>
    /// <param name="left">Where the room in the tool row begins.</param>
    /// <param name="right">Where it ends.</param>
    /// <param name="head">Where the room in the head begins, from the left of the card.</param>
    /// <param name="word">The size of the word.</param>
    /// <returns>The chip, and whether it is in the head.</returns>
    internal static (Rect Chip, bool InHead) FuseChip(Point card, double left, double right, double head, Size word)
    {
        double width = word.Width + 8, height = word.Height + 1;
        bool inHead = right - left < width;
        double middle = card.Y + (inHead ? BlockGraph.HeadHeight / 2 : BlockGraph.HeadHeight + (BlockGraph.ToolbarHeight / 2));
        return (new Rect(inHead ? card.X + head : right - width, middle - (height / 2), width, height), inHead);
    }

    private IReadOnlyDictionary<string, FuseKind> fuseStates = new Dictionary<string, FuseKind>();
    private IReadOnlyDictionary<string, CardBuildState> buildStates = new Dictionary<string, CardBuildState>();

    /// <summary>Tells the board the build state of the cards (a snapshot; one redraw).</summary>
    /// <param name="states">The state of each block that has one.</param>
    public void SetFuseStates(IReadOnlyDictionary<string, FuseKind> states)
    {
        fuseStates = states ?? throw new ArgumentNullException(nameof(states));
        InvalidateVisual();
    }

    /// <summary>Gets the Fuse state shown on the card of a block (W64; a test and a picture).</summary>
    /// <param name="block">The block.</param>
    /// <returns>The state, or null when the block is not in the Fuse playback.</returns>
    public FuseKind? FuseStateOf(string block) => fuseStates.TryGetValue(block, out FuseKind k) ? k : null;

    /// <summary>Shows the build state of every card.</summary>
    /// <param name="states">The states by block.</param>
    public void SetBuildStates(IReadOnlyDictionary<string, CardBuildState> states)
    {
        buildStates = states ?? throw new ArgumentNullException(nameof(states));
        InvalidateVisual();
    }

    /// <summary>Gets the build state shown on the card of a block (for a test and a picture).</summary>
    /// <param name="block">The block.</param>
    /// <returns>The state, or null.</returns>
    public CardBuildState? BuildStateOf(string block) => buildStates.GetValueOrDefault(block);

    /// <summary>Tells the board which blocks are pinned (read from the view block of the song): they cannot be dragged and show a pin.</summary>
    /// <param name="names">The pinned blocks.</param>
    public void SetPins(IReadOnlySet<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (pins.SetEquals(names)) return;
        pins.Clear();
        pins.UnionWith(names);
        InvalidateVisual();
    }

    /// <summary>Gets or sets the items the document adds to the right-click menu of a block (bake, clock values); the board shows them after its own.</summary>
    public Func<GraphNode, IEnumerable<(string Header, string Gesture, Action Run)>>? MoreBlockItems { get; set; }

    /// <summary>The person pins or unpins blocks (the blocks and whether they are to be pinned).</summary>
    public event Action<IReadOnlyList<string>, bool>? PinRequested;

    /// <summary>The person asks Auto format for the selected blocks.</summary>
    public event Action<IReadOnlyList<string>>? ArrangeRequested;

    /// <summary>The person asks Auto format from the menu of the empty board (the whole song level, or the inside of the open group).</summary>
    public event Action? ArrangeBoardRequested;

    /// <summary>The links of the board for Auto format.</summary>
    /// <returns>(from, to).</returns>
    public IReadOnlyList<(string From, string To)> ArrangeLinks() => [.. graph.Links.Select(l => (l.From, l.To))];

    /// <summary>The blocks of the board with their place and size, for Auto format (the master is marked to end in the last column).</summary>
    /// <returns>The blocks.</returns>
    public IReadOnlyList<ArrangeNode> ArrangeNodes() =>
        [.. graph.Nodes.Select(n => new ArrangeNode(n.Name, Where(n).X, Where(n).Y, BlockGraph.NodeWidth, n.Height, n.Type == "master", n.Placed))];

    /// <summary>The cards of the board (group cards, the inputs and outputs cards inside a group): Auto format leaves them where they are.</summary>
    /// <returns>Their names.</returns>
    public IReadOnlyList<string> ArrangeCards() => [.. graph.Nodes.Where(n => n.IsGroupPart).Select(n => n.Name)];

    /// <summary>Every block of the board (no cards), for Auto format from the menu of the empty board.</summary>
    /// <returns>Their names.</returns>
    internal List<string> ArrangeAll() => [.. graph.Nodes.Where(n => !n.IsGroupPart).Select(n => n.Name)];

    // the pin items of the menu of the selected blocks, and Auto format for two or more
    private IEnumerable<(string Header, string Gesture, Action Run)> PinAndArrangeItems()
    {
        List<string> chosen = [.. selected];
        bool allPinned = chosen.Count > 0 && chosen.All(pins.Contains);
        string what = chosen.Count > 1 ? $" {chosen.Count} blocks" : string.Empty;
        yield return (allPinned ? "Unpin" + what : "Pin" + what, string.Empty, () => PinRequested?.Invoke(chosen, !allPinned));
        if (chosen.Count > 1) yield return ("Auto format…", string.Empty, () => ArrangeRequested?.Invoke(chosen));
    }

    private void ShowMenu(string plan, params (string Header, string Gesture, Action Run)[] items)
    {
        shown = MakeMenu(items);
        ThingMenu.Open(shown, plan);
    }

    /// <summary>Gets or sets what gives the colour item of blocks, or null.</summary>
    internal Func<IReadOnlyList<string>, MenuItem?>? ColourItem { get; set; }

    private ContextMenu? shown;

    /// <summary>Gets or sets what gives the list of blocks that can be added at a point of the board, or null.</summary>
    internal Func<Point, MenuItem?>? AddMenu { get; set; }

    /// <summary>For a picture: the menu of a group card as a right-click opens it (made, not opened, so no window comes up), and where it opens on the board.</summary>
    /// <param name="card">The group card.</param>
    /// <returns>The menu and its top left corner in the board's own coordinates, or null when the board has no such card.</returns>
    internal (ContextMenu Menu, Point At)? CardMenuForPicture(string card)
    {
        if (graph.Nodes.FirstOrDefault(n => n.Name == card && n.Type == BlockGraph.GroupCardType) is not { } node || CardRectInView(card) is not { } box) return null;
        selected.Clear();
        selected.Add(card);
        Select(card);
        InvalidateVisual();
        ContextMenu menu = MakeMenu([.. GroupCardItems?.Invoke(node) ?? []]);
        ThingMenu.Arrange(menu, "board-group-card");
        return (menu, new Point(box.Left + (box.Width * 0.6), box.Top + 24));
    }

    private ContextMenu MakeMenu(params (string Header, string Gesture, Action Run)[] items)
    {
        ContextMenu menu = new()
        {
            PlacementTarget = this,
            Placement = PlacementMode.MousePoint,
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 12,
            HasDropShadow = true,
        };
        foreach ((string header, string gesture, Action run) in items)
        {
            MenuItem item = new() { Header = header, InputGestureText = gesture };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }

        return menu;
    }

    private void Select(string? block)
    {
        if (SelectedBlock == block) return;
        SelectedBlock = block;
        Announce();
        SelectionChanged?.Invoke(block);
    }

    private bool Plays(GraphNode node) => playBar is { } bar && node.Parts.Any(p => bar >= p.At && bar < p.At + p.Length);

    private Point Where(GraphNode node) => moved.TryGetValue(node.Name, out Point p) ? p : new Point(node.X, node.Y);

    /// <summary>The centre of the "!" badge of a block (board coordinates): at the right end of its header.</summary>
    private Point BadgeCentre(GraphNode node)
    {
        Point p = Where(node);
        return new Point(p.X + BlockGraph.NodeWidth - 34 - BadgeRadius, p.Y + (BlockGraph.HeadHeight / 2));   // left of the power ring
    }

    /// <summary>The block whose "!" badge is under a screen point, or null.</summary>
    private string? BadgeHit(Point screen)
    {
        if (graph.Badges.Count == 0) return null;
        Point b = ToBoard(screen);
        double reach = Math.Max(BadgeRadius + 2, 8 / zoom);
        for (int n = graph.Nodes.Count - 1; n >= 0; n--)   // the block drawn last is on top
        {
            GraphNode node = graph.Nodes[n];
            if (!graph.Badges.ContainsKey(node.Name)) continue;
            Point c = BadgeCentre(node);
            if (Math.Abs(c.X - b.X) <= reach && Math.Abs(c.Y - b.Y) <= reach) return node.Name;
        }

        return null;
    }

    private Point FromBoard(Point board) => new((board.X * zoom) + panX, (board.Y * zoom) + panY);

    private Point ToBoard(Point screen) => new((screen.X - panX) / zoom, (screen.Y - panY) / zoom);

    private Point ToScreen(Point board) => new((board.X * zoom) + panX, (board.Y * zoom) + panY);

    private (Point Start, Point End)? LinkEnds(GraphLink link, IReadOnlyDictionary<string, GraphNode> byName)
    {
        if (!byName.TryGetValue(link.From, out GraphNode? from) || !byName.TryGetValue(link.To, out GraphNode? to)) return null;
        Point a = Where(from), b = Where(to);
        if (from.OutputAt(link.Output, a.X, a.Y) is not { } o || to.InputAt(link.Input, b.X, b.Y) is not { } i) return null;
        return (new Point(o.X, o.Y), new Point(i.X, i.Y));
    }

    // The curves and card clips of the last frames, frozen: the board draws the same links and cards every frame (and the lights ask for the same curves on every tick),
    // so a shape is built when a card moves and not on every render.
    private static readonly Dictionary<(Point, Point), StreamGeometry> Curves = [];
    private static readonly Dictionary<Rect, RectangleGeometry> Clips = [];
    private static readonly StreamGeometry PlayTriangle = BuildPlayTriangle();

    private static StreamGeometry BuildPlayTriangle()
    {
        StreamGeometry triangle = new();
        using (StreamGeometryContext g = triangle.Open())
        {
            g.BeginFigure(new Point(-4, -6), true, true);
            g.LineTo(new Point(6, 0), true, false);
            g.LineTo(new Point(-4, 6), true, false);
        }

        triangle.Freeze();
        return triangle;
    }

    private static StreamGeometry Curve(Point start, Point end)
    {
        lock (Curves)
        {
            if (Curves.TryGetValue((start, end), out StreamGeometry? known)) return known;
            if (Curves.Count > 4096) Curves.Clear();   // a long session of moving cards: start again instead of growing
            return Curves[(start, end)] = BuildCurve(start, end);
        }
    }

    private static StreamGeometry BuildCurve(Point start, Point end)
    {
        double bend = Math.Max(40, Math.Abs(end.X - start.X) / 2);
        StreamGeometry curve = new();
        using (StreamGeometryContext g = curve.Open())
        {
            g.BeginFigure(start, false, false);
            g.BezierTo(new Point(start.X + bend, start.Y), new Point(end.X - bend, end.Y), end, true, true);
        }

        curve.Freeze();
        return curve;
    }

    /// <summary>The block under a point of this view, or null (where Koda is pointed).</summary>
    /// <param name="inView">The point.</param>
    /// <returns>The block.</returns>
    public string? BlockAt(Point inView) => HitTest(inView)?.Name;

    private GraphNode? HitTest(Point screen)
    {
        Point b = ToBoard(screen);
        return graph.Nodes.LastOrDefault(n => new Rect(Where(n), new Size(BlockGraph.NodeWidth, n.Height)).Contains(b));
    }

    private (string Block, string Port)? OutputHit(Point screen) =>
        PortHit(screen, outputs: true, inputs: false) is { } hit ? (hit.Block, hit.Port) : null;

    private (string Block, string Port)? InputHit(Point screen) =>
        PortHit(screen, outputs: false, inputs: true) is { } hit ? (hit.Block, hit.Port) : null;

    private (string Block, string Port, bool Output)? PortHit(Point screen, bool outputs, bool inputs)
    {
        Point b = ToBoard(screen);
        double reach = Math.Max(PortRadius + 4, 10 / zoom);
        for (int n = graph.Nodes.Count - 1; n >= 0; n--)   // the block drawn last is on top
        {
            GraphNode node = graph.Nodes[n];
            Point p = Where(node);
            if (outputs)
            {
                foreach (string port in node.Outputs)
                {
                    if (node.OutputAt(port, p.X, p.Y) is { } c && Math.Abs(c.X - b.X) <= reach && Math.Abs(c.Y - b.Y) <= reach) return (node.Name, port, true);
                }
            }

            if (inputs)
            {
                foreach (string port in node.Inputs)
                {
                    if (node.InputAt(port, p.X, p.Y) is { } c && Math.Abs(c.X - b.X) <= reach && Math.Abs(c.Y - b.Y) <= reach) return (node.Name, port, false);
                }
            }
        }

        return null;
    }

    private GraphLink? LinkHit(Point screen) => LinkHit(screen, graph.Links);

    // the last of some links whose curve passes near a point: a box around the curve first, the curve itself only for the links whose box holds the point
    private GraphLink? LinkHit(Point screen, IEnumerable<GraphLink> among)
    {
        Point b = ToBoard(screen);
        double width = Math.Max(8, 10 / zoom);
        if (hitPen is null || hitPenZoom != zoom)
        {
            hitPen = new Pen(Brushes.Black, width);
            hitPen.Freeze();
            hitPenZoom = zoom;
        }

        GraphLink? found = null;
        foreach (GraphLink l in among)
        {
            if (LinkEnds(l, derived.ByName) is not { } ends) continue;
            bool cable = StudioMaterials.On && IsCable(l, derived.ByName);
            if (!cable && !CurveBox(ends.Start, ends.End, width / 2).Contains(b)) continue;
            LinkCurveTests++;
            if ((cable ? CableCurve(ends.Start, ends.End).Curve : Curve(ends.Start, ends.End)).StrokeContains(hitPen, b)) found = l;
        }

        return found;
    }

    // a box that holds a curve of BuildCurve (a Bezier curve lies inside the box of its four points), widened by half the stroke
    private static Rect CurveBox(Point start, Point end, double half)
    {
        double bend = Math.Max(40, Math.Abs(end.X - start.X) / 2);
        double left = Math.Min(Math.Min(start.X, end.X), end.X - bend), right = Math.Max(Math.Max(start.X, end.X), start.X + bend);
        return new Rect(left - half, Math.Min(start.Y, end.Y) - half, right - left + (2 * half), Math.Abs(end.Y - start.Y) + (2 * half));
    }

    /// <summary>A cached text: the board draws in board units under one transform, so a text does not depend on the zoom and is made once.</summary>
    private FormattedText Text(string text, int style, double width, double dpi)
    {
        if (dpi != textDpi || texts.Count > 4000)
        {
            texts.Clear();
            textDrawings.Clear();
            textDpi = dpi;
        }

        (string, int, int) key = (text, style, (int)Math.Max(1, Math.Round(width)));
        if (!texts.TryGetValue(key, out FormattedText? formatted))
        {
            (Typeface face, double size, Brush brush) = Styles[style];
            formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, dpi)
            {
                MaxTextWidth = key.Item3,
                Trimming = TextTrimming.CharacterEllipsis,
                MaxLineCount = 1,
            };
            texts[key] = formatted;
            var drawing = new DrawingGroup();
            using (DrawingContext record = drawing.Open()) record.DrawText(formatted, default);
            drawing.Freeze();
            textDrawings[formatted] = drawing;
        }

        return formatted;
    }

    /// <summary>Draws a text at a place: a cached text as its laid-out glyphs (no layout per frame), any other text as it is.</summary>
    private void DrawText(DrawingContext dc, FormattedText text, Point at)
    {
        if (!textDrawings.TryGetValue(text, out Drawing? drawing))
        {
            dc.DrawText(text, at);
            return;
        }

        dc.PushTransform(new TranslateTransform(at.X, at.Y));
        dc.DrawDrawing(drawing);
        dc.Pop();
    }

    /// <summary>The family of a port type: "audio", "midi", "control", or "" when unknown.</summary>
    private static string Family(string type) => type switch
    {
        "audio" => "audio",
        _ when BlockGraph.IsNoteType(type) => "midi",
        "control" or "number" or "data" or "region" or "render" or "text" => "control",
        _ => "",
    };

    /// <summary>True when an input of a type may take a link from an output of a type: the same family, or one of them unknown.</summary>
    private static bool Accepts(string outputType, string inputType)
    {
        string a = Family(outputType), b = Family(inputType);
        return a.Length == 0 || b.Length == 0 || a == b;
    }

    private static Ink InkOf(string type) => Family(type) switch
    {
        "audio" => AudioInk,
        "midi" => MidiInk,
        "control" => ControlInk,
        _ => OtherInk,
    };

    private static Role RoleOf(string category) => category switch
    {
        "source" => SourceRole,
        "effect" => EffectRole,
        "mix" => MixRole,
        "midi" => MidiRole,
        _ => OtherRole,
    };

    private static Color Alpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    private static Pen LinkLine(Color c, double width) =>
        Frozen(new Pen(new SolidColorBrush(c), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });

    private static Ink MakeInk(Color c) => new(
        Fill: Frozen(new SolidColorBrush(c)),
        Ring: Frozen(new Pen(new SolidColorBrush(c), 1.5)),
        Halo: Frozen(new Pen(new SolidColorBrush(Alpha(c, 0x50)), 3)),
        Link: LinkLine(Alpha(c, 0xA0), 2),
        Hot: LinkLine(c, 2.75),
        Glow: LinkLine(Alpha(c, 0x45), 9),
        Chosen: LinkLine(c, 3.25),
        Draft: Frozen(new Pen(new SolidColorBrush(Alpha(c, 0xD0)), 2) { DashStyle = DashStyles.Dash, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }));

    private static Role MakeRole(Color c) => new(Frozen(new SolidColorBrush(c)), Frozen(new SolidColorBrush(Alpha(c, 0x30))), Frozen(new Pen(new SolidColorBrush(c), 2)));

    private static T Frozen<T>(T freezable)
        where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    /// <summary>The brushes and pens of one port family.</summary>
    private sealed record Ink(Brush Fill, Pen Ring, Pen Halo, Pen Link, Pen Hot, Pen Glow, Pen Chosen, Pen Draft);

    /// <summary>The colours of one block category: the strip on the left edge and the tint over the header.</summary>
    private sealed record Role(Brush Strip, Brush Tint, Pen Frame);

    /// <summary>A drag of the selected blocks: where it was grabbed (board and screen), the block under the mouse and where every block started.</summary>
    private sealed record DragState(Point Grab, Point Screen, string Primary, Dictionary<string, Point> Starts)
    {
        /// <summary>Gets or sets whether the mouse has moved far enough to count as a drag (a plain click does not snap or move a block).</summary>
        public bool Started { get; set; }

        /// <summary>Gets whether Ctrl or Shift was held when the drag began (then a plain click keeps the rest of the selection).</summary>
        public bool Additive { get; init; }
    }

    // ---- for an overlay that follows the board (the play lights, BoardLightsLayer) ----

    /// <summary>
    /// Raised after every draw of the board (a new graph, a pan or zoom, a moved block): an overlay reads <see cref="BoardTransform"/>, <see cref="CardRect"/> and
    /// <see cref="LinkCurve"/> then.
    /// </summary>
    public event Action? Drawn;

    /// <summary>Gets or sets what the meter on a block's card says for UI Automation (F5.1, <see cref="CardMeterLayer"/>), or null; null from it says nothing.</summary>
    internal Func<string, string?>? CardMeterStatus { get; set; }

    /// <summary>The badge of a card (its errors and warnings, or that it is not heard; a closed group card: those of its blocks added up), or null.</summary>
    /// <param name="block">The block.</param>
    public BlockBadge? ProblemsOf(string block) => graph.Badges.GetValueOrDefault(block);

    /// <summary>Gets the transform from board coordinates to the view (zoom and pan).</summary>
    public Matrix BoardTransform => new(zoom, 0, 0, zoom, panX, panY);

    /// <summary>The rectangle of a block's card in board coordinates (where it is drawn now, also while it is dragged), or null when the board has no such block.</summary>
    /// <param name="block">The block name.</param>
    /// <returns>The rectangle.</returns>
    public Rect? CardRect(string block) =>
        derived.ByName.TryGetValue(block, out GraphNode? node) ? new Rect(Where(node), new Size(BlockGraph.NodeWidth, node.Height)) : null;

    /// <summary>The curve of a link in board coordinates, as the board draws it, or null when one of its ends is not shown.</summary>
    /// <param name="from">The sending block.</param>
    /// <param name="output">Its output.</param>
    /// <param name="to">The receiving block.</param>
    /// <param name="input">Its input.</param>
    /// <returns>The curve.</returns>
    public Geometry? LinkCurve(string from, string output, string to, string input) =>
        LinkEnds(new GraphLink(from, output, to, input), derived.ByName) is not { } ends ? null
        : StudioMaterials.On && IsCable(new GraphLink(from, output, to, input), derived.ByName) ? CableCurve(ends.Start, ends.End).Curve : Curve(ends.Start, ends.End);
}
