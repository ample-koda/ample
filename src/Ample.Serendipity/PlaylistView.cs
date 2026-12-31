using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The Playlist (plan/native-studio-gaps.md L1, the native twin of web/app/playlist.js): an alternative view of the same song. One line per chain from its sources to the bus it
/// plays into, with the parts of its sources as clips, grouped; the chain opens under its line; the tail (the blocks after the final bus) and the master row with its waveform
/// close the list, and blocks that fit nowhere are listed as loose with the reason. The ruler has the sections of the song, the loop band and the playhead.
/// Every edit is an event that the song turns into one change of the text (the same edits as the arrangement), so Undo and Redux get it; mute and solo are a preview only.
/// Drawn with one drawing context; the lines are worked out only while the view is shown, and again only when the song changed.
/// </summary>
public sealed partial class PlaylistView : FrameworkElement
{
    private static double NameWidth => StudioMaterials.On ? StudioSizes.PlaylistNames : 232;     // the names of the rows, their buttons and the corner above them
    private const double GutterWidth = 128;   // the routing gutter between the names and the bars, while it is shown

    private double HeaderWidth => NameWidth + (routing ? GutterWidth : 0);

    private bool routing;
    private const double SectionHeight = 16;
    private const double BarsHeight = 40;   // the sections and the bar numbers; under them come the flags of the markers
    private const double SubHeight = 22;
    private static double GroupHeight => StudioMaterials.On ? StudioSizes.PlaylistGroup : 22;
    private const double MasterHeight = 44;

    private static readonly Brush Back = Frozen(StudioTheme.Rgb(0x1E, 0x1E, 0x1E));
    private static readonly Brush HeaderBack = Frozen(StudioTheme.Rgb(0x25, 0x25, 0x26));
    private static readonly Brush HeaderSelected = Frozen(StudioTheme.Rgb(0x37, 0x37, 0x3D));
    private static readonly Brush RulerBack = Frozen(StudioTheme.Rgb(0x2D, 0x2D, 0x30));
    private static readonly Brush GroupBack = Frozen(StudioTheme.Rgb(0x2D, 0x2D, 0x30));
    private static readonly Brush SubBack = Frozen(StudioTheme.Rgb(0x22, 0x22, 0x23));
    private static readonly Brush TextBrush = Frozen(StudioTheme.Rgb(0xF1, 0xF1, 0xF1));
    private static readonly Brush Muted = Frozen(StudioTheme.Rgb(0x9D, 0x9D, 0x9D));
    private static readonly Brush Accent = Frozen(StudioTheme.Rgb(0x00, 0x7A, 0xCC));
    private static readonly Brush MuteOn = Frozen(StudioTheme.Rgb(0xE5, 0xA0, 0x00));
    private static readonly Brush SoloOn = Frozen(StudioTheme.Rgb(0x2E, 0xE6, 0xD6));
    private static readonly Brush ButtonBack = Frozen(StudioTheme.Rgb(0x33, 0x33, 0x37));
    private static readonly Brush ImplicitFill = Frozen(StudioTheme.Argb(0x55, 0x68, 0x68, 0x70));
    private static readonly Brush SilentVeil = Frozen(StudioTheme.Argb(0x99, 0x1E, 0x1E, 0x1E));
    private static readonly Brush MasterFill = Frozen(StudioTheme.Argb(0x40, 0x00, 0x7A, 0xCC));
    private static readonly Brush WaveFill = Frozen(StudioTheme.Argb(0x90, 0xF1, 0xF1, 0xF1));
    private static readonly Brush LoopBand = Frozen(StudioTheme.Argb(0x1E, 0xFF, 0xB9, 0x00));
    private static readonly Brush LoopBar = Frozen(StudioTheme.Rgb(0xE5, 0xA0, 0x00));
    private static readonly Brush BannerBack = Frozen(StudioTheme.Argb(0x40, 0xE5, 0xA0, 0x00));
    private static readonly Pen BarLine = FrozenPen(StudioTheme.Rgb(0x3F, 0x3F, 0x46), 1);
    private static readonly Pen Divider = FrozenPen(StudioTheme.Rgb(0x3F, 0x3F, 0x46), 1);
    private static readonly Pen SelectedPen = FrozenPen(StudioTheme.Rgb(0x00, 0x7A, 0xCC), 2);
    private static readonly Pen ImplicitEdge = DashedPen(StudioTheme.Rgb(0x9D, 0x9D, 0x9D));
    private static readonly Pen PlayheadPen = StudioMaterials.On ? StudioMaterials.Line(StudioMaterials.Pink, 1.5) : FrozenPen(StudioTheme.Rgb(0xF1, 0xF1, 0xF1), 1.5);
    private static readonly Pen BannerPen = FrozenPen(StudioTheme.Rgb(0xE5, 0xA0, 0x00), 1);
    private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface SmallFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private static readonly Color[] SectionColours =
    [
        StudioTheme.Rgb(0x5B, 0x8D, 0xEF), StudioTheme.Rgb(0xE0, 0x83, 0x3A), StudioTheme.Rgb(0x4F, 0xAE, 0x8B),
        StudioTheme.Rgb(0xB5, 0x65, 0xD9), StudioTheme.Rgb(0xD9, 0xA4, 0x41), StudioTheme.Rgb(0xD9, 0x5F, 0x7A),
    ];

    // a block of colour in AMPLE Metal, dark enough for light ink; a veil in the other themes
    private static readonly Brush[] SectionFills = [.. SectionColours.Select(c => StudioMaterials.On ? StudioMaterials.Solid(StudioMaterials.Darker(c)) : Frozen(Color.FromArgb(0x55, c.R, c.G, c.B)))];
    private static readonly Pen[] SectionPens = [.. SectionColours.Select(c => FrozenPen(c, 1))];

    // the clip colours of AMPLE Neon per family of the arrangement (notes, audio, voice, generated, effects, other); AMPLE Dark keeps the arrangement's own
    private static readonly (Brush Fill, Pen Edge)[] NeonFamilies =
    [
        NeonFamily(0x9B, 0x3D, 0xE0),   // notes: violet
        NeonFamily(0x1F, 0xA8, 0x9E),   // audio: teal
        NeonFamily(0xD6, 0x22, 0x8C),   // voice: hot pink
        NeonFamily(0xE0, 0x7A, 0x2D),   // generated: orange
        NeonFamily(0x22, 0xA6, 0xC8),   // effects: cyan
        NeonFamily(0x6F, 0x5F, 0x94),   // other: muted violet
    ];

    /// <summary>Gives the fill and the edge of a clip of a block type in the current theme.</summary>
    /// <param name="type">The block type.</param>
    /// <returns>The fill and the edge.</returns>
    internal static (Brush Fill, Pen Edge) ClipColours(string type) =>
        StudioTheme.Current == StudioTheme.Neon ? NeonFamilies[TimelineView.FamilyOf(type)] : TimelineView.ClipColours(type);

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

    // the colour of a line in AMPLE Metal: the tint of its take or of its only sound, else that of the group of its take, else of the first of its blocks that is in one
    private Color? LineColour(PlaylistLine line)
    {
        if (groupColours.TintOf(line.TakeBlock) is { } tint) return tint;
        if (PartsOf(line).Count <= 1)
        {
            foreach (string block in line.Blocks) if (groupColours.TintOf(block) is { } own) return own;
        }

        if (groupColours.OfBlock(line.TakeBlock) is { } take) return take;
        foreach (string block in line.Blocks) if (groupColours.OfBlock(block) is { } found) return found;
        return null;
    }

    // the block whose tint is the colour of a line, as LineColour reads it; the sound itself when none has one
    private string ColouredBlock(PlaylistLine line)
    {
        bool Tinted(string? block) => BlockTints.NameOf(pendingDoc?.Blocks.FirstOrDefault(b => b.Name == block)?.Parameters.LastOrDefault(p => p.Name == "tint")?.Value).Length > 0;
        if (line.TakeBlock is { } take && (Tinted(take) || PartsOf(line).Count > 1)) return take;
        return line.Blocks.FirstOrDefault(Tinted) ?? line.NameBlock;
    }

    // the colour of a block in AMPLE Metal: that of its group or its line, else that of its kind
    private Color BlockColour(string block, PlaylistLine? line)
    {
        if (groupColours.OfBlock(block) is { } own) return own;
        if (line is not null && LineColour(line) is { } lines) return lines;
        return TimelineView.FamilyOf(types.GetValueOrDefault(block) ?? string.Empty) switch
        {
            0 => GroupColours.At(0),
            1 => GroupColours.At(6),
            2 => GroupColours.At(1),
            3 => GroupColours.At(3),
            4 => GroupColours.At(8),
            _ => Color.FromRgb(0x94, 0x8E, 0xA0),
        };
    }

    // the colour of a clip in AMPLE Metal: the tint of its block or of the instrument that plays it comes first
    private Color ClipColour(PlaylistClip clip, PlaylistLine line) => groupColours.TintOf(clip.Block) ?? groupColours.TintOf(clip.Source) ?? BlockColour(clip.Block, line);

    /// <summary>The colour of the clips of a sound, as its line shows it.</summary>
    /// <param name="block">The block of the clip.</param>
    /// <param name="source">The block that is heard.</param>
    /// <returns>The colour.</returns>
    internal Color ColourOfClip(string block, string source) => groupColours.TintOf(block) ?? groupColours.TintOf(source)
        ?? BlockColour(block, layout.Lines.FirstOrDefault(l => l.Clips.Any(c => c.Block == block && c.Source == source)));

    // the fill of a bar of a block: in AMPLE Metal the body of a clip in its colour
    private Brush BarFill(string block, PlaylistLine? line) =>
        StudioMaterials.On ? StudioMaterials.ClipBody(StudioMaterials.Mix(BlockColour(block, line), Colors.White, 0.1)) : ClipColours(types.GetValueOrDefault(block) ?? string.Empty).Fill;

    private static (Brush Fill, Pen Edge) NeonFamily(byte r, byte g, byte b) =>
        (Frozen(Color.FromRgb(r, g, b)), FrozenPen(Color.FromRgb((byte)Math.Min(255, r + 60), (byte)Math.Min(255, g + 60), (byte)Math.Min(255, b + 60)), 1));

    // what the view was given, and what it made of it (only while it is shown: a song is derived when the view is visible and the song changed)
    private AmpleDocument? pendingDoc;
    private SpecData? pendingSpec;
    private IReadOnlyList<BoardGroup> pendingGroups = [];
    private bool stale;
    private PlaylistLayout layout = PlaylistLayout.Empty;
    private Dictionary<string, string> types = new(StringComparer.Ordinal);
    private List<SongSection> sections = [];
    private List<Row> rows = [];
    private BarAxis axis = new(null);
    private double tempo = 120;

    private readonly HashSet<string> open = new(StringComparer.Ordinal);    // the lines whose chain is open (by the block the line is named after: it survives a re-derive)
    private readonly HashSet<string> muted = new(StringComparer.Ordinal);   // preview only, by the same key
    private readonly HashSet<string> soloed = new(StringComparer.Ordinal);

    private double barWidth = 24;
    private double scrollBars;   // in measures (BarAxis), which are bars in a song with one meter
    private double scrollY;
    private double? playBar;
    private LoopRange? loop;
    private LoopRange? loopDraft;
    private double? rulerPress;
    private string? playingBlock;
    private WavePyramid? masterWave;
    private double waveTempo = 120;
    private StreamGeometry? masterShape;
    private StreamGeometry? freshShape;
    private double solidPart = 1, readPart = 1;   // how far the master was read before the last part came, and now
    private SolidColorBrush? freshFill;
    private (Rect Box, int Level, double Scroll, double Width, double Solid, double Read) masterShapeKey;

    private string? selectedLine;     // the key of the chosen line
    private (string Block, int Index)? selectedClip;
    private (string Line, double At)? gap;   // where the chosen clip was that was deleted or cut: nothing is chosen, the arrows begin there
    private Drag? dragging;
    private long heldRevision;       // the text at the press of a drag or a sweep (TextRevision)
    private bool keyboardUsed;

    /// <summary>Initializes a new instance of the <see cref="PlaylistView"/> class.</summary>
    public PlaylistView()
    {
        AddVisualChild(groupLevels);
        AddVisualChild(head);
        Loaded += (_, _) => { ManyLines.Changed += ManyChanged; if (many != (ManyLines.Choice, ManyLines.From)) ManyChanged(); };
        Unloaded += (_, _) => ManyLines.Changed -= ManyChanged;
        Focusable = true;
        ClipToBounds = true;
        FocusVisualStyle = null;
        IsVisibleChanged += (_, e) => { if (e.NewValue is true && stale) Derive(); };
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) FollowLineHeight(RulerHeight); };
    }

    /// <summary>
    /// A part was moved or resized: block, part index, new start bar, new length and whether it was moved (else an edge was dragged).
    /// Raised once, when the drag ends or a key moved it.
    /// </summary>
    public event Action<string, int, int, int, bool>? PartChanged;

    /// <summary>Delete on a chosen clip: the block and the index of its part.</summary>
    public event Action<string, int>? PartRemoveRequested;

    /// <summary>A clip asks for its exact timing (double click, Enter).</summary>
    public event Action<string, int>? TimingRequested;

    /// <summary>A clip is split at a bar: the block, its part and the first bar of the second piece.</summary>
    public event Action<string, int, int>? ClipSplitRequested;

    /// <summary>A clip is copied to the bars right after it.</summary>
    public event Action<string, int>? ClipCopyRequested;

    /// <summary>A block is played on its own (Ctrl+Enter on a clip, the clip menu).</summary>
    public event Action<string>? ClipPlayRequested;

    /// <summary>The sections of the song change: the edit of the text.</summary>
    public event Action<Func<string, SongEditResult>>? SectionsEdited;

    /// <summary>The ruler was clicked: play from this bar (1-based, with a fraction).</summary>
    public event Action<double>? SeekRequested;

    /// <summary>The loop range was set on the ruler, or cleared (null).</summary>
    public event Action<LoopRange?>? LoopChanged;

    /// <summary>A block is shown in the source (double click on a block of an open chain, Shift+Enter).</summary>
    public event Action<string>? BlockOpened;

    /// <summary>A loose block should play into the mixer: its name.</summary>
    public event Action<string>? ConnectRequested;

    private (string State, IReadOnlyDictionary<string, double> Levels)? stateOverlay;

    /// <summary>Shows a state of the game score on the lines (plan L2): a line whose layers are all silent in it is dimmed, the others show their level.</summary>
    /// <param name="state">The state, or null to show none.</param>
    /// <param name="levelsByBlock">The level of each layer's block in that state.</param>
    public void SetStateOverlay(string? state, IReadOnlyDictionary<string, double>? levelsByBlock)
    {
        stateOverlay = state is not null && levelsByBlock is not null ? (state, levelsByBlock) : null;
        InvalidateVisual();
    }

    // the level of a line in the shown state: the highest level of the layers whose block is on the line (null when no layer is)
    private double? StateLevel(PlaylistLine line)
    {
        if (stateOverlay is not { } o) return null;
        double? best = null;
        foreach (string block in line.Blocks.Concat(line.Sources.SelectMany(s => s.Pre)))
        {
            if (o.Levels.TryGetValue(block, out double level)) best = Math.Max(best ?? 0, level);
        }

        return best;
    }

    /// <summary>Raised to open the States of the project's game score (plan L2).</summary>
    public event Action? StatesRequested;

    /// <summary>Gets or sets whether the project has a game score (the menu offers its States then).</summary>
    public Func<bool>? HasGameScore { get; set; }

    /// <summary>The chosen block changed (the clip's block, or the block a line is named after).</summary>
    public event Action<string?>? SelectionChanged;

    /// <summary>A line is renamed: the block the name is kept on and the new name (null: the computed name again).</summary>
    public event Action<string, string?>? LineNameChanged;

    /// <summary>A line gets a name and a colour: the block the name is kept on, the name (null: the computed one), whether the name changed, the block with the colour, and its tint or null.</summary>
    public event Action<string, string?, bool, string, string?>? LineStyled;

    /// <summary>The marks of the lines (M and S) changed: by hand (true), or because the song was read again and has other lines (false).</summary>
    public event Action<bool>? MarksChanged;

    /// <summary>The mute and solo preview is asked to play: the ids of the muted lines and of the soloed lines.</summary>
    public event Action<IReadOnlySet<string>, IReadOnlySet<string>>? PreviewRequested;

    /// <summary>A new effect goes after a block (the line's chain grows): the block and the effect type.</summary>
    public event Action<string, string>? ChainInsertRequested;

    /// <summary>An effect is taken out of its chain (what read it reads what it read).</summary>
    public event Action<string>? ChainRemoveRequested;

    /// <summary>Raised to copy the blocks of a line, by the id of the line.</summary>
    public event Action<string>? LineCopyRequested;

    /// <summary>Raised to paste copied blocks; true opens the window Paste special.</summary>
    public event Action<bool>? BlocksPasteRequested;

    /// <summary>A step of a chain moves one place: the id of the line, the block, and true for towards the source.</summary>
    public event Action<string, string, bool>? ChainMoveRequested;

    /// <summary>A block is switched on (true) or off, as the power switch of its card.</summary>
    public event Action<string, bool>? BlockSwitchRequested;

    /// <summary>A block without a placement asks for one (it plays the whole song until then).</summary>
    public event Action<string>? PlaceRequested;

    /// <summary>A new line is asked for: the source type.</summary>
    public event Action<string>? LineAddRequested;

    /// <summary>A line is removed with its own blocks: the id of the line.</summary>
    public event Action<string>? LineRemoveRequested;

    /// <summary>A line moves one place: its id and true for up.</summary>
    public event Action<string, bool>? LineMoveRequested;

    /// <summary>A line goes into a group of the board: its id, the group id (null for a new group or none) and the title of a new group (null for none).</summary>
    public event Action<string, string?, string?>? LineGroupRequested;

    /// <summary>A clip moves to another line: what it is, and the bus or the block it goes to.</summary>
    public event Action<ClipMove>? ClipMoveToLineRequested;

    /// <summary>A clip is made or pasted on a line: the block placed there, the first bar and the bars.</summary>
    public event Action<string, int, int>? ClipAddRequested;

    private CopiedClip? copiedClip;

    // what was copied stays as it was; Last is the clip of the last paste, which is taken only while it is there, so Undo of a paste goes back to the copy itself
    private sealed record CopiedClip(string Block, int Part, double Length, string Song, double Start, bool Cut, (string Song, int Part, double Start)? Last = null);

    /// <summary>Gets or sets the text of the song as it is now: what a copied clip is taken from.</summary>
    internal Func<string>? SongText { get; set; }

    /// <summary>Occurs when a copied or cut clip is pasted: the block, the bar, the song at the copy, the part in it, and whether that clip is gone (clip.paste).</summary>
    public event Action<string, int, string, int, bool>? ClipPasteRequested;

    /// <summary>A line is routed into another bus: the id of the line and the bus.</summary>
    public event Action<string, string>? RerouteRequested;

    /// <summary>The key input of a block is driven by another block (a sidechain), or by none (null).</summary>
    public event Action<string, string?>? SidechainRequested;

    /// <summary>Raised to send a line to a bus or send block as well (its route stays).</summary>
    public event Action<string, string>? SendRequested;

    /// <summary>Gets whether the routing gutter is shown.</summary>
    public bool RoutingShown => routing;

    /// <summary>Shows or hides the routing gutter (view state, not saved).</summary>
    /// <param name="on">True to show it.</param>
    public void ShowRouting(bool on)
    {
        if (routing == on) return;
        routing = on;
        ClampScroll();
        UpdateStatus();
        InvalidateVisual();
    }

    private (PlaylistLine Line, Point To)? cableDrag;

    private static Rect RoutingRect => new(NameWidth - 84, SectionHeight + 3, 78, BarsHeight - SectionHeight - 6);

    private static readonly Pen CablePen = FrozenPen(StudioTheme.Rgb(0x5F, 0xB3, 0xFF), 1.5);
    private static readonly Pen KeyPen = DashedPen(StudioTheme.Rgb(0xE5, 0xA0, 0x00));
    private static readonly Pen SendPen = DashedPen(StudioTheme.Rgb(0x2E, 0xE6, 0xD6));
    private static readonly Brush PortBrush = Frozen(StudioTheme.Rgb(0x5F, 0xB3, 0xFF));

    // the buses the gutter shows a column for: the ones the lines play into, the final bus right-most
    private List<string> GutterBuses() => [.. layout.Terminals.Concat(layout.Lines.Select(l => l.Terminal).OfType<string>()).Distinct(StringComparer.Ordinal).Take(5)];

    private double BusX(int k) => HeaderWidth - 14 - (k * 20);

    private static double PortX => NameWidth + 12;

    private string? BusAt(double x)
    {
        List<string> buses = GutterBuses();
        for (int k = 0; k < buses.Count; k++) if (Math.Abs(x - BusX(k)) <= 9) return buses[k];
        return null;
    }

    private double? LineY(string? lineId)
    {
        Row? row = rows.FirstOrDefault(r => r.Kind is RowKind.Line or RowKind.Group && r.Line?.Id == lineId);
        return row is null ? null : RowTop(row) + (row.Height / 2);
    }

    // the gutter: a port per line, a cable into the column of its bus with the input, and dashed keys (orange) and sends (cyan) between lines
    private void DrawGutter(DrawingContext dc, double h, double dpi)
    {
        dc.PushClip(new RectangleGeometry(new Rect(NameWidth, 0, GutterWidth, h)));
        dc.DrawRectangle(RulerBack, null, new Rect(NameWidth, 0, GutterWidth, RulerHeight));
        dc.DrawText(Text("Routing", SmallFace, 10, Muted, dpi, GutterWidth - 8), new Point(NameWidth + 6, 1));
        dc.DrawLine(Divider, new Point(NameWidth + 0.5, 0), new Point(NameWidth + 0.5, h));
        List<string> buses = GutterBuses();
        dc.PushClip(new RectangleGeometry(new Rect(NameWidth, RulerHeight, GutterWidth, Math.Max(0, h - RulerHeight))));
        for (int k = 0; k < buses.Count; k++)
        {
            List<double> ys = [.. layout.Lines.Where(l => l.Terminal == buses[k]).Select(l => LineY(l.Id)).OfType<double>()];
            double x = BusX(k), top = ys.Count > 0 ? ys.Min() - 10 : RulerHeight + 4, bottom = ys.Count > 0 ? ys.Max() + 10 : RulerHeight + 24;
            dc.DrawRoundedRectangle(BusAt(cableDrag?.To.X ?? -100) == buses[k] ? Accent : ButtonBack, CablePen, new Rect(x - 4, top, 8, bottom - top), 3, 3);
        }

        foreach (PlaylistLine line in layout.Lines)
        {
            if (LineY(line.Id) is not { } y || y < RulerHeight - 20 || y > h + 20) continue;
            int k = line.Terminal is { } t ? buses.IndexOf(t) : -1;
            if (k >= 0)
            {
                dc.DrawLine(CablePen, new Point(PortX, y), new Point(BusX(k) - 4, y));
                if (line.Input is { } input) dc.DrawText(Text(input, SmallFace, 9.5, Muted, dpi, 40), new Point(PortX + 8, y - 13));
            }

            dc.DrawEllipse(PortBrush, null, new Point(PortX, y), 4, 4);
        }

        foreach (PlaylistLink link in layout.Links.Where(l => l.Kind is "key" or "send"))
        {
            if (LineY(link.FromLine) is not { } y1 || LineY(link.ToLine) is not { } y2 || link.FromLine == link.ToLine) continue;
            StreamGeometry curve = new();
            using (StreamGeometryContext g = curve.Open())
            {
                g.BeginFigure(new Point(PortX, y1), false, false);
                g.BezierTo(new Point(PortX + 46, y1), new Point(PortX + 46, y2), new Point(PortX + 4, y2), true, false);
            }

            curve.Freeze();
            dc.DrawGeometry(null, link.Kind == "key" ? KeyPen : SendPen, curve);
        }

        if (cableDrag is { } drag && LineY(drag.Line.Id) is { } from) dc.DrawLine(SelectedPen, new Point(PortX, from), drag.To);
        dc.Pop();
        for (int k = 0; k < buses.Count; k++)
        {
            FormattedText name = Text(buses[k], SmallFace, 9.5, TextBrush, dpi, 60);
            dc.PushTransform(new RotateTransform(-90, BusX(k), RulerHeight - 2));
            dc.DrawText(name, new Point(BusX(k), RulerHeight - 2 - (name.Height / 2)));
            dc.Pop();
        }

        dc.Pop();
    }

    // the menu items of the routing of a line: the buses it can play into, and a sidechain key for each step of its chain that has one
    /// <summary>The routing of the line a block is on, for the menu of its strip in the mixer.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The items, or none when it is on no line.</returns>
    internal IReadOnlyList<MenuItem> RoutingOf(string block)
    {
        Derive();   // the lines may be those of an older text while the view is not shown
        return layout.Lines.FirstOrDefault(l => l.Blocks.Contains(block)) is { } line ? [.. RoutingItems(line).OfType<MenuItem>().SkipLast(1)] : [];
    }

    private IEnumerable<object> RoutingItems(PlaylistLine line)
    {
        MenuItem route = new() { Header = "Route into" };
        if (pendingDoc is { } doc)
        {
            foreach (string bus in PlaylistChoices.Targets(doc, line))
            {
                route.Items.Add(Item(bus, string.Empty, bus != line.Terminal, () => RerouteRequested?.Invoke(line.Id, bus)));
            }
        }

        route.IsEnabled = route.Items.Count > 0;
        yield return route;
        MenuItem send = new() { Header = "Add a send to" };
        if (pendingDoc is { } sending)
        {
            foreach (string target in PlaylistChoices.SendTargets(sending, line))
            {
                send.Items.Add(Item(target, string.Empty, line.TakeBlock is not null, () => SendRequested?.Invoke(line.Id, target)));
            }
        }

        send.IsEnabled = send.Items.Count > 0;
        yield return send;
        foreach (string step in line.Chain.Where(b => types.TryGetValue(b, out string? type) && KeyEdits.Has(pendingSpec?.Templates.GetValueOrDefault(type))))
        {
            MenuItem key = new() { Header = "Sidechain key of " + step };
            foreach (PlaylistLine other in layout.Lines.Where(l => l.Id != line.Id && l.TakeBlock is not null))
            {
                key.Items.Add(Item("From " + other.Name, string.Empty, true, () => SidechainRequested?.Invoke(step, other.TakeBlock)));
            }

            key.Items.Add(Item("No key", string.Empty, true, () => SidechainRequested?.Invoke(step, null)));
            yield return key;
        }

        yield return Item(routing ? "Hide the routing" : "Show the routing", string.Empty, true, () => ShowRouting(!routing));
    }   // what Ctrl+C keeps (view state: the length of the clip)

    /// <summary>Gets the block of the chosen row of an open chain, or null.</summary>
    public string? SelectedStep { get; private set; }

    private HashSet<string> switchedOff = new HashSet<string>(StringComparer.Ordinal);
    private IReadOnlyList<string> effectTypes = [];
    private IReadOnlyList<string> sourceTypes = [];
    private SpecData? effectSpec;

    /// <summary>Gets the lines as the view shows them (for a test and a picture).</summary>
    public PlaylistLayout Layout => layout;

    /// <summary>Gets the sections the view shows.</summary>
    public IReadOnlyList<SongSection> Sections => sections;

    /// <summary>Gets the loop range that is set, or null.</summary>
    public LoopRange? Loop => loop;

    /// <summary>Gets the ids of the muted lines (preview only).</summary>
    public IReadOnlySet<string> MutedLines => IdsOf(muted);

    /// <summary>Gets the ids of the soloed lines (preview only).</summary>
    public IReadOnlySet<string> SoloedLines => IdsOf(soloed);

    /// <summary>Gets whether a mute or a solo is on.</summary>
    public bool PreviewOn => MutedLines.Count > 0 || SoloedLines.Count > 0;

    /// <summary>Gets the id of the chosen line, or null.</summary>
    public string? SelectedLineId => LineByKey(selectedLine)?.Id;

    /// <summary>Gives the view a song (after every check). Nothing is worked out until the view is shown.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">Its templates.</param>
    /// <param name="groups">The groups of the board.</param>
    public void Show(AmpleDocument doc, SpecData spec, IReadOnlyList<BoardGroup> groups)
    {
        pendingDoc = doc ?? throw new ArgumentNullException(nameof(doc));
        pendingSpec = spec ?? throw new ArgumentNullException(nameof(spec));
        pendingGroups = groups ?? [];
        stale = true;
        if (IsVisible || muted.Count + soloed.Count > 0) Derive();   // a line that is silent stays so when the inputs of its bus move
    }

    /// <summary>Works the lines out now (the view does this itself when it is shown; a test and a picture call it).</summary>
    public void Derive()
    {
        if (pendingDoc is not { } doc || pendingSpec is not { } spec) return;
        stale = false;
        layout = PlaylistModel.Derive(doc, spec, pendingGroups, PlaylistViewLines.Read(doc.Lines));
        if (!ReferenceEquals(spec, effectSpec)) (effectSpec, effectTypes, sourceTypes) = (spec, PlaylistChoices.EffectTypes(spec), PlaylistChoices.SourceTypes(spec));
        switchedOff = doc.Blocks.Where(b => b.Flags.Contains("disabled") || b.Parameters.Any(p => p.Name == "enabled" && p.Value.Trim() is "off" or "false"))
            .Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
        types = doc.Blocks.GroupBy(b => b.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Type, StringComparer.Ordinal);
        sections = SongSections.Read(doc.Lines);
        flags.Show(SongMarkers.Read(doc.Lines));
        ReadSilence(doc);
        if (!Equals(axis.Project, doc.Project))
        {
            axis = new BarAxis(doc.Project);
            clipShapes.Clear();   // the same clip can lie on other times now
            fileShapes.Clear();
            masterShape = null;
        }

        tempo = doc.Project?.Tempo is { } t and > 0 ? t : 120;
        HashSet<string> keys = [.. layout.Lines.Select(LineKey)];
        open.IntersectWith(keys);
        bool marked = muted.Count + soloed.Count > 0;
        muted.IntersectWith(keys);
        soloed.IntersectWith(keys);
        if (selectedLine is not null && !keys.Contains(selectedLine)) selectedLine = null;
        if (selectedClip is { } c && !layout.Lines.Any(l => l.Clips.Any(x => x.Block == c.Block && x.Index == c.Index && !x.Implicit))) selectedClip = null;
        // a clip is held by its block and its number, which can be another clip in the song that was read now
        if (dragging is { } d && !layout.Lines.Any(l => l.Clips.Any(x => IsHeld(x, d)))) LoseClip();
        FitSongOnce();
        FollowMany(keys);
        BuildRows();
        FindWantedCurve();
        ClampScroll();
        UpdateStatus();
        InvalidateVisual();
        if (marked) MarksChanged?.Invoke(false);
    }

    /// <summary>Gives the master row the waveform of the song that was built (the empty block name), and the tempo it was built at.</summary>
    /// <param name="peaks">The waveform by block name.</param>
    /// <param name="builtTempo">The tempo of the build.</param>
    public void SetWaveforms(IReadOnlyDictionary<string, WavePeaks> peaks, double builtTempo)
    {
        ArgumentNullException.ThrowIfNull(peaks);
        masterWave = peaks.TryGetValue(string.Empty, out WavePeaks? master) && master.Columns >= 2 ? new WavePyramid(master) : null;
        clipWaves.Clear();
        clipShapes.Clear();
        foreach ((string block, WavePeaks p) in peaks)
        {
            if (block.Length > 0 && p.Columns >= 2) clipWaves[block] = new WavePyramid(p);
        }

        // the part that is new since the last call fades in: a take that is still being read grows softly instead of in hard steps
        double read = master?.ReadPart ?? 1;
        solidPart = masterWave is null || read < readPart ? 0 : readPart;
        readPart = masterWave is null ? 1 : read;
        if (readPart > solidPart)
        {
            freshFill = ((SolidColorBrush)WaveFill).Clone();
            freshFill.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300)) { FillBehavior = FillBehavior.HoldEnd });
        }

        waveTempo = builtTempo > 0 && double.IsFinite(builtTempo) ? builtTempo : 120;
        masterShape = null;
        InvalidateVisual();
    }

    // the playhead on its own layer, drawn over the rows
    private readonly DrawingVisual head = new();

    /// <inheritdoc/>
    protected override int VisualChildrenCount => 2;

    /// <inheritdoc/>
    protected override Visual GetVisualChild(int index) => index == 0 ? groupLevels : index == 1 ? head : throw new ArgumentOutOfRangeException(nameof(index));

    private readonly HeadGrab grab = new();

    private double? HeadX => playBar is { } now ? BarX(now - 1) : null;

    private bool OnHead(Point at) => HeadGrab.Over(at, HeadX, HeaderWidth, SectionHeight, BarsHeight);

    private void DrawHead()
    {
        using DrawingContext dc = head.RenderOpen();
        double w = ActualWidth, h = ActualHeight;
        if ((grab.Bar ?? playBar) is not { } now || w <= 0 || h <= 0) return;
        double x = BarX(now - 1);
        if (x < HeaderWidth || x > w) return;
        dc.DrawLine(PlayheadPen, new Point(x, BarsHeight), new Point(x, h));
        HeadGrab.DrawMark(dc, TextBrush, x, BarsHeight);
    }

    /// <summary>Sets the bar that plays now (1-based, with a fraction), or null.</summary>
    /// <param name="bar">The bar.</param>
    public void SetPlayBar(double? bar)
    {
        if (playBar is null && bar is null) return;
        playBar = bar;
        DrawHead();   // only the playhead layer: a full render of every row and the waveform on each tick made the Studio lag
        FollowSounding();
        if (bar is null) ShowGroupLevels();
    }

    /// <summary>Sets or clears the loop range without raising <see cref="LoopChanged"/>.</summary>
    /// <param name="range">The range, or null.</param>
    public void SetLoop(LoopRange? range)
    {
        loop = range;
        InvalidateVisual();
    }

    /// <summary>Shows which block plays on its own now (a soloed line, the preview mix), or null.</summary>
    /// <param name="block">The block.</param>
    public void SetSoloBlock(string? block)
    {
        if (playingBlock == block) return;
        playingBlock = block;
        InvalidateVisual();
    }

    /// <summary>Mutes or unmutes a line (preview only).</summary>
    /// <param name="lineId">The id of the line.</param>
    public void ToggleMute(string lineId) => Toggle(muted, lineId);

    /// <summary>Solos a line or takes its solo away (preview only).</summary>
    /// <param name="lineId">The id of the line.</param>
    public void ToggleSolo(string lineId) => Toggle(soloed, lineId);

    /// <summary>Takes every mute and solo away.</summary>
    public void ClearPreview()
    {
        bool marked = muted.Count + soloed.Count > 0;
        muted.Clear();
        soloed.Clear();
        UpdateStatus();
        Refold();
        InvalidateVisual();
        if (marked) MarksChanged?.Invoke(true);
    }

    /// <summary>Whether the view was given this song; right after a check it still has the one before.</summary>
    /// <param name="doc">The song.</param>
    /// <returns>True when it was.</returns>
    internal bool Has(AmpleDocument doc) => ReferenceEquals(pendingDoc, doc);

    /// <summary>Works the lines out when the song changed since; for who asks while the view is not shown.</summary>
    internal void DeriveIfStale()
    {
        if (stale) Derive();
    }

    /// <summary>Opens or closes the chain of a line.</summary>
    /// <param name="lineId">The id of the line.</param>
    public void ToggleChain(string lineId)
    {
        if (layout.Lines.FirstOrDefault(l => l.Id == lineId) is not { } line) return;
        string key = LineKey(line);
        if (!open.Remove(key)) open.Add(key);
        BuildRows();
        ClampScroll();
        InvalidateVisual();
    }

    /// <summary>Opens the chain of every line (a picture).</summary>
    public void OpenAllChains()
    {
        foreach (PlaylistLine line in layout.Lines) open.Add(LineKey(line));
        BuildRows();
        InvalidateVisual();
    }

    private void Toggle(HashSet<string> set, string lineId)
    {
        if (layout.Lines.FirstOrDefault(l => l.Id == lineId) is not { } line) return;
        string key = LineKey(line);
        if (!set.Remove(key)) set.Add(key);
        UpdateStatus();
        if (ReferenceEquals(set, soloed)) Refold();
        InvalidateVisual();
        MarksChanged?.Invoke(true);
    }

    internal static string LineKey(PlaylistLine line) => line.NameBlock.Length > 0 ? line.NameBlock : line.Id;

    private PlaylistLine? LineByKey(string? key) => key is null ? null : layout.Lines.FirstOrDefault(l => LineKey(l) == key);

    private HashSet<string> IdsOf(HashSet<string> keys) => [.. layout.Lines.Where(l => keys.Contains(LineKey(l))).Select(l => l.Id)];

    // the rows in the order they are drawn: per group a header and its lines (each with its open chain), then the tail, the master and the loose blocks
    private void BuildRows()
    {
        List<Row> list = [];
        Dictionary<string, PlaylistLine> byId = layout.Lines.ToDictionary(l => l.Id, StringComparer.Ordinal);
        if (StudioMaterials.On) list.AddRange(GroupedRows(byId));
        smallClips.Clear();
        foreach (PlaylistGroup group in StudioMaterials.On ? [] : ShownGroups())
        {
            string title = group.Title + (group.Custom ? group.Partial ? "  (board group, holds a part of a line)" : "  (board group)" : string.Empty);
            List<PlaylistLine> members = [.. group.Lines.Where(byId.ContainsKey).Select(id => byId[id])], seen = [.. members.Where(l => ShowsLine(group.Title, l))];
            if (seen.Count == 0 && HidesEmptyGroups) continue;
            list.Add(new Row(RowKind.Group, GroupHeight, null, null, title)
            {
                Key = group.Title,
                Members = members,
                Group = group.Custom ? pendingGroups.FirstOrDefault(g => g.Title == group.Title)?.Id : null,
                Count = group.Lines.Count,
                Partial = group.Partial,
            });
            foreach (PlaylistLine line in seen)
            {
                list.Add(new Row(RowKind.Line, LineHeight, line, null, line.Name));
                AddChain(list, line);
            }
        }

        if (layout.Terminals.Count > 0 || layout.Tail.Count > 0)
        {
            string chain = string.Join(" → ", layout.Terminals.Take(1).Concat(layout.Tail));
            list.Add(new Row(RowKind.Master, MasterHeight, null, layout.MixBlock, chain));
        }

        list.AddRange(MixRows());

        List<PlaylistLoose> unheard = [.. layout.Loose.Where(l => l.Reader is null)];
        if (unheard.Count > 0)
        {
            list.Add(new Row(RowKind.Group, GroupHeight, null, null, $"Loose blocks ({unheard.Count.ToString(CultureInfo.InvariantCulture)})"));
            foreach (PlaylistLoose l in unheard) list.Add(new Row(RowKind.Loose, SubHeight, null, l.Block, l.Reason));
        }

        double y = 0;
        for (int i = 0; i < list.Count; i++)
        {
            list[i] = list[i] with { Top = y };
            y += list[i].Height;
        }

        rows = list;
        builtLine = LineHeight;
    }

    // the blocks of a line whose chain is open
    private void AddChain(List<Row> list, PlaylistLine line)
    {
        if (!open.Contains(LineKey(line))) return;
        foreach (PlaylistSource s in line.Sources.Where(s => s.Block is not null)) list.Add(new Row(RowKind.Sub, SubHeight, line, s.Block, "source"));
        foreach (string step in line.NoteSides.SelectMany(n => n.Steps).Distinct(StringComparer.Ordinal)) list.Add(new Row(RowKind.Sub, SubHeight, line, step, "notes"));
        foreach (string block in line.Sources.SelectMany(s => s.Pre).Concat(line.Chain).Distinct(StringComparer.Ordinal)) list.Add(new Row(RowKind.Sub, SubHeight, line, block, "chain"));
        foreach (string lane in line.Lanes) list.Add(new Row(RowKind.Sub, SubHeight, line, lane, "lane"));
        list.AddRange(DetailRowsOf(line));
    }

    private double ContentHeight => rows.Count == 0 ? 0 : rows[^1].Top + rows[^1].Height;

    // under the ruler and above the minimap
    private double RoomForRows => Math.Max(0, ActualHeight - RulerHeight - (MinimapRect()?.Height ?? 0));

    private double RowTop(Row row) => RulerHeight + row.Top - scrollY;

    private Row? RowAt(double y)
    {
        if (y < RulerHeight) return null;
        double inner = y - RulerHeight + scrollY;
        foreach (Row r in rows) if (inner >= r.Top && inner < r.Top + r.Height) return r;
        return null;
    }

    private double BarX(double bar0) => HeaderWidth + ((axis.Measures(bar0) - scrollBars) * barWidth);

    private double BarAt(double x) => axis.BarAt(scrollBars + ((x - HeaderWidth) / barWidth));

    private int LastBar() => Math.Max(16, SongEnd());

    // the last bar of the song itself: the grid shows 16 bars at least, the master is as long as the song
    private int SongEnd() => Math.Max(1, Math.Max(layout.SongBars, sections.Select(s => s.Last).DefaultIfEmpty(1).Max()));

    /// <summary>Gets the bars the row of the master covers, for a test.</summary>
    internal int MasterBars => SongEnd();

    // the bars of a clip as drawn: the draft of a drag, else the clip
    private (double At, double Length) Placement(PlaylistClip clip) =>
        dragging is { Copy: false } d && d.Block == clip.Block && d.Index == clip.Index ? (d.At, d.Length) : (clip.Start, clip.Span);

    private Rect ClipRect(Row row, double at, double length)
    {
        double left = BarX(at - 1), right = BarX(at - 1 + length);
        if (StudioMaterials.On) return new Rect(left + 0.5, RowTop(row) + 1, Math.Max(2, right - left - 1), Math.Max(2, row.Height - 2));
        return new Rect(left + 1, RowTop(row) + 4, Math.Max(2, right - left - 2), row.Height - 8);
    }

    // the clip under a point and what a drag of it does
    private (PlaylistLine Line, PlaylistClip Clip, DragMode Mode)? ClipAt(Point p)
    {
        if (p.X < HeaderWidth || RowAt(p.Y) is not { Kind: RowKind.Line or RowKind.Part, Line: { } line } row) return null;
        // the end of a clip that flows into the next one lies under that one: it can be held there
        foreach (PlaylistClip next in line.Clips)
        {
            if (!ShowsClip(row, next) || FadeOf(line, next) is not (> 0 and var shared)) continue;
            Rect both = ClipRect(row, Placement(next).At, shared);
            if (both.Contains(p) && p.X >= both.Right - Math.Min(6, both.Width / 3)
                && line.Clips.Where(c => c.Block == next.Block && Placement(c).At < Placement(next).At).MaxBy(c => Placement(c).At) is { } under) return (line, under, DragMode.End);
        }

        for (int i = line.Clips.Count - 1; i >= 0; i--)
        {
            PlaylistClip clip = line.Clips[i];
            if (!ShowsClip(row, clip)) continue;
            (double at, double length) = Placement(clip);
            Rect box = ClipRect(row, at, length);
            if (!box.Contains(p)) continue;
            double edge = Math.Min(6, box.Width / 3);
            DragMode mode = clip.Implicit ? DragMode.None : p.X <= box.Left + edge ? DragMode.Start : p.X >= box.Right - edge ? DragMode.End : DragMode.Move;
            return (line, clip, mode);
        }

        return null;
    }

    private static Rect ToggleRect(double top) => StudioMaterials.On ? new(5, top + 4, 14, 16) : new(4, top + 9, 16, 18);

    private static Rect MuteRect(double top) => StudioMaterials.On ? new(NameWidth - 42, top + 4, 18, 16) : new(NameWidth - 50, top + 9, 20, 18);

    private static Rect SoloRect(double top) => StudioMaterials.On ? new(NameWidth - 21, top + 4, 18, 16) : new(NameWidth - 26, top + 9, 20, 18);

    // the corner above the line names: the preview banner and its buttons (hear it, clear) while a mute or solo is on
    private static Rect HearRect => new(NameWidth - 84, SectionHeight + 3, 40, BarsHeight - SectionHeight - 6);

    private static Rect ClearRect => new(NameWidth - 40, SectionHeight + 3, 34, BarsHeight - SectionHeight - 6);

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        TellBars();
        TellRows();
        DrawHead();
        ShowGroupLevels();
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.DrawRectangle(Back, null, new Rect(0, 0, w, h));
        double areaWidth = Math.Max(0, w - HeaderWidth), areaHeight = Math.Max(0, h - RulerHeight);
        HashSet<string> heard = [.. PlaylistPreview.Heard(layout.Lines, MutedLines, SoloedLines).Select(l => l.Id)];

        // the rows: backgrounds, bar lines, clips
        dc.PushClip(new RectangleGeometry(new Rect(HeaderWidth, RulerHeight, areaWidth, areaHeight)));
        int label = LabelStep();
        int firstBar = Math.Max(0, (int)Math.Floor(BarAt(HeaderWidth))), lastBar = (int)Math.Ceiling(BarAt(w)) + 1;
        foreach (Row row in rows)
        {
            double top = RowTop(row);
            if (top > h || top + row.Height < RulerHeight) continue;
            Brush? fill = row.Kind switch { RowKind.Group => GroupBack, RowKind.Sub or RowKind.Loose => SubBack, _ => null };
            if (fill is not null) dc.DrawRectangle(fill, null, new Rect(HeaderWidth, top, areaWidth, row.Height));
            if (StudioMaterials.On && row.Kind == RowKind.Group && GroupColour(row) is { } head) dc.DrawRectangle(StudioMaterials.Solid(head), null, new Rect(HeaderWidth, top, areaWidth, 1));
            DrawSmallClips(dc, row, w);
        }

        int lineStep = barWidth >= 6 ? 1 : label;
        for (int bar = firstBar - (firstBar % lineStep); bar <= lastBar; bar += lineStep)
        {
            double x = Math.Round(BarX(bar)) + 0.5;
            dc.DrawLine(BarLine, new Point(x, RulerHeight), new Point(x, h));
        }

        if ((loopDraft ?? loop) is { } shown)
        {
            double x1 = Math.Max(HeaderWidth, BarX(shown.Start - 1)), x2 = Math.Min(w, BarX(shown.End));
            if (x2 > x1) dc.DrawRectangle(LoopBand, null, new Rect(x1, RulerHeight, x2 - x1, areaHeight));
        }

        flags.DrawLines(dc, BarX, new Rect(HeaderWidth, RulerHeight, areaWidth, areaHeight));

        foreach (Row row in rows)
        {
            double top = RowTop(row);
            if (top > h || top + row.Height < RulerHeight) continue;
            switch (row.Kind)
            {
                case RowKind.Line or RowKind.Part when row.Line is { } line:
                    DrawClips(dc, row, line, w, dpi);
                    if (!heard.Contains(line.Id)) dc.DrawRectangle(SilentVeil, null, new Rect(HeaderWidth, top, areaWidth, row.Height));
                    if (StateLevel(line) is { } level && stateOverlay is { } shownState)
                    {
                        if (level <= 0) dc.DrawRectangle(SilentVeil, null, new Rect(HeaderWidth, top, areaWidth, row.Height));   // silent in the state
                        string mark = string.Create(CultureInfo.InvariantCulture, $"{shownState.State}: {level:0.##}");
                        dc.DrawText(Text(mark, SmallFace, 10, level > 0 ? TextBrush : Muted, dpi, 160), new Point(HeaderWidth + 4, top + 2));
                    }
                    // a line the preview leaves out
                    break;
                case RowKind.Sub when row.Line is { } line && row.Block is { } block:
                    DrawSubBar(dc, row, line, block, w, dpi);
                    break;
                case RowKind.Detail:
                    DrawDetail(dc, row, w, dpi);
                    break;
                case RowKind.Master:
                    DrawMaster(dc, row, w, dpi);
                    break;
            }
        }

        DrawNectar(dc, dpi);
        dc.Pop();

        DrawRuler(dc, w, dpi, label, firstBar, lastBar);
        DrawHeaders(dc, h, dpi, heard);
        if (routing) DrawGutter(dc, h, dpi);
        DrawMinimap(dc, w);
        dc.DrawLine(Divider, new Point(HeaderWidth - 0.5, 0), new Point(HeaderWidth - 0.5, h));
        dc.DrawLine(Divider, new Point(0, RulerHeight - 0.5), new Point(w, RulerHeight - 0.5));
        if (layout.Lines.Count == 0)
        {
            string empty = pendingDoc is null ? "The lines show once the song is read." : "No line: no block of this song reaches a bus or plays on its own.";
            dc.DrawText(Text(empty, SmallFace, 12, Muted, dpi, Math.Max(20, areaWidth - 24)), new Point(HeaderWidth + 12, RulerHeight + 12 + ContentHeight - scrollY));
        }

        if (ShotFocus.Shows(this) && keyboardUsed) dc.DrawRectangle(null, SelectedPen, new Rect(1, 1, Math.Max(0, w - 2), Math.Max(0, h - 2)));
    }

    private void DrawClips(DrawingContext dc, Row row, PlaylistLine line, double w, double dpi)
    {
        foreach (PlaylistClip clip in line.Clips)
        {
            if (!ShowsClip(row, clip)) continue;
            (double at, double length) = Placement(clip);
            Rect box = ClipRect(row, at, length);
            if (box.Right < HeaderWidth || box.Left > w) continue;
            (Brush fill, Pen edge) = ClipColours(types.GetValueOrDefault(clip.Block) ?? string.Empty);
            bool chosen = selectedClip is { } c && c.Block == clip.Block && c.Index == clip.Index;
            bool metal = StudioMaterials.On, headed = metal && box.Height >= 20;
            if (metal) StudioMaterials.Clip(dc, box, ClipColour(clip, line), chosen ? StudioMaterials.ChosenClip : clip.Implicit ? ImplicitEdge : null, clip.Implicit);
            else dc.DrawRoundedRectangle(clip.Implicit ? ImplicitFill : fill, chosen ? SelectedPen : clip.Implicit ? ImplicitEdge : edge, box, 4, 4);
            List<Rect> empty = EmptyPlaces(clip, box);
            foreach (Rect place in empty) dc.DrawRectangle(EmptyVeil, null, place);
            if (empty.Count > 0) dc.PushClip(WithNotes(box, empty));
            if (headed && NoteArtOf?.Invoke(clip.Block) is { } art) clipNotes.Draw(dc, clip.Block, art, (at, length), box, (HeaderWidth, w), barWidth, BarX, ClipColour(clip, line));
            if (empty.Count > 0) dc.Pop();   // the wave of its take goes on there: what rings out is heard
            bool waves = !(headed && NoteArtOf?.Invoke(clip.Block) is not null) && showClipWaves && box.Height >= (metal ? 20 : 24);
            bool waved = waves && (DrawFileWave(dc, line, clip, at, length, box, w)
                || (clipWaves.TryGetValue(clip.Block, out WavePyramid? wave) && DrawClipWave(dc, line, clip, at, length, box, wave, w)));
            DrawSilence(dc, clip, box, dpi);
            DrawFade(dc, row, line, clip, box);
            string name = clip.Name.Length > 0 ? clip.Name : clip.Block;
            if (clip.Implicit) name += " (whole song)";
            else if (clip.Auto && length == clip.Span) name += " (auto)";
            double left = Math.Max(box.Left, HeaderWidth) + 6, room = box.Right - 6 - left;
            if (metal && room >= 14) dc.DrawText(Text(name, SmallFace, 9.5, clip.Implicit ? StudioMaterials.LightInkBrush : StudioMaterials.DarkInkBrush, dpi, room), new Point(left, headed ? box.Top - 1.5 : box.Top + ((box.Height - 15) / 2)));
            else if (room >= 14) dc.DrawText(Text(name, SmallFace, 11.5, TextBrush, dpi, room), new Point(left, waved ? box.Top : box.Top + ((box.Height - 16) / 2)));   // over its wave: at the top
        }
    }

    // the waveforms of the blocks of the built song, for their clips (FL): a placed block's take starts at its first clip (TimelineView.ClipWaveSpan)
    private readonly Dictionary<string, WavePyramid> clipWaves = new(StringComparer.Ordinal);
    private readonly Dictionary<(string, double, double, Rect, int), StreamGeometry> clipShapes = [];
    private bool showClipWaves = true;

    /// <summary>Shows or hides the waveforms in the clips (the master row keeps its own).</summary>
    /// <param name="shown">True to show them.</param>
    public void ShowClipWaves(bool shown)
    {
        showClipWaves = shown;
        InvalidateVisual();
    }

    /// <summary>The seconds of its block's take that a clip shows: from the clip's bar, counted from the first clip of the block (where its take starts).</summary>
    internal static (double From, double To) ClipWaveSeconds(PlaylistLine line, PlaylistClip clip, double at, double length, double barSeconds) =>
        TimelineView.ClipWaveSpan(at, length, TakeStart(line, clip), barSeconds);

    // the bar where the take of a clip's block starts
    private static int TakeStart(PlaylistLine line, PlaylistClip clip)
    {
        if (clip.Fine) return line.Clips.Where(c => c.Block == clip.Block).Min(c => c.At);
        int takeStart = clip.Implicit ? 1 : int.MaxValue;
        if (!clip.Implicit)
        {
            foreach (PlaylistClip other in line.Clips)
            {
                if (other.Block == clip.Block && !other.Implicit) takeStart = Math.Min(takeStart, other.At);
            }
        }

        return takeStart == int.MaxValue ? 1 : takeStart;
    }

    private bool DrawClipWave(DrawingContext dc, PlaylistLine line, PlaylistClip clip, double at, double length, Rect box, WavePyramid wave, double width)
    {
        double head = StudioMaterials.On ? StudioSizes.ClipHead + 1 : 14;
        Rect inner = new(box.Left + 1, box.Top + head, Math.Max(1, box.Width - 2), Math.Max(4, box.Height - head - 2));
        (double from, double to) = axis.Changes
            ? axis.TakeSpan(at, length, TakeStart(line, clip))
            : ClipWaveSeconds(line, clip, at, length, axis.BeatsIn(0) * 60 / waveTempo);
        double left = Math.Max(inner.Left, HeaderWidth), right = Math.Min(inner.Right, width);
        if (right - left < 2 || to <= from || to <= 0 || from >= wave.Seconds) return false;
        int level = wave.LevelFor(to - from, inner.Width);
        (string, double, double, Rect, int) key = (clip.Block, from, to, inner, level);
        if (!clipShapes.TryGetValue(key, out StreamGeometry? shape))
        {
            if (clipShapes.Count > 512) clipShapes.Clear();   // zooming and scrolling make new boxes: start again instead of growing
            shape = TimelineView.ClipShape(wave, level, from, to, inner, left, right, axis.MapOf(this, TakeStart(line, clip), 0));
            clipShapes[key] = shape;
        }

        (Brush fill, Pen outline) = WaveColors.For(clip.Block);
        dc.DrawGeometry(fill, outline, shape);
        return true;
    }

    // a block of an open chain: a thin bar over the bars of its line's clips
    private void DrawSubBar(DrawingContext dc, Row row, PlaylistLine line, string block, double w, double dpi)
    {
        if (line.Clips.Count == 0) return;
        int from = line.Clips.Min(c => c.At), to = line.Clips.Max(c => c.At + c.Length - 1);
        double top = RowTop(row);
        Rect bar = new(BarX(from - 1) + 1, top + 7, Math.Max(2, BarX(to) - BarX(from - 1) - 2), row.Height - 14);
        if (bar.Right < HeaderWidth || bar.Left > w) return;
        if (row.Text == "lane" && controlCurves.TryGetValue(block, out ControlLine? curve))
        {
            // a control lane: the curve of its latest take over the whole song (one point a pixel column)
            double secondsPerBar = axis.BeatsIn(0) * 60 / controlTempo;
            IReadOnlyList<Point> points = axis.Changes
                ? curve.Points(axis, BarX, BarAt, HeaderWidth, w, top + 2, row.Height - 4)
                : curve.Points(BarX(0), barWidth, secondsPerBar, HeaderWidth, w, top + 2, row.Height - 4);
            if (points.Count >= 2)
            {
                StreamGeometry shape = new();
                using (StreamGeometryContext g = shape.Open())
                {
                    g.BeginFigure(points[0], false, false);
                    g.PolyLineTo([.. points.Skip(1)], true, true);
                }

                shape.Freeze();
                dc.DrawGeometry(null, SendPen, shape);
                return;
            }
        }

        Brush fill = BarFill(block, line);
        dc.DrawRoundedRectangle(fill, block == SelectedBlock ? SelectedPen : null, bar, 3, 3);
        if (pendingDoc is { } doc && PlaylistEditors.BarLabel(doc, block) is { } label)
        {
            double left = Math.Max(bar.Left, HeaderWidth) + 6, room = bar.Right - 6 - left;
            if (room >= 20) dc.DrawText(Text(label, SmallFace, 9.5, TextBrush, dpi, room), new Point(left, bar.Top - 4));   // a drum pattern, a sequence file
        }
    }

    private IReadOnlyDictionary<string, CardBuildState> buildStates = new Dictionary<string, CardBuildState>(StringComparer.Ordinal);

    private static readonly Brush StateFailed = Frozen(StudioTheme.Rgb(0xF4, 0x87, 0x71));
    private static readonly Brush StateBusy = Frozen(StudioTheme.Rgb(0x5F, 0xB3, 0xFF));
    private static readonly Brush StateStale = Frozen(StudioTheme.Rgb(0xE5, 0xA0, 0x00));
    private static readonly Brush StateDone = Frozen(StudioTheme.Rgb(0x4F, 0xAE, 0x8B));

    private static Brush StateBrush(CardBuildKind kind) => kind switch
    {
        CardBuildKind.Failed or CardBuildKind.Blocked => StateFailed,
        CardBuildKind.Running or CardBuildKind.Waiting => StateBusy,
        CardBuildKind.Stale => StateStale,
        CardBuildKind.Done or CardBuildKind.Cached => StateDone,
        _ => Muted,
    };

    /// <summary>Gives the lines the build states of the cards (the board's snapshot): each line shows the worst of its blocks.</summary>
    /// <param name="states">The state of each block.</param>
    public void SetBuildStates(IReadOnlyDictionary<string, CardBuildState> states)
    {
        buildStates = states ?? new Dictionary<string, CardBuildState>(StringComparer.Ordinal);
        UpdateStatus();
        InvalidateVisual();
    }

    private Dictionary<string, ControlLine> controlCurves = new(StringComparer.Ordinal);
    private double controlTempo = 120;

    /// <summary>Gives the lane rows the curves of the song that was built (as the arrangement's control lanes).</summary>
    /// <param name="curves">The curve by block name.</param>
    /// <param name="tempo">The tempo of the build.</param>
    public void SetControlCurves(IReadOnlyDictionary<string, ControlLine> curves, double tempo)
    {
        ArgumentNullException.ThrowIfNull(curves);
        controlCurves = new(curves, StringComparer.Ordinal);
        controlTempo = tempo > 0 && double.IsFinite(tempo) ? tempo : 120;
        InvalidateVisual();
    }

    /// <summary>An editor of a block is asked for: the block and the kind ("notes", "melody", "parameters", "file").</summary>
    public event Action<string, string>? EditorRequested;

    // "Open the module" for every module instance of a line (a source, or a step of its chain)
    private IEnumerable<object> ModuleItems(PlaylistLine line) =>
        pendingDoc is { } doc
            ? line.Blocks.Where(b => PlaylistEditors.ModuleFile(doc, b) is not null)
                .Select(b => (object)Item("Open the module of " + b, string.Empty, true, () => EditorRequested?.Invoke(b, "module")))
            : [];

    // the editors of a block as menu items
    private IEnumerable<object> EditorItems(string block) =>
        pendingDoc is { } doc ? PlaylistEditors.For(doc, block).Select(e => (object)Item(e.Label, string.Empty, true, () => EditorRequested?.Invoke(block, e.Kind))) : [];

    // the master row: the waveform of the last build over the song's time, or a band when there is none yet
    private void DrawMaster(DrawingContext dc, Row row, double w, double dpi)
    {
        double top = RowTop(row);
        Rect box = new(BarX(0) + 1, top + 4, Math.Max(2, BarX(SongEnd()) - BarX(0) - 2), row.Height - 8);
        dc.DrawRoundedRectangle(StudioMaterials.On ? StudioMaterials.GroupBack : MasterFill, row.Block is not null && row.Block == playingBlock ? SelectedPen : null, box, 4, 4);
        if (masterWave is not { } wave) return;
        double seconds = axis.Changes ? axis.SecondsAt(SongEnd()) : axis.BeatsIn(0) * 60 / waveTempo * SongEnd();
        double left = Math.Max(box.Left, HeaderWidth), right = Math.Min(box.Right, w);
        if (right - left < 2) return;
        int level = wave.LevelFor(seconds, box.Width);
        if (masterShape is null || masterShapeKey != (box, level, scrollBars, w, solidPart, readPart))
        {
            WaveMap? map = axis.MapOf(this, 1, 0);   // the parts are parts of the time
            double Reach(double part) => map is null ? box.Left + (part * box.Width) : map.XOf(part * seconds);
            double solidX = Reach(solidPart), readX = Reach(readPart);
            masterShape = TimelineView.ClipShape(wave, level, 0, seconds, box, left, Math.Max(left, Math.Min(right, solidX)), map);   // kept until the box, zoom, scroll or read part changes
            freshShape = readPart > solidPart && Math.Min(right, readX) > Math.Max(left, solidX)
                ? TimelineView.ClipShape(wave, level, 0, seconds, box, Math.Max(left, solidX), Math.Min(right, readX), map) : null;
            masterShapeKey = (box, level, scrollBars, w, solidPart, readPart);
        }

        dc.DrawGeometry(WaveFill, null, masterShape);
        if (freshShape is not null && freshFill is not null) dc.DrawGeometry(freshFill, null, freshShape);
    }

    private void DrawRuler(DrawingContext dc, double w, double dpi, int label, int firstBar, int lastBar)
    {
        double areaWidth = Math.Max(0, w - HeaderWidth);
        Brush quiet = StudioMaterials.On ? StudioMaterials.DimInkBrush : Muted;
        if (StudioMaterials.On) dc.DrawRectangle(StudioMaterials.RowBack, null, new Rect(0, 0, w, RulerHeight));
        else dc.DrawRectangle(RulerBack, null, new Rect(0, 0, w, RulerHeight));
        dc.PushClip(new RectangleGeometry(new Rect(HeaderWidth, 0, areaWidth, RulerHeight)));
        for (int i = 0; i < sections.Count; i++)
        {
            SongSection s = sections[i];
            double x1 = BarX(s.At - 1), x2 = BarX(s.At - 1 + s.Length);
            if (x2 < HeaderWidth || x1 > w) continue;
            Rect band = new(x1 + 1, 1, Math.Max(2, x2 - x1 - 2), SectionHeight - 2);
            dc.DrawRoundedRectangle(SectionFills[i % SectionFills.Length], StudioMaterials.On ? null : SectionPens[i % SectionPens.Length], band, 3, 3);
            double left = Math.Max(band.Left, HeaderWidth) + 4, room = band.Right - 4 - left;
            if (room >= 12) dc.DrawText(Text(s.Name, SmallFace, 10, TextBrush, dpi, room), new Point(left, 1));
        }

        foreach ((double at, double room, string text) in axis.Ruler(this, firstBar - (firstBar % label), lastBar, label))
        {
            double x = Math.Round(at) + 0.5;
            dc.DrawLine(BarLine, new Point(x, BarsHeight - 8), new Point(x, BarsHeight));
            if (room >= 10) dc.DrawText(Text(text, SmallFace, 11, quiet, dpi, room), new Point(x + 3, SectionHeight + 4));
        }

        if ((loopDraft ?? loop) is { } looped)
        {
            double x1 = Math.Max(HeaderWidth, BarX(looped.Start - 1)), x2 = Math.Min(w, BarX(looped.End));
            if (x2 > x1) dc.DrawRectangle(LoopBar, null, new Rect(x1, BarsHeight - 6, x2 - x1, 6));
        }

        flags.Draw(dc, BarX, new Rect(HeaderWidth, BarsHeight, areaWidth, flags.Height), dpi);

        dc.Pop();
        if (!StudioMaterials.On) dc.DrawText(Text("Sections", SmallFace, 10, quiet, dpi, NameWidth - 12), new Point(8, 1));
        if (PreviewOn)
        {
            // honesty: while a mute or solo is on the corner says the build ignores it
            dc.DrawRectangle(BannerBack, null, new Rect(0, SectionHeight, NameWidth, BarsHeight - SectionHeight));
            dc.DrawText(Text(StudioMaterials.On ? "Preview" : "Preview, not the song", SmallFace, 10.5, TextBrush, dpi, NameWidth - 96), new Point(6, SectionHeight + 5));
            DrawButton(dc, HearRect, playingBlock is not null && playingBlock == layout.MixBlock ? "■" : "▶ Hear", dpi, BannerPen);
            DrawButton(dc, ClearRect, "Clear", dpi, BannerPen);
        }
        else
        {
            string count = StudioMaterials.On ? layout.Lines.Count == 1 ? "1 line" : $"{layout.Lines.Count.ToString(CultureInfo.InvariantCulture)} lines" : $"{layout.Lines.Count.ToString(CultureInfo.InvariantCulture)} line(s), {ArrangementZoom.Label(barWidth)}";
            dc.DrawText(Text(count, SmallFace, 10.5, quiet, dpi, NameWidth - 96), new Point(8, StudioMaterials.On ? 5 : SectionHeight + 5));
            if (!StudioMaterials.On) DrawButton(dc, RoutingRect, routing ? "Routing \u2713" : "Routing", dpi, routing ? SelectedPen : Divider);
        }
    }

    private static void DrawButton(DrawingContext dc, Rect box, string text, double dpi, Pen edge)
    {
        if (StudioMaterials.On)
        {
            StudioMaterials.Key(dc, box, null);
            if (!ReferenceEquals(edge, Divider)) dc.DrawRoundedRectangle(null, edge, box, 3, 3);
        }
        else
        {
            dc.DrawRoundedRectangle(ButtonBack, edge, box, 3, 3);
        }

        FormattedText t = Text(text, SmallFace, 10.5, TextBrush, dpi, box.Width);
        dc.DrawText(t, new Point(box.X + ((box.Width - t.WidthIncludingTrailingWhitespace) / 2), box.Y + ((box.Height - t.Height) / 2)));
    }

    private void DrawHeaders(DrawingContext dc, double h, double dpi, HashSet<string> heard)
    {
        dc.DrawRectangle(HeaderBack, null, new Rect(0, RulerHeight, HeaderWidth, Math.Max(0, h - RulerHeight)));
        dc.PushClip(new RectangleGeometry(new Rect(0, RulerHeight, HeaderWidth, Math.Max(0, h - RulerHeight))));
        foreach (Row row in rows)
        {
            double top = RowTop(row);
            if (top > h || top + row.Height < RulerHeight) continue;
            switch (row.Kind)
            {
                case RowKind.Group:
                    if (StudioMaterials.On)
                    {
                        DrawGroupHead(dc, row, top, dpi);
                        break;
                    }

                    DrawPlainGroup(dc, row, top, dpi);
                    break;
                case RowKind.Line when row.Line is { } line:
                    string key = LineKey(line);
                    Brush quiet = Muted;
                    Color? lineColour = StudioMaterials.On ? LineColour(line) : null;
                    if (StudioMaterials.On)
                    {
                        DrawLineHead(dc, row, line, key, lineColour, heard.Contains(line.Id), top, dpi);
                        break;
                    }

                    if (key == selectedLine) dc.DrawRectangle(HeaderSelected, null, new Rect(0, top, NameWidth, row.Height));
                    dc.DrawText(Text(open.Contains(key) ? "▾" : "▸", Face, 12, quiet, dpi, 16), new Point(6, top + 9));
                    Brush nameBrush = heard.Contains(line.Id) ? TextBrush : quiet;
                    dc.DrawText(Text(line.Name, Face, 12, nameBrush, dpi, NameWidth - 82), new Point(22, top + 3));
                    dc.DrawText(Text(Summary(line), SmallFace, 10.5, quiet, dpi, NameWidth - 82), new Point(22, top + 19));
                    if (buildStates.Count > 0 && PlaylistModel.LineState(line, buildStates) is { } state)
                    {
                        dc.DrawEllipse(StateBrush(state.Kind), null, new Point(NameWidth - 60, top + 18), 4, 4);   // the build state of the line, the worst of its blocks
                    }

                    DrawToggle(dc, MuteRect(top), "M", muted.Contains(key) ? MuteOn : null, dpi);
                    DrawToggle(dc, SoloRect(top), "S", soloed.Contains(key) ? SoloOn : null, dpi);
                    if (line.TakeBlock is { } take && take == playingBlock) dc.DrawRectangle(Accent, null, new Rect(0, top, 3, row.Height));
                    break;
                case RowKind.Part when row.Line is { } line && row.Block is { } part:
                    DrawPartHead(dc, row, line, part, heard.Contains(line.Id), top, dpi);
                    break;
                case RowKind.Sub when row.Block is { } block:
                    if (block == SelectedBlock) dc.DrawRectangle(HeaderSelected, null, new Rect(0, top, NameWidth, row.Height));
                    bool off = switchedOff.Contains(block);   // a switched-off step is dimmed and says so
                    dc.DrawText(Text(off ? block + " (off)" : block, SmallFace, 11, off ? Muted : TextBrush, dpi, NameWidth - 110), new Point(30, top + 3));
                    dc.DrawText(Text(row.Text + " · " + (types.GetValueOrDefault(block) ?? "module"), SmallFace, 10, Muted, dpi, 84), new Point(NameWidth - 88, top + 4));
                    break;
                case RowKind.Detail:
                    DrawDetailHeader(dc, row, top, dpi);
                    break;
                case RowKind.Master:
                    dc.DrawText(Text("Master", Face, 12, TextBrush, dpi, NameWidth - 16), new Point(8, top + 5));
                    dc.DrawText(Text(row.Text, SmallFace, 10.5, Muted, dpi, NameWidth - 16), new Point(8, top + 22));
                    break;
                case RowKind.Loose when row.Block is { } loose:
                    dc.DrawText(Text(loose + ": " + row.Text, SmallFace, 10.5, Muted, dpi, NameWidth - 16), new Point(8, top + 4));
                    break;
            }

            dc.DrawLine(Divider, new Point(0, Math.Round(top + row.Height) - 0.5), new Point(NameWidth, Math.Round(top + row.Height) - 0.5));
        }

        dc.Pop();
    }

    private static void DrawToggle(DrawingContext dc, Rect box, string letter, Brush? on, double dpi)
    {
        if (StudioMaterials.On)
        {
            StudioMaterials.Quiet(dc, box, on is null ? null : ReferenceEquals(on, MuteOn) ? StudioMaterials.Amber : StudioMaterials.Green);
            FormattedText word = Text(letter, SmallFace, 11, StudioMaterials.QuietInk(on is not null), dpi, box.Width);
            dc.DrawText(word, new Point(box.X + ((box.Width - word.WidthIncludingTrailingWhitespace) / 2), box.Y + ((box.Height - word.Height) / 2)));
            return;
        }

        dc.DrawRoundedRectangle(on ?? ButtonBack, null, box, 3, 3);
        FormattedText t = Text(letter, Face, 10.5, on is null ? TextBrush : Back, dpi, box.Width);
        dc.DrawText(t, new Point(box.X + ((box.Width - t.WidthIncludingTrailingWhitespace) / 2), box.Y + ((box.Height - t.Height) / 2)));
    }

    // the second text of a line: its sources and chain, and the bus input it plays into
    private static string Summary(PlaylistLine line)
    {
        IEnumerable<string> sources = line.Sources.Select(s => s.Block).OfType<string>();
        string chain = string.Join(" → ", line.Chain);
        string into = line.Terminal is { } t ? $" → {t}.{line.Input}" : string.Empty;
        return string.Join(" + ", sources) + (chain.Length > 0 ? " → " + chain : string.Empty) + into;
    }

    private int LabelStep()
    {
        int step = 1;
        while (step * barWidth < 36 && step < 4096) step *= 2;
        return step;
    }

    private void ClampScroll()
    {
        scrollY = Math.Clamp(double.IsNaN(scrollY) ? 0 : scrollY, 0, Math.Max(0, ContentHeight - RoomForRows));
        scrollBars = Math.Clamp(double.IsNaN(scrollBars) ? 0 : scrollBars, 0, axis.Measures(TimelineEdits.MaxBar));
    }

    /// <summary>Gets the block that is chosen (the clip's block, the block of a row of an open chain, or the block a line is named after), or null.</summary>
    public string? SelectedBlock { get; private set; }

    /// <summary>Chooses a block by name without raising <see cref="SelectionChanged"/> (the board chose it): its line and its first clip.</summary>
    /// <param name="block">The block, or null.</param>
    public void SelectBlock(string? block)
    {
        if (SelectedBlock == block) return;
        SelectedBlock = block;
        PlaylistLine? line = block is null ? null : layout.Lines.FirstOrDefault(l => l.Blocks.Contains(block));
        chosenDetail = null;
        gap = null;
        selectedLine = line is null ? null : LineKey(line);
        selectedClip = line?.Clips.FirstOrDefault(c => c.Block == block && !c.Implicit) is { } clip ? (clip.Block, clip.Index) : null;
        UpdateStatus();
        Refold();
        InvalidateVisual();
    }

    /// <summary>Whether the start of the clip of the chosen block is in view, and which block that is (for a test).</summary>
    /// <returns>The block, or null.</returns>
    internal string? ChosenInView()
    {
        if (rows.FirstOrDefault(r => r.Line is { } l && LineKey(l) == selectedLine) is not { } row || ClipOf(row.Line!, SelectedBlock) is not { } clip) return null;
        double x = BarX(clip.At - 1), y = row.Top - scrollY;
        return x >= HeaderWidth && x < ActualWidth && y >= 0 && y < ActualHeight - RulerHeight ? SelectedBlock : null;
    }

    // a block without a place plays the whole song: its clip has the name of the instrument
    private static PlaylistClip? ClipOf(PlaylistLine line, string? block) => line.Clips.FirstOrDefault(c => c.Block == block) ?? line.Clips.FirstOrDefault(c => c.Implicit);

    /// <summary>Chooses the first clip of a block and brings it into view.</summary>
    /// <param name="block">The block.</param>
    public void ShowClip(string block)
    {
        Derive();   // the lines are read when they are drawn, and the clip can be a new one
        SelectedBlock = null;   // it can be the chosen block while nothing of it is chosen here
        SelectBlock(block);
        Row? row = rows.FirstOrDefault(r => r.Line is { } l && LineKey(l) == selectedLine) ?? rows.FirstOrDefault(r => r.Block == block);   // a clip nothing plays is under Loose blocks
        if (row is null) return;
        ScrollIntoView(row);
        InvalidateVisual();
        if (row.Line is null || ClipOf(row.Line, block) is not { } clip) return;
        double at = axis.Measures(clip.At - 1);
        if (at < scrollBars || at > scrollBars + (Math.Max(0, ActualWidth - HeaderWidth) / barWidth) - 1) scrollBars = Math.Max(0, at - 1);
        ClampScroll();
        InvalidateVisual();
    }

    private void Choose(PlaylistLine? line, PlaylistClip? clip, string? block = null)
    {
        chosenDetail = null;
        gap = null;
        refusal = null;
        selectedLine = line is null ? null : LineKey(line);
        selectedClip = clip is { Implicit: false } c ? (c.Block, c.Index) : null;
        SelectedStep = clip is null ? block : null;   // a row of an open chain (a click on its name or its bar)
        string? chosen = block ?? clip?.Block ?? (line?.NameBlock is { Length: > 0 } n ? n : null);
        bool changed = chosen != SelectedBlock;
        SelectedBlock = chosen;
        UpdateStatus();
        Refold();
        InvalidateVisual();
        if (changed) SelectionChanged?.Invoke(chosen);
    }

    // what a screen reader and a UI test read: the chosen line and clip, and the preview
    private void UpdateStatus()
    {
        List<string> parts = [];
        if (LineByKey(selectedLine) is { } line)
        {
            parts.Add("line " + line.Name);
            if (buildStates.Count > 0 && PlaylistModel.LineState(line, buildStates) is { } state) parts.Add("build: " + state.Text);
            if (muted.Contains(LineKey(line))) parts.Add("muted");
            if (soloed.Contains(LineKey(line))) parts.Add("solo");
            if (open.Contains(LineKey(line))) parts.Add("chain open");
        }

        if (DetailStatus() is { } detail) parts.Add(detail);
        if (selectedClip is { } c && layout.Lines.SelectMany(l => l.Clips).FirstOrDefault(x => x.Block == c.Block && x.Index == c.Index) is { } clip)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture,
                $"clip {clip.Block} part {clip.Index + 1} at {(clip.Fine ? SaidPlace(clip.Start) + " for " + SaidLength(clip.Span) : $"bar {clip.At} for {clip.Length}")}"));
        }

        if (refusal is not null) parts.Add(refusal);
        if (routing) parts.Add("routing shown");
        if (PreviewOn) parts.Add($"preview: {MutedLines.Count.ToString(CultureInfo.InvariantCulture)} muted, {SoloedLines.Count.ToString(CultureInfo.InvariantCulture)} solo");
        parts.Add($"{layout.Lines.Count.ToString(CultureInfo.InvariantCulture)} lines");
        System.Windows.Automation.AutomationProperties.SetItemStatus(this, string.Join(", ", parts));
    }

    /// <inheritdoc/>
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new DrawnViewPeer(this, "PlaylistView", Places);

    /// <summary>
    /// Where the bars and the lines stand now, for a UI test: <c>bars|x of the first bar in view|width of a bar|that bar, from 0</c>, then for each line <c>line|top|height|its blocks</c>,
    /// in the units of the view.
    /// </summary>
    internal string Places() => string.Join('\n', rows.Where(r => r is { Kind: RowKind.Line, Line: not null })
        .Select(r => string.Create(CultureInfo.InvariantCulture, $"line|{RowTop(r)}|{r.Height}|{string.Join(',', r.Line!.Blocks)}"))
        .Prepend(string.Create(CultureInfo.InvariantCulture, $"bars|{HeaderWidth}|{barWidth}|{scrollBars}")));

    /// <inheritdoc/>
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        FitSongOnce();
        ClampScroll();
    }

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        Point at = e.GetPosition(this);
        double notches = e.Delta / 120.0;
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == (ModifierKeys.Control | ModifierKeys.Shift)) ZoomLines(notches, at.Y);
        else if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) (barWidth, scrollBars) = ArrangementZoom.Zoom(barWidth, scrollBars, Math.Max(0, at.X - HeaderWidth), notches);
        else if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) scrollBars -= notches * 60 / barWidth;
        else scrollY -= notches * LineHeight;
        ClampScroll();
        InvalidateVisual();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        Focus();
        keyboardUsed = false;
        Point at = e.GetPosition(this);
        e.Handled = true;
        if (hand.Held) return;
        if (e.ChangedButton == MouseButton.Middle)
        {
            if (!IsMouseCaptured) TakeHand(at);
            return;
        }

        if (e.ChangedButton == MouseButton.Left && OnHead(at))
        {
            grab.Take(at.X, HeadX!.Value, playBar!.Value);
            CaptureMouse();
            return;
        }

        if (at.Y < RulerHeight)
        {
            RulerDown(e, at);
            return;
        }

        if (e.ChangedButton == MouseButton.Left && MinimapDown(at)) return;
        Row? row = RowAt(at.Y);
        if (!(routing && at.X >= NameWidth && at.X < HeaderWidth) && DetailDown(e, at, row)) return;
        if (routing && at.X >= NameWidth && at.X < HeaderWidth)
        {
            if (row is { Kind: RowKind.Line, Line: { } cabled } && e.ChangedButton == MouseButton.Left)
            {
                Choose(cabled, null);
                cableDrag = (cabled, at);   // a cable from the port of the line: let go on a bus to route it there
                CaptureMouse();
            }
            else if (row is { Kind: RowKind.Line, Line: { } menuLine } && e.ChangedButton == MouseButton.Right) LineMenu(menuLine);
            return;
        }

        if (at.X < HeaderWidth)
        {
            HeaderDown(e, at, row);
            return;
        }

        if (NectarDown(e, at, row)) return;
        if (ClipAt(at) is not { } hit)
        {
            stepRole = row is { Kind: RowKind.Sub } ? row.Text : null;
            if (row is { Kind: RowKind.Line or RowKind.Sub or RowKind.Part, Line: { } l }) Choose(l, null, row.Block);
            else if (row is { Kind: RowKind.Loose, Block: { } loose })
            {
                Choose(null, null, loose);
                if (e.ChangedButton == MouseButton.Right) OpenMenu(LooseItems(loose));
            }
            else Choose(null, null);

            int barHere = Math.Max(1, (int)Math.Floor(BarAt(at.X)) + 1);
            if (row is { Kind: RowKind.Line, Line: { } empty } && e.ChangedButton == MouseButton.Left && e.ClickCount == 2 && ClipBlock(empty) is { } placed)
            {
                ClipsPlaceRequested?.Invoke(placed, [barHere], ClickedLength(empty, placed));   // a double click on an empty spot makes a clip there
            }
            else if (row is { Kind: RowKind.Line, Line: { } lineHere } && e.ChangedButton == MouseButton.Right) LineMenu(lineHere, barHere);
            else if (row is null || row.Kind == RowKind.Group) { if (e.ChangedButton == MouseButton.Right) OpenMenu([LinesItem()]); }
            return;
        }

        if (e.ChangedButton == MouseButton.Right)
        {
            Choose(hit.Line, hit.Clip);
            ClipMenu(hit.Line, hit.Clip, (int)Math.Floor(BarAt(at.X)) + 1);
            return;
        }

        if (e.ChangedButton != MouseButton.Left) return;
        Choose(hit.Line, hit.Clip);
        if (e.ClickCount == 2)
        {
            dragging = null;
            if (hit.Clip.Implicit) BlockOpened?.Invoke(hit.Clip.Block);
            else if (!hit.Clip.Fine) TimingRequested?.Invoke(hit.Clip.Block, hit.Clip.Index);
            return;
        }

        if (HoldClip(at)) CaptureMouse();
    }

    /// <summary>Raised with a line for the person, for the status line of the window.</summary>
    public event Action<string>? Said;

    /// <summary>What is said when a drag is not made because the song is another one than at the press (the words of the web Studio).</summary>
    internal const string SongChanged = "The song changed during the drag, so nothing was changed. Drag again.";

    // the clip under the mouse is held from here on; false where there is none to drag
    internal bool HoldClip(Point at)
    {
        if (ClipAt(at) is not { } hit || hit.Mode == DragMode.None) return false;
        heldRevision = TextRevision();
        dragging = new Drag(hit.Clip.Block, hit.Clip.Index, hit.Mode, BarAt(at.X), hit.Clip.Start, hit.Clip.Span, hit.Clip.Start, hit.Clip.Span);
        return true;
    }

    // (a clip that was put a moment ago can be a rounding away from what the text says: far less than a step)
    private static bool Stands(PlaylistClip clip, double start, double span) => Math.Abs(clip.Start - start) < 0.005 && Math.Abs(clip.Span - span) < 0.005;

    private static bool IsHeld(PlaylistClip clip, Drag d) => clip.Block == d.Block && clip.Index == d.Index && Stands(clip, d.OrigAt, d.OrigLength);

    // the clip that is held is gone, or its number is another clip now: the drag ends
    private void LoseClip()
    {
        dragging = null;
        ReleaseMouseCapture();
        Said?.Invoke(SongChanged);
    }

    /// <summary>Gets or sets what gives the song as its text is now.</summary>
    internal Func<AmpleDocument?>? SongNow { get; set; }

    // At the release: a text that changed since the press is read first, because the view gets it a moment later. A change somewhere else (a knob that writes
    // late, another line) leaves the clip that is held as it is, and the drag is made.
    private void ReadChange()
    {
        if (TextRevision() == heldRevision || SongNow?.Invoke() is not { } now) return;
        pendingDoc = now;
        Derive();
    }

    private void RulerDown(MouseButtonEventArgs e, Point at)
    {
        if (at.X <= HeaderWidth)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            if (!PreviewOn && !StudioMaterials.On && RoutingRect.Contains(at)) { ShowRouting(!routing); return; }
            if (!PreviewOn) return;
            if (HearRect.Contains(at)) PreviewRequested?.Invoke(MutedLines, SoloedLines);
            else if (ClearRect.Contains(at)) ClearPreview();
            return;
        }

        int bar = Math.Max(1, (int)Math.Floor(BarAt(at.X)) + 1);
        if (flags.At(at) is >= 0 and var flag)
        {
            if (MarkersOf?.Invoke() is not { } place) return;
            if (e.ChangedButton == MouseButton.Right) SectionMenus.Open(this, MarkerMenus.Items(place, flag), "marker");
            else if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2) MarkerMenus.Rename(place, flag);
            else if (e.ChangedButton == MouseButton.Left)
            {
                flags.Press(flag, at.X);
                CaptureMouse();
            }

            return;
        }

        if (at.Y < SectionHeight)
        {
            int index = SongSections.At(sections, bar);
            if (e.ChangedButton == MouseButton.Right) RulerMenu(bar);
            else if (e.ChangedButton == MouseButton.Left && index >= 0)
            {
                if (e.ClickCount == 2) SectionMenus.Rename(SectionPlace(), index);
                else SetLoopRange(LoopRange.Of(sections[index].At, sections[index].Last));   // a click on a band chooses its bars
            }

            return;
        }

        if (e.ChangedButton == MouseButton.Right)
        {
            RulerMenu(bar);
            return;
        }

        if (e.ChangedButton != MouseButton.Left) return;
        rulerPress = at.X;   // a click seeks, a drag chooses the loop bars
        CaptureMouse();
    }

    private void SetLoopRange(LoopRange? range)
    {
        loop = range;
        LoopChanged?.Invoke(range);
        InvalidateVisual();
    }

    private void HeaderDown(MouseButtonEventArgs e, Point at, Row? row)
    {
        if (row is not { } r || r.Kind == RowKind.Group)
        {
            if (row is { Kind: RowKind.Group, Key: not null } head)
            {
                GroupDown(e, at, head);
                return;
            }

            Choose(null, null);
            if (e.ChangedButton == MouseButton.Right) OpenMenu([LinesItem()]);
            return;
        }

        if (r.Kind == RowKind.Line && r.Line is { } line)
        {
            double top = RowTop(r);
            if (e.ChangedButton == MouseButton.Left && ToggleRect(top).Contains(at)) { Choose(line, null); ToggleChain(line.Id); return; }
            if (e.ChangedButton == MouseButton.Left && MuteRect(top).Contains(at)) { Choose(line, null); ToggleMute(line.Id); return; }
            if (e.ChangedButton == MouseButton.Left && SoloRect(top).Contains(at)) { Choose(line, null); ToggleSolo(line.Id); return; }
            Choose(line, null);
            if (e.ChangedButton == MouseButton.Right) LineMenu(line);
            else if (e.ClickCount == 2) RenameLine(line);
            return;
        }

        if (r.Block is { } block)
        {
            stepRole = r.Kind == RowKind.Sub ? r.Text : null;
            Choose(r.Line, null, block);
            if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2) BlockOpened?.Invoke(block);
            else if (e.ChangedButton == MouseButton.Right && r.Kind == RowKind.Loose) OpenMenu(LooseItems(block));
            else if (e.ChangedButton == MouseButton.Right && r.Kind == RowKind.Sub && r.Line is { } owner) StepMenu(owner, block, r.Text);
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        Point at = e.GetPosition(this);
        if (HandTo(at)) return;
        if (grab.Held)
        {
            grab.MoveTo(at.X, HeaderWidth, ActualWidth, BarAt);
            DrawHead();
            return;
        }

        if (MinimapDrag(at) || DetailMove(at) || NectarMove(at)) return;
        if (cableDrag is { } moving)
        {
            cableDrag = (moving.Line, at);   // the loose end of the cable follows the mouse
            InvalidateVisual();
            return;
        }

        if (flags.Held)
        {
            flags.DragTo(at.X, Math.Max(1, (int)Math.Floor(BarAt(Math.Max(HeaderWidth, at.X))) + 1), MarkersOf?.Invoke().Locked != false);
            Cursor = Cursors.SizeWE;
            InvalidateVisual();
            return;
        }

        if (rulerPress is { } pressed)
        {
            if (Math.Abs(at.X - pressed) >= 4 || loopDraft is not null)
            {
                LoopRange next = LoopRange.Of((int)Math.Floor(BarAt(pressed)) + 1, (int)Math.Floor(BarAt(Math.Max(HeaderWidth, at.X))) + 1);
                if (loopDraft != next) { loopDraft = next; InvalidateVisual(); }
            }

            return;
        }

        if (dragging is not null)
        {
            DragClip(at);
            return;
        }

        ToolTip = EmptyTip(at) ?? (StudioMaterials.On ? HeadTip(at) : null);
        ToolMove(at);
        Cursor? overClip = ClipAt(at) is not { } hover ? null : hover.Mode switch { DragMode.Start or DragMode.End => Cursors.SizeWE, DragMode.Move => Cursors.SizeAll, _ => null };
        Cursor = OnHead(at) ? Cursors.SizeWE : flags.At(at) >= 0 ? Cursors.Hand : ToolCursor(at) ?? overClip;
    }

    internal void DragClip(Point at)
    {
        if (dragging is not { } d) return;
        (double nextAt, double nextLength) = Dragged(d, BarAt(at.X));
        if (nextAt == d.At && nextLength == d.Length) return;
        dragging = d with { At = nextAt, Length = nextLength };   // only a step of the grid redraws
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        Point at = e.GetPosition(this);
        if (hand.Held)
        {
            if (e.ChangedButton == MouseButton.Middle) ReleaseMouseCapture();
            return;
        }

        if (MinimapUp() || DetailUp() || NectarUp()) return;
        if (cableDrag is { } cable)
        {
            cableDrag = null;
            ReleaseMouseCapture();
            InvalidateVisual();
            // with Ctrl held the cable is a send: the line keeps its route
            if (BusAt(at.X) is { } bus && bus != cable.Line.Terminal)
            {
                ((Keyboard.Modifiers & ModifierKeys.Control) != 0 ? SendRequested : RerouteRequested)?.Invoke(cable.Line.Id, bus);
            }
            return;
        }

        if (flags.Held)
        {
            if (MarkersOf?.Invoke() is { } place) flags.Release(place);
            flags.Cancel();
            ReleaseMouseCapture();
            InvalidateVisual();
            return;
        }

        if (grab.Held)
        {
            double? place = grab.Drop();
            ReleaseMouseCapture();
            if (place is { } to)
            {
                playBar = to;   // the line stays there until the playback says where it is
                SeekRequested?.Invoke(to);
            }

            DrawHead();
            return;
        }

        if (rulerPress is { } pressed)
        {
            rulerPress = null;
            ReleaseMouseCapture();
            if (loopDraft is { } chosen) { loopDraft = null; SetLoopRange(chosen); }
            else SeekRequested?.Invoke(Math.Max(1, BarAt(pressed) + 1));
            return;
        }

        DropClip(at);
    }

    internal void DropClip(Point at)
    {
        ReadChange();
        if (dragging is { } d)
        {
            dragging = null;
            ReleaseMouseCapture();
            InvalidateVisual();
            if (d.Copy)
            {
                if (d.At != d.OrigAt) RepeatClip(d.Block, d.Index, d.At, d.OrigLength);
                return;
            }

            if (layout.Lines.FirstOrDefault(l => l.Clips.Any(c => c.Block == d.Block && c.Index == d.Index)) is { } touched) lastLength[LineKey(touched)] = Math.Max(1, (int)Math.Round(d.Length));
            if (d.Mode == DragMode.Move && RowAt(at.Y) is { Kind: RowKind.Line, Line: { } target } && MoveOf(d.Block, d.Index, target) is { } move && ClipsOf(d.Block)?.Any(c => c.Fine) != true)
            {
                ClipMoveToLineRequested?.Invoke(move);   // dropped on another line: the clip keeps its sound on the bus of that line, or joins the block placed there
            }
            else if (d.At != d.OrigAt || d.Length != d.OrigLength) ChangeClip(d.Block, d.Index, d.At, d.Length, d.Mode == DragMode.Start ? d.At - d.OrigAt : 0);
        }
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (hand.Drop()) Cursor = null;
        if (grab.Cancel()) DrawHead();   // Esc, or another window: the line goes on with the playback
        minimapDrag = false;
        if (detailDrag is not null)
        {
            detailDrag = null;
            InvalidateVisual();
        }

        if (flags.Held)
        {
            flags.Cancel();
            InvalidateVisual();
        }

        if (rulerPress is not null || loopDraft is not null || dragging is not null || cableDrag is not null || sweep is not null)
        {
            sweep = null;
            cableDrag = null;
            rulerPress = null;
            loopDraft = null;
            dragging = null;   // the capture was taken away (Esc, another window): the drag is cancelled
            InvalidateVisual();
        }
    }

    // the person's own keys (Settings > Shortcuts): the same source the arrangement reads, which the window sets
    private static IReadOnlyDictionary<string, string>? OwnKeys() => TimelineView.OwnKeys();

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        keyboardUsed = true;
        if (PlaylistKey(e)) { e.Handled = true; InvalidateVisual(); return; }
        base.OnKeyDown(e);
    }

    // the keys: Up and Down choose a line, Left and Right a clip of it, Escape cancels a drag; the clip commands are those of the arrangement, the line commands the playlist's own
    private bool PlaylistKey(KeyEventArgs e)
    {
        ModifierKeys mods = Keyboard.Modifiers;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape && sweep is not null) { sweep = null; ReleaseMouseCapture(); return true; }
        if (key == Key.Escape && (flags.Held || grab.Held)) { ReleaseMouseCapture(); return true; }
        if (key == Key.Escape && dragging is not null) { dragging = null; ReleaseMouseCapture(); return true; }
        if (key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt)) ReadBeforeKey();
        if (mods == ModifierKeys.None && key is Key.Up or Key.Down) { StepLine(key == Key.Down ? 1 : -1); return true; }
        if (DetailKey(key, mods)) return true;
        if (StepKey(key, mods)) return true;
        if (LineKeys(key, mods)) return true;
        if (mods == ModifierKeys.None && key is Key.Left or Key.Right) { StepClip(key == Key.Right ? 1 : -1); return true; }
        if (KeyMap.FromPress(e.Key, e.SystemKey, mods) is not { } chord) return false;
        PlaylistLine? line = LineByKey(selectedLine);
        if (KeyMap.ViewCommandFor(OwnKeys(), "playlist", chord) is { } choice && ToolOf(choice.Id) is { } picked)
        {
            Tool = picked;
            return true;
        }

        if (KeyMap.ViewCommandFor(OwnKeys(), "playlist", chord) is { } named && MarkersOf?.Invoke() is { } markers && MarkerMenus.Do(markers, named.Id)) return true;
        if (KeyMap.ViewCommandFor(OwnKeys(), "playlist", chord) is { } own && line is not null)
        {
            switch (own.Id)
            {
                case "pl-duplicate" when SelectedClip() is { } twice: ClipCopyRequested?.Invoke(twice.Block, twice.Index); return true;
                case "pl-deselect": Choose(null, null, null); return true;
                case "pl-mute": ToggleMute(line.Id); return true;
                case "pl-solo": ToggleSolo(line.Id); return true;
                case "pl-chain": ToggleChain(line.Id); return true;
                case "pl-rename": RenameLine(line); return true;
                case "pl-hear": PreviewRequested?.Invoke(MutedLines, SoloedLines); return true;
            }
        }

        if (key == Key.Delete && DeleteKey()) return true;
        return KeyMap.ViewCommandFor(TimelineView.OwnKeys(), "arrangement", chord) is { } command && ClipCommand(command.Id);
    }

    // Delete takes the chosen clip and then nothing is chosen, so a second one does nothing: it is kept here, not to reach the Delete of the window (the block)
    internal bool DeleteKey()
    {
        ReadBeforeKey();
        if (SelectedClip() is not { } removed) return NothingSinceRemoved();
        RemoveClip(removed.Block, removed.Index);
        return true;
    }

    private bool NothingSinceRemoved() => gap is not null && selectedClip is null && chosenDetail is null && SelectedStep is null;

    // clips of a block were taken out: the chosen one is let go when it was one of them, else it keeps its choice under its new number
    private void Gone(PlaylistClip? chosen, string block, IReadOnlyCollection<int> parts)
    {
        if (chosen is null || chosen.Block != block) return;
        if (parts.Contains(chosen.Index))
        {
            gap = selectedLine is { } line ? (line, chosen.Start) : null;
            selectedClip = null;
        }
        else
        {
            selectedClip = (block, chosen.Index - parts.Count(p => p < chosen.Index));
        }

        UpdateStatus();
        InvalidateVisual();
    }

    // A key counts from the song as its text is now. The view gets the song after the check, so a second key soon after the first would ask for the same goal again.
    private void ReadBeforeKey()
    {
        if (SongNow?.Invoke() is not { } now || Has(now)) return;
        (pendingDoc, pendingSpec) = (now, now.Spec ?? pendingSpec);
        Derive();
    }

    // a clip command of the arrangement on the chosen clip
    internal bool ClipCommand(string id)
    {
        ReadBeforeKey();
        if (SelectedClip() is not { } clip) return false;
        switch (id)
        {
            case "arr-play-block": ClipPlayRequested?.Invoke(clip.Block); return true;
            case "arr-show-source": BlockOpened?.Invoke(clip.Block); return true;
            case "arr-timing": if (!clip.Fine) TimingRequested?.Invoke(clip.Block, clip.Index); return true;
            case "arr-move-earlier" or "arr-move-later":
                if (clip.Fine || GridBars < 1)
                {
                    double to = Math.Clamp(Tidy(clip.Start + (id == "arr-move-later" ? GridBars : -GridBars)), 1, Math.Max(1, TimelineEdits.MaxBar + 1 - clip.Span));
                    to = Tidy(ClipRoom.Moved(OthersOf(clip.Block, clip.Index), clip.Start, clip.Span, to, Math.Max(TimelineEdits.MaxBar + 1, clip.Start + clip.Span)));
                    if (to != clip.Start) ChangeClip(clip.Block, clip.Index, to, clip.Span, 0);
                    return true;
                }

                (int movedAt, int movedLength) = ArrangementKeys.Moved(clip.At, clip.Length, id == "arr-move-later" ? 1 : -1);
                (movedAt, movedLength) = KeyRoom(clip, movedAt, movedLength);
                if (movedAt != clip.At) PartChanged?.Invoke(clip.Block, clip.Index, movedAt, movedLength, true);
                return true;
            case "arr-shorter" or "arr-longer":
                if (clip.Fine || GridBars < 1)
                {
                    double size = Tidy(Math.Clamp(clip.Span + (id == "arr-longer" ? GridBars : -GridBars), FreeBars, TimelineEdits.MaxBar + 1 - clip.Start));
                    size = Tidy(ClipRoom.End(OthersOf(clip.Block, clip.Index), clip.Start, clip.Start + clip.Span, clip.Start + size) - clip.Start);
                    if (size != clip.Span) ChangeClip(clip.Block, clip.Index, clip.Start, size, 0);
                    return true;
                }

                (int sizedAt, int sizedLength) = ArrangementKeys.Resized(clip.At, clip.Length, id == "arr-longer" ? 1 : -1);
                (sizedAt, sizedLength) = KeyRoom(clip, sizedAt, sizedLength);
                if (sizedLength != clip.Length) PartChanged?.Invoke(clip.Block, clip.Index, sizedAt, sizedLength, false);
                return true;
            case "arr-split":
                if (ArrangementKeys.SplitBar(clip.At, clip.Length, playBar) is { } splitAt) CutClip(clip.Block, clip.Index, splitAt);
                return true;
            case "arr-copy": CopyClipAfter(clip.Block, clip.Index); return true;
            default: return false;
        }
    }

    private PlaylistClip? SelectedClip() =>
        selectedClip is { } c ? layout.Lines.SelectMany(l => l.Clips).FirstOrDefault(x => x.Block == c.Block && x.Index == c.Index && !x.Implicit) : null;

    // Up and Down walk the lines and the rows of the open chains
    private void StepLine(int step)
    {
        List<Row> shown = [.. rows.Where(r => r.Kind == RowKind.Detail || (r.Kind is RowKind.Line or RowKind.Sub or RowKind.Group && r.Line is not null))];
        if (shown.Count == 0) return;
        int now = chosenDetail is not null
            ? shown.FindIndex(IsChosen)
            : shown.FindIndex(r => r.Line is { } line && LineKey(line) == selectedLine && (r.Kind is RowKind.Line or RowKind.Group ? SelectedStep is null : r.Block == SelectedStep && r.Text == stepRole));
        Row next = shown[now < 0 ? (step > 0 ? 0 : shown.Count - 1) : Math.Clamp(now + step, 0, shown.Count - 1)];
        if (next.Kind == RowKind.Detail)
        {
            ChooseDetail(next);
            ScrollIntoView(next);
            return;
        }

        stepRole = next.Kind == RowKind.Sub ? next.Text : null;
        Choose(next.Line, null, next.Kind == RowKind.Sub ? next.Block : null);
        ScrollIntoView(rows.Find(r => r.Kind == next.Kind && r.Block == next.Block && r.Text == next.Text && ReferenceEquals(r.Line, next.Line)) ?? next);   // the choice can have made the rows again
    }

    // the keys of a chosen line: Alt+Up and Alt+Down move it, Ctrl+C copies the chosen clip, Ctrl+V pastes it on the line at the play position or after its last clip
    internal bool LineKeys(Key key, ModifierKeys mods)
    {
        ReadBeforeKey();
        if (SelectedStep is not null || LineByKey(selectedLine) is not { } line) return false;
        if (mods == ModifierKeys.Alt && key is Key.Up or Key.Down) { LineMoveRequested?.Invoke(line.Id, key == Key.Up); return true; }
        if (mods == ModifierKeys.Control && key == Key.C && SelectedClip() is { } clip) { CopyClip(clip.Block, clip.Index, clip.Span); return true; }
        if (mods == ModifierKeys.Control && key == Key.X && SelectedClip() is { } cut) { CutToClipboard(cut.Block, cut.Index, cut.Span); return true; }
        if (mods == ModifierKeys.Control && key == Key.X && NothingSinceRemoved()) return true;
        if (mods == ModifierKeys.Control && key == Key.V) { Paste(line, null); return true; }
        if ((mods == ModifierKeys.None && key == Key.Apps) || (mods == ModifierKeys.Shift && key == Key.F10)) { LineMenu(line, null, keyboard: true); return true; }
        return false;
    }

    // the block a new clip of a line is a part of: the block its clips belong to
    private static string? ClipBlock(PlaylistLine line) => line.Clips.FirstOrDefault()?.Block;

    // how a clip goes to another line, or null when it is on that line or cannot go there; notes that two lines play are a clip on both, then the chosen line is meant
    private ClipMove? MoveOf(string block, int index, PlaylistLine to)
    {
        bool Holds(PlaylistLine line) => line.Clips.Any(c => c.Block == block && c.Index == index);
        PlaylistLine? from = LineByKey(selectedLine) is { } chosen && Holds(chosen) ? chosen : layout.Lines.FirstOrDefault(Holds);
        return pendingDoc is { } doc && from is not null ? PlaylistChoices.Move(doc, from, from.Clips.First(c => c.Block == block && c.Index == index), to) : null;
    }

    private int PasteBar(PlaylistLine line, int? bar) =>
        bar ?? (playBar is { } now ? (int)Math.Floor(now) : line.Clips.Where(c => !c.Implicit).Select(c => c.At + c.Length).DefaultIfEmpty(1).Max());

    private void Paste(PlaylistLine line, int? bar)
    {
        if (copiedClip is not { } copied || ClipBlock(line) is not { } first) return;
        string block = line.Clips.Any(c => c.Block == copied.Block) ? copied.Block : first;   // a line can have several instruments: the copied one when it is on the line
        int to = Math.Max(1, PasteBar(line, bar));
        bool fine = !Whole(copied.Length) || line.Clips.Any(c => c.Fine);
        // a clip inside a bar is found by its number only, which holds while the song is as it was at the copy
        string song = SongText?.Invoke() ?? string.Empty;
        int part = copied.Last is { } last && last.Song == song ? last.Part : copied.Part;
        if (block == copied.Block && fine && copied.Song != song && copied.Last?.Song != song) { Refused(FineRefusal); return; }
        // the content travels (clip.paste): the number of the part is one of the song at the copy, not of the song now
        if (block == copied.Block && !fine) PasteCopied(copied, to);
        else if (RepeatsOf(block) || fine)
        {
            RepeatClip(block, block == copied.Block ? part : 0, to, copied.Length);
            // the copy lives on across its own paste: the clips are numbered in the order of their places, so one that landed in front moves it up; a refused paste moves nothing
            if (fine && block == copied.Block && SongText?.Invoke() is { } after && after != song)
            {
                copiedClip = copied with { Last = (after, part + (to < copied.Start ? 1 : 0), to) };
            }
        }
        else ClipAddRequested?.Invoke(block, to, (int)Math.Round(copied.Length));
    }

    private void PasteCopied(CopiedClip copied, int to)
    {
        IReadOnlyList<PlaylistClip> there = ClipsOf(copied.Block) ?? [];
        bool gone = copied.Cut || !there.Any(c => c.Start == copied.Start);
        int before = there.Count(c => c.Start < to);
        string song = SongText?.Invoke() ?? string.Empty;
        (string from, int part) = copied.Last is { } last && there.Any(c => c.Start == last.Start && c.Span == copied.Length) ? (last.Song, last.Part) : (copied.Song, copied.Part);
        ClipPasteRequested?.Invoke(copied.Block, to, from, part, gone);
        // a clip that was cut is in the song again now: the next paste is of that one
        if (gone && SongText?.Invoke() is { } pasted && pasted != song) copiedClip = copied with { Last = (pasted, before, to) };
    }

    private const string FineRefusal = "The song changed since the Copy, and a clip that begins inside a bar cannot be found again: copy it once more.";
    private string? refusal;

    private void Refused(string why)
    {
        refusal = why;
        UpdateStatus();
    }

    private void CopyClip(string block, int part, double length)
    {
        refusal = null;
        double start = ClipsOf(block)?.FirstOrDefault(c => c.Index == part)?.Start ?? 1;
        copiedClip = new CopiedClip(block, part, length, SongText?.Invoke() ?? string.Empty, start, false);
        UpdateStatus();
    }

    // not the only clip of a block, and not where a clip begins inside a bar
    private bool CanCut(PlaylistClip clip) => ClipsOf(clip.Block) is { Count: > 1 } clips && !clips.Any(c => c.Fine);

    // Cut: the content is kept first, then the clip goes. The only clip stays (RemoveClip says why), and clips inside a bar cannot be pasted back yet
    private void CutToClipboard(string block, int part, double length)
    {
        if (ClipsOf(block)?.FirstOrDefault(c => c.Index == part) is not { } clip || !CanCut(clip)) return;
        CopyClip(block, part, length);
        if (copiedClip is { } copied) copiedClip = copied with { Cut = true };
        RemoveClip(block, part);
    }

    // "New line" with the source types as a submenu
    private MenuItem LinesItem()
    {
        MenuItem parent = new() { Header = "New line", IsEnabled = sourceTypes.Count > 0 };
        foreach (string type in sourceTypes) parent.Items.Add(Item(type, string.Empty, true, () => LineAddRequested?.Invoke(type)));
        return parent;
    }

    // the groups of the board a line can go into, a new group, and out of its group
    private MenuItem GroupItem(PlaylistLine line)
    {
        MenuItem parent = new() { Header = "Group" };
        foreach (BoardGroup g in pendingGroups)
        {
            string title = g.Title.Length > 0 ? g.Title : g.Id;
            parent.Items.Add(Item("Into " + title, string.Empty, line.Group != title, () => LineGroupRequested?.Invoke(line.Id, g.Id, null)));
        }

        parent.Items.Add(Item("Into a new group...", string.Empty, true, () =>
        {
            if (ArrangementDialogs.AskName(Window.GetWindow(this), "New group", line.Name) is { Length: > 0 } title) LineGroupRequested?.Invoke(line.Id, null, title);
        }));
        parent.Items.Add(Item("Out of its group", string.Empty, pendingGroups.Any(g => line.Blocks.Any(g.Members.Contains)), () => LineGroupRequested?.Invoke(line.Id, null, null)));
        return parent;
    }

    private string? stepRole;   // the role of the chosen chain row (a block can be a source and a note row of two lines)

    // the keys of a chosen chain row: Alt+Up and Alt+Down move it, Delete takes it out, Insert adds an effect after it, the menu key opens its menu
    private bool StepKey(Key key, ModifierKeys mods)
    {
        if (SelectedStep is not { } block || LineByKey(selectedLine) is not { } line) return false;
        bool inChain = line.Chain.Contains(block);
        if (mods == ModifierKeys.Alt && key is Key.Up or Key.Down && inChain) { ChainMoveRequested?.Invoke(line.Id, block, key == Key.Up); return true; }
        if (mods == ModifierKeys.None && key == Key.Delete && inChain) { ChainRemoveRequested?.Invoke(block); return true; }
        if ((mods == ModifierKeys.None && key is Key.Insert or Key.Apps) || (mods == ModifierKeys.Shift && key == Key.F10))
        {
            StepMenu(line, block, stepRole ?? (inChain ? "chain" : "source"), keyboard: true);
            return true;
        }

        return false;
    }

    private void StepMenu(PlaylistLine line, string block, string role, bool keyboard = false)
    {
        bool inChain = line.Chain.Contains(block);
        int at = line.Chain.IndexOf(block);
        bool off = switchedOff.Contains(block);
        List<object> items =
        [
            EffectsItem("Insert an effect after it", block),
            Item("Take it out of the chain", "Del", inChain, () => ChainRemoveRequested?.Invoke(block)),
            Item("Move up (towards the source)", "Alt+Up", inChain && at > 0, () => ChainMoveRequested?.Invoke(line.Id, block, true)),
            Item("Move down (towards the bus)", "Alt+Down", inChain && at < line.Chain.Count - 1, () => ChainMoveRequested?.Invoke(line.Id, block, false)),
            Item(off ? "Switch on" : "Switch off", string.Empty, true, () => BlockSwitchRequested?.Invoke(block, off)),
            Item("Play it on its own", string.Empty, role != "lane", () => ClipPlayRequested?.Invoke(block)),
            .. EditorItems(block),
            Item("Show in the source editor", "Double-click", true, () => BlockOpened?.Invoke(block)),
        ];
        OpenMenu(items, keyboard, "playlist-chain");
    }

    // the effects that can go in after a block, as a submenu
    private MenuItem EffectsItem(string header, string after)
    {
        MenuItem parent = new() { Header = header, IsEnabled = effectTypes.Count > 0 };
        foreach (string type in effectTypes) parent.Items.Add(Item(type, string.Empty, true, () => ChainInsertRequested?.Invoke(after, type)));
        return parent;
    }

    private static MenuItem Item(string header, string keys, bool enabled, Action run)
    {
        MenuItem item = new() { Header = header, InputGestureText = keys, IsEnabled = enabled };
        item.Click += (_, _) => run();
        return item;
    }

    /// <summary>The menu of a loose block.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The items.</returns>
    internal IReadOnlyList<MenuItem> LooseItems(string block) =>
    [
        Item("Connect to the mixer", string.Empty, true, () => ConnectRequested?.Invoke(block)),
        Item("Open", string.Empty, true, () => BlockOpened?.Invoke(block)),
    ];

    private void OpenMenu(IEnumerable<object> items, bool keyboard = false, string plan = "plain")
    {
        ContextMenu menu = new()
        {
            PlacementTarget = this,
            Placement = keyboard ? System.Windows.Controls.Primitives.PlacementMode.Relative : System.Windows.Controls.Primitives.PlacementMode.MousePoint,
            HorizontalOffset = keyboard ? 24 : 0,
            VerticalOffset = keyboard ? RulerHeight + 8 : 0,
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 12,
        };
        foreach (object item in items) menu.Items.Add(item);
        ThingMenu.Open(menu, plan);
    }

    internal void StepClip(int step)
    {
        ReadBeforeKey();
        if (LineByKey(selectedLine) is not { } line || line.Clips.Count == 0) return;
        List<PlaylistClip> order = [.. line.Clips.OrderBy(c => c.At)];
        int now = selectedClip is { } c ? order.FindIndex(x => x.Block == c.Block && x.Index == c.Index) : -1;
        int from = step > 0 ? 0 : order.Count - 1;
        if (now < 0 && gap is { } left && left.Line == selectedLine)
        {
            // from where the removed clip was: the one behind that place, or the one before it
            from = step > 0 ? order.FindIndex(x => x.Start >= left.At) : order.FindLastIndex(x => x.Start < left.At);
            if (from < 0) return;
        }

        PlaylistClip next = order[now < 0 ? from : Math.Clamp(now + step, 0, order.Count - 1)];
        Choose(line, next, next.Block);
        double x1 = BarX(next.At - 1), x2 = BarX(next.At - 1 + next.Length);
        if (x1 < HeaderWidth || x2 > ActualWidth) { scrollBars = Math.Max(0, axis.Measures(next.At - 2)); ClampScroll(); }
    }

    private void ScrollIntoView(Row row)
    {
        double visible = Math.Max(0, ActualHeight - RulerHeight);
        if (row.Top < scrollY) scrollY = row.Top;
        else if (row.Top + row.Height > scrollY + visible) scrollY = row.Top + row.Height - visible;
        ClampScroll();
    }

    private MenuColourItem? ColourOfLine(PlaylistLine line)
    {
        if (line.NameBlock.Length == 0) return null;
        string coloured = ColouredBlock(line);
        string tint = BlockTints.NameOf(pendingDoc?.Blocks.FirstOrDefault(b => b.Name == coloured)?.Parameters.LastOrDefault(p => p.Name == "tint")?.Value);
        return new(BlockTints.ColourOf(tint), tint.Length > 0, to => LineStyled?.Invoke(line.NameBlock, null, false, coloured, to));
    }

    private void RenameLine(PlaylistLine line)
    {
        if (line.NameBlock.Length == 0) return;
        string coloured = ColouredBlock(line);
        string? tint = pendingDoc?.Blocks.FirstOrDefault(b => b.Name == coloured)?.Parameters.LastOrDefault(p => p.Name == "tint")?.Value;
        tint = BlockTints.NameOf(tint) is { Length: > 0 } now ? now : null;
        if (NameColourWindow.Ask(Window.GetWindow(this), "Line " + line.Name, line.Name, "Empty: its own name.", NameColourWindow.BlockColours, tint) is not { } made) return;
        bool renamed = made.Name != line.Name;
        if (renamed || made.Colour != tint) LineStyled?.Invoke(line.NameBlock, made.Name.Length == 0 ? null : made.Name, renamed, coloured, made.Colour);
    }

    private void LineMenu(PlaylistLine line, int? bar = null, bool keyboard = false)
    {
        string key = LineKey(line);
        int row = layout.Lines.ToList().FindIndex(l => l.Id == line.Id);
        string pasteAt = copiedClip is null ? "Paste clip" : "Paste clip at bar " + Math.Max(1, PasteBar(line, bar)).ToString(CultureInfo.InvariantCulture);
        List<object> extra =
        [
            new Separator(),
            Item(pasteAt, "Ctrl+V", copiedClip is not null && ClipBlock(line) is not null, () => Paste(line, bar)),
            Item("Move line up", "Alt+Up", row > 0, () => LineMoveRequested?.Invoke(line.Id, true)),
            Item("Move line down", "Alt+Down", row >= 0 && row < layout.Lines.Count - 1, () => LineMoveRequested?.Invoke(line.Id, false)),
            Item("Copy the blocks of the line", string.Empty, true, () => LineCopyRequested?.Invoke(line.Id)),
            Item("Paste blocks", string.Empty, true, () => BlocksPasteRequested?.Invoke(false)),
            Item("Paste special…", string.Empty, true, () => BlocksPasteRequested?.Invoke(true)),
            GridItem(),
            GroupItem(line),
            .. ModuleItems(line),
            .. RoutingItems(line),
            LinesItem(),
            Item("Remove line...", string.Empty, true, () => LineRemoveRequested?.Invoke(line.Id)),
        ];
        if (line.TakeBlock is { } last) extra.Add(EffectsItem("Add an effect at the end of the chain", last));   // the effect goes before the bus
        if (ColourOfLine(line) is { } colour) extra.Add(colour);
        pendingExtra = (extra, keyboard);
        ShowMenu(
            "playlist-line",
            null,
            (open.Contains(key) ? "Close the chain" : "Open the chain", Keys("pl-chain"), true, () => ToggleChain(line.Id)),
            ("Rename...", Keys("pl-rename"), line.NameBlock.Length > 0, () => RenameLine(line)),
            (line.CustomName ? "Use its own name again" : "Its own name", string.Empty, line.CustomName, () => LineNameChanged?.Invoke(line.NameBlock, null)),
            (muted.Contains(key) ? "Unmute (preview)" : "Mute (preview)", Keys("pl-mute"), true, () => ToggleMute(line.Id)),
            (soloed.Contains(key) ? "Take the solo away (preview)" : "Solo (preview)", Keys("pl-solo"), true, () => ToggleSolo(line.Id)),
            ("Hear the preview", Keys("pl-hear"), true, () => PreviewRequested?.Invoke(MutedLines, SoloedLines)),
            ("Play this line on its own", string.Empty, line.TakeBlock is not null, () => { if (line.TakeBlock is { } b) ClipPlayRequested?.Invoke(b); }
        ),
            ("Show in the source editor", string.Empty, line.NameBlock.Length > 0, () => BlockOpened?.Invoke(line.NameBlock)),
            ("Game score states...", string.Empty, HasGameScore?.Invoke() == true, () => StatesRequested?.Invoke()));
    }

    private void ClipMenu(PlaylistLine line, PlaylistClip clip, int barUnderMouse)
    {
        if (clip.Implicit)
        {
            ShowMenu(
                "plain",
                null,
                ($"{clip.Block} has no placement: it plays the whole song", string.Empty, false, () => { }
            ),
                ("Give it a placement...", string.Empty, true, () => PlaceRequested?.Invoke(clip.Block)),
                ("Show in the source editor", string.Empty, true, () => BlockOpened?.Invoke(clip.Block)));
            return;
        }

        int? splitAt = barUnderMouse > clip.At && barUnderMouse < clip.At + clip.Length ? barUnderMouse : ArrangementKeys.SplitBar(clip.At, clip.Length, playBar);
        int parts = line.Clips.Count(c => c.Block == clip.Block);
        // a cut inside a bar, on the grid under the mouse
        double place = GridBars < 1 || clip.Fine ? OnGrid(BarAt(Mouse.GetPosition(this).X) + 1, GridBars < 1 ? GridBars : FreeBars) : 0;
        double? cutAt = place > clip.Start + 1e-6 && place < clip.Start + clip.Span - 1e-6 ? place : splitAt;
        MenuItem move = new() { Header = "Move to line" };
        foreach (PlaylistLine other in layout.Lines)
        {
            if (MoveOf(clip.Block, clip.Index, other) is { } to) move.Items.Add(Item(other.Name, string.Empty, true, () => ClipMoveToLineRequested?.Invoke(to)));
        }

        move.IsEnabled = move.Items.Count > 0 && !clip.Fine;
        ShowMenu(
            "playlist-clip",
            [move, GridItem(), .. EditorItems(clip.Block)],   // the notes, the melody, the parameters of the clip's block
            ($"Edit timing · {SaidPlace(clip.Start)}, {SaidLength(clip.Span)}", Keys("arr-timing"), !clip.Fine, () => TimingRequested?.Invoke(clip.Block, clip.Index)),
            (cutAt is { } s ? $"Split at {SaidPlace(s)}" : "Split (the clip is one bar)", Keys("arr-split"), cutAt is not null,
                () => { if (cutAt is { } bar) CutClip(clip.Block, clip.Index, bar); }
        ),
            (IsSoundFile(clip.Block) ? "Repeat the sound after it" : Repeats ? "Repeat the pattern after it" : "Copy after it", Keys("arr-copy"), true, () => CopyClipAfter(clip.Block, clip.Index)),
            (IsSoundFile(clip.Block) ? "Go on in the file after it" : Repeats ? "Go on in the notes after it" : "Repeat it with the same notes", string.Empty, true, () =>
            {
                if (clip.Fine) CopyClipAfter(clip.Block, clip.Index);   // clips with places of their own each say what they play
                else if (RepeatsOf(clip.Block)) ClipAddRequested?.Invoke(clip.Block, clip.At + clip.Length, clip.Length);
                else ClipRepeatRequested?.Invoke(clip.Block, clip.Index, clip.At + clip.Length, clip.Length);
            }
        ),
            (IsSoundFile(clip.Block) ? "Play the file from its start in every clip" : "Put the notes of the first clip here", string.Empty,
                SilenceOf(clip) is not null, () => ClipFillRequested?.Invoke(clip.Block, clip.Index)),
            ("Make unique: notes of its own", string.Empty, parts > 1, () => ClipUniqueRequested?.Invoke(clip.Block, clip.Index)),
            ("Play this block on its own", Keys("arr-play-block"), true, () => ClipPlayRequested?.Invoke(clip.Block)),
            ("Show in the source editor", Keys("arr-show-source"), true, () => BlockOpened?.Invoke(clip.Block)),
            ("Copy clip", "Ctrl+C", true, () => CopyClip(clip.Block, clip.Index, clip.Span)),
            ("Cut clip", "Ctrl+X", CanCut(clip), () => CutToClipboard(clip.Block, clip.Index, clip.Span)),
            ("Delete clip", "Del", parts > 1, () => RemoveClip(clip.Block, clip.Index)));
    }

    private readonly MarkerFlags flags = new();

    /// <summary>Gets or sets what the markers of the song need; null: the view shows them only.</summary>
    internal Func<MarkerPlace>? MarkersOf { get; set; }

    /// <summary>Gets the flags of the markers (for the tests).</summary>
    internal MarkerFlags Flags => flags;

    private double RulerHeight => BarsHeight + flags.Height;

    private void RulerMenu(int bar) => SectionMenus.Open(this, SectionMenus.WithMarker(SectionMenus.Items(SectionPlace(), bar), MarkersOf?.Invoke(), bar));

    private SectionPlace SectionPlace() => new(
        sections,
        loop,
        false,   // a song that is only looked at refuses the change itself
        edit => SectionsEdited?.Invoke(edit),
        SetLoopRange,
        bar => SeekRequested?.Invoke(bar),
        (title, name) => ArrangementDialogs.AskName(Window.GetWindow(this), title, name));

    private static string Keys(string id) => KeyMap.KeysOf(id.StartsWith("arr-", StringComparison.Ordinal) ? TimelineView.OwnKeys() : OwnKeys(), id);

    private void ShowMenu(string plan, IEnumerable<object>? then, params (string Header, string Keys, bool Enabled, Action Run)[] items)
    {
        ContextMenu menu = new() { PlacementTarget = this, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint, FontFamily = new FontFamily("Segoe UI"), FontSize = 12 };
        foreach ((string header, string keys, bool enabled, Action run) in items)
        {
            MenuItem item = new() { Header = header, InputGestureText = keys, IsEnabled = enabled };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }

        if (pendingExtra is { } more)
        {
            foreach (object item in more.Items) menu.Items.Add(item);
            if (more.Keyboard)
            {
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Relative;
                menu.HorizontalOffset = 24;
                menu.VerticalOffset = RulerHeight + 8;
            }

            pendingExtra = null;
        }

        if (then is not null)
        {
            foreach (object item in then) menu.Items.Add(item);
        }

        ThingMenu.Open(menu, plan);
    }

    private (List<object> Items, bool Keyboard)? pendingExtra;   // items the next menu adds after its own (the line menu)

    private static FormattedText Text(string text, Typeface face, double size, Brush brush, double dpi, double width) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, dpi)
        {
            MaxTextWidth = Math.Max(1, width),
            Trimming = TextTrimming.CharacterEllipsis,
            MaxLineCount = 1,
        };

    private static Brush Frozen(Color c)
    {
        SolidColorBrush b = new(c);
        b.Freeze();
        return b;
    }

    private static Pen FrozenPen(Color c, double width)
    {
        Pen p = new(Frozen(c), width);
        p.Freeze();
        return p;
    }

    private static Pen DashedPen(Color c)
    {
        Pen p = new(Frozen(c), 1) { DashStyle = new DashStyle([3, 3], 0) };
        p.Freeze();
        return p;
    }

    private enum RowKind
    {
        Group,
        Line,

        /// <summary>One sound of a line that has more of them (AMPLE Metal).</summary>
        Part,
        Sub,
        Master,
        Loose,
        Detail,
    }

    private enum DragMode
    {
        None,
        Move,
        Start,
        End,
    }

    private sealed record Row(RowKind Kind, double Height, PlaylistLine? Line, string? Block, string Text)
    {
        public double Top { get; init; }

        /// <summary>Gets the name a group row opens and closes by, or null for a row that does neither.</summary>
        public string? Key { get; init; }

        /// <summary>Gets the lines of a group row; none for a group that holds only some sounds of a line.</summary>
        public IReadOnlyList<PlaylistLine> Members { get; init; } = [];

        /// <summary>Gets the group of the board that a group row stands for, or null.</summary>
        public string? Group { get; init; }

        /// <summary>Gets how many lines a group row has under it.</summary>
        public int Count { get; init; }

        /// <summary>Gets a value indicating whether the group of the board holds only a part of a line here.</summary>
        public bool Partial { get; init; }

        public PlaylistDetail? Detail { get; init; }

        /// <summary>Gets a value indicating whether the sounds of the line have rows of their own: the clips are there.</summary>
        public bool Parts { get; init; }
    }

    private readonly record struct Drag(string Block, int Index, DragMode Mode, double GrabBar, double OrigAt, double OrigLength, double At, double Length, bool Copy = false);
}
