using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What the free tracks of the Playlist need from the song.</summary>
internal interface ITracksHost
{
    /// <summary>Gets a value indicating whether the song cannot be changed.</summary>
    bool Locked { get; }

    /// <summary>Gets the tool of the Playlist.</summary>
    PlaylistTool Tool { get; }

    /// <summary>Gets the step of a drag, in bars.</summary>
    double Step => 1;

    /// <summary>Gets the number of changes of the text: it tells whether a change that was asked for was made or refused.</summary>
    long Revision { get; }

    /// <summary>The colour of a clip.</summary>
    /// <param name="clip">The clip.</param>
    /// <returns>The colour.</returns>
    Color ColourOf(TrackClip clip);

    /// <summary>The drawing of the notes of a clip, or null.</summary>
    /// <param name="clip">The clip.</param>
    /// <returns>The drawing.</returns>
    NoteArt? NotesOf(TrackClip clip);

    /// <summary>A clip goes to another place, length or track.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="at">Its first bar.</param>
    /// <param name="span">Its length.</param>
    /// <param name="track">Its track.</param>
    void Move(TrackClip clip, double at, double span, int track);

    /// <summary>A clip is played again in another place.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="at">The first bar.</param>
    /// <param name="track">The track.</param>
    void Copy(TrackClip clip, double at, int track);

    /// <summary>Puts a pattern on a track.</summary>
    /// <param name="item">The pattern.</param>
    /// <param name="places">The first bar of each clip.</param>
    /// <param name="length">The length of each clip.</param>
    /// <param name="track">The track.</param>
    void Place(PatternItem item, IReadOnlyList<int> places, int length, int track);

    /// <summary>Takes clips away.</summary>
    /// <param name="clips">The clips.</param>
    void Remove(IReadOnlyList<TrackClip> clips);

    /// <summary>Cuts a clip in two.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="bar">The first bar of the second piece.</param>
    void Cut(TrackClip clip, double bar);

    /// <summary>Opens the notes or the pattern of a clip.</summary>
    /// <param name="clip">The clip.</param>
    void Open(TrackClip clip);

    /// <summary>A clip was chosen.</summary>
    /// <param name="clip">The clip.</param>
    void Chose(TrackClip clip);

    /// <summary>The menu of a clip.</summary>
    /// <param name="clip">The clip.</param>
    void ClipMenu(TrackClip clip);

    /// <summary>Another tool of the Playlist.</summary>
    /// <param name="tool">The tool.</param>
    void Take(PlaylistTool tool)
    {
    }

    /// <summary>Moves or copies several clips in one step.</summary>
    /// <param name="clips">The clips and where they go.</param>
    /// <param name="copy">Whether they stay where they are too.</param>
    /// <returns>Whether it was made.</returns>
    bool MoveMany(IReadOnlyList<ClipGoes> clips, bool copy) => false;

    /// <summary>Asks for the name and the colour of the pattern of a clip.</summary>
    /// <param name="clip">The clip.</param>
    void Style(TrackClip clip)
    {
    }

    /// <summary>The menu of a track.</summary>
    /// <param name="track">The track.</param>
    void TrackMenu(int track);

    /// <summary>The menu of an empty place on a track.</summary>
    /// <param name="track">The track.</param>
    /// <param name="bar">The bar under the mouse.</param>
    void LaneMenu(int track, int bar) => TrackMenu(track);

    /// <summary>The menu of the sections of the song.</summary>
    /// <param name="sections">The sections.</param>
    /// <param name="loop">The loop, or null.</param>
    /// <param name="bar">The bar under the mouse.</param>
    void SectionMenu(IReadOnlyList<SongSection> sections, LoopRange? loop, int bar);

    /// <summary>Asks for another name of a section of the song.</summary>
    /// <param name="sections">The sections.</param>
    /// <param name="index">The section.</param>
    void RenameSection(IReadOnlyList<SongSection> sections, int index);

    /// <summary>Asks for the name of a track.</summary>
    /// <param name="track">The track.</param>
    void Rename(int track);

    /// <summary>Plays the song from a bar.</summary>
    /// <param name="bar">The bar, from 1.</param>
    void Seek(double bar);

    /// <summary>Sets the loop, or takes it away.</summary>
    /// <param name="range">The bars, or null.</param>
    void Loop(LoopRange? range);

    /// <summary>Plays the song without the clips on some tracks.</summary>
    /// <param name="muted">The tracks.</param>
    void Hear(IReadOnlySet<int> muted);

    /// <summary>Says why nothing happened.</summary>
    /// <param name="why">The reason.</param>
    void Say(string why);
}

/// <summary>
/// The free tracks of the Playlist (AMPLE Metal): every clip lies on the track the person gives it, whatever sound it is. It is another way to look at the clips of the song:
/// a track has no sound of its own and no place in the mixer. The mute of a track is for listening and is not written.
/// </summary>
internal sealed partial class TracksView : FrameworkElement
{
    private const double BarsHeight = 40, SectionHeight = 16, Least = 18, Most = 90;
    private const int Spare = 4, AtLeast = 12;
    private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Pen BarPen = StaticFrozen.Of(new Pen(StudioMaterials.Solid(Color.FromRgb(0x3F, 0x3F, 0x46)), 1));
    private static readonly Pen GhostPen = StaticFrozen.Of(new Pen(StudioMaterials.Solid(Color.FromRgb(0xF0, 0x56, 0x8F)), 1) { DashStyle = DashStyles.Dash });
    private static readonly Brush GhostFill = StudioMaterials.Solid(Color.FromArgb(0x40, 0xF0, 0x56, 0x8F));
    private static readonly Brush WipeFill = StudioMaterials.Solid(Color.FromArgb(0x90, 0xE0, 0x3A, 0x3A));
    private static readonly Brush Veil = StudioMaterials.Solid(Color.FromArgb(0x99, 0x1E, 0x1E, 0x1E));
    private static readonly Brush LoopFill = StudioMaterials.Solid(Color.FromArgb(0x1E, 0xFF, 0xB9, 0x00));
    private static readonly Brush LoopBar = StudioMaterials.Solid(Color.FromRgb(0xE5, 0xA0, 0x00));
    private static readonly Brush SectionFill = StudioMaterials.Solid(Color.FromRgb(0x3E, 0x5C, 0x94));

    private readonly ITracksHost host;
    private readonly MarkerFlags flags = new();
    private readonly ClipNotes notes = new();
    private readonly DrawingVisual head = new();
    private readonly HashSet<int> muted = [];
    private IReadOnlyList<TrackClip> clips = [];
    private Dictionary<int, string> names = [];
    private List<SongSection> sections = [];
    private BarAxis axis = new(null);
    private double barWidth = 24, scrollBars, scrollY, rowHeight = 26;
    private bool fitted;
    private (int Track, int Bar, Point At)? askLane;   // the right button went down on an empty place
    private double? playBar;
    private LoopRange? loop, loopDraft;
    private double? rulerPress;
    private (string Block, int Index, bool Sequence)? chosen;
    private Drag? drag;
    private Sweep? sweep;
    private string search = string.Empty;

    /// <summary>Initializes a new instance of the <see cref="TracksView"/> class.</summary>
    /// <param name="host">The song.</param>
    public TracksView(ITracksHost host)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        AddVisualChild(head);
        AllowDrop = true;
        AutomationProperties.SetName(this, "Tracks of the Playlist");
    }

    private enum Part
    {
        Middle,
        Start,
        End,
    }

    /// <summary>Gets or sets the pattern that is drawn.</summary>
    public PatternItem? Drawn { get; set; }

    /// <summary>Gets the bar under the mouse when a menu was asked for, or 0.</summary>
    public int MenuBar { get; private set; }

    /// <summary>Gets the clips.</summary>
    public IReadOnlyList<TrackClip> Clips => clips;

    /// <summary>Raised when another set of tracks is muted.</summary>
    public event Action? MutesChanged;

    /// <summary>Gets the muted tracks.</summary>
    public IReadOnlySet<int> Muted => muted;

    /// <summary>Gets how many tracks are shown: some empty ones under the last clip or name.</summary>
    public int Count => Math.Min(ViewTracks.Last, Math.Max(AtLeast, Math.Max(clips.Select(c => c.Track).DefaultIfEmpty(0).Max(), names.Keys.DefaultIfEmpty(0).Max()) + Spare));

    /// <summary>Gets or sets the text that finds clips; the others are dimmed.</summary>
    public string Search
    {
        get => search;
        set
        {
            search = value?.Trim() ?? string.Empty;
            InvalidateVisual();
        }
    }

    /// <inheritdoc/>
    protected override int VisualChildrenCount => 1;

    private static double Names => StudioSizes.PlaylistNames;

    private static Rect HearRect => new(Names - 84, SectionHeight + 2, 40, 20);

    private static Rect ClearRect => new(Names - 40, SectionHeight + 2, 34, 20);

    /// <summary>Gets or sets what the markers of the song need; null: the view shows them only.</summary>
    internal Func<MarkerPlace>? MarkersOf { get; set; }

    /// <summary>Gets the flags of the markers (for the tests).</summary>
    internal MarkerFlags Flags => flags;

    // the bar numbers with the sections, and under them the flags of the markers
    private double RulerHeight => BarsHeight + flags.Height;

    /// <summary>Shows the markers of the song.</summary>
    /// <param name="markers">The markers.</param>
    internal void ShowMarkers(IReadOnlyList<SongMarker> markers)
    {
        flags.Show(markers);
        Clamp();
        InvalidateVisual();
    }

    /// <summary>Shows a song.</summary>
    /// <param name="project">Its bars.</param>
    /// <param name="shown">Its clips on their tracks.</param>
    /// <param name="named">The names of the tracks.</param>
    /// <param name="parts">Its sections.</param>
    public void Show(ProjectInfo? project, IReadOnlyList<TrackClip> shown, IReadOnlyDictionary<int, string> named, IReadOnlyList<SongSection> parts)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(named);
        ArgumentNullException.ThrowIfNull(parts);
        if (!Equals(axis.Project, project)) axis = new BarAxis(project);
        clips = shown;
        names = named.ToDictionary();
        sections = [.. parts];
        if (chosen is { } key && clips.All(c => c.Key != key)) chosen = null;
        KeepPicks();
        if (drag is { } d && clips.All(c => c != d.Clip)) Cancel();
        FitOnce();
        Clamp();
        InvalidateVisual();
    }

    /// <summary>Moves the playhead, or takes it away.</summary>
    /// <param name="bar">The bar, from 1.</param>
    public void SetPlayBar(double? bar)
    {
        if (playBar is null && bar is null) return;
        playBar = bar;
        DrawHead();
    }

    /// <summary>Shows the loop.</summary>
    /// <param name="range">The bars, or null.</param>
    public void SetLoop(LoopRange? range)
    {
        loop = range;
        InvalidateVisual();
    }

    /// <summary>Makes the bars wider or narrower.</summary>
    /// <param name="steps">The steps.</param>
    public void ZoomBars(double steps) => ZoomBars(steps, Math.Max(0, ActualWidth - Names) / 2);

    /// <summary>Makes the tracks higher or lower.</summary>
    /// <param name="steps">The steps.</param>
    public void ZoomLines(double steps)
    {
        double before = rowHeight;
        rowHeight = Math.Clamp(Math.Round(rowHeight * Math.Pow(1.15, steps)), Least, Most);
        scrollY *= rowHeight / before;
        Clamp();
        InvalidateVisual();
    }

    /// <summary>Mutes a track for listening, or lets it sound again.</summary>
    /// <param name="track">The track.</param>
    public void ToggleMute(int track)
    {
        if (!muted.Remove(track)) muted.Add(track);
        ShowMutes();
    }

    /// <summary>Only this track is heard; asked again, all are.</summary>
    /// <param name="track">The track.</param>
    public void Solo(int track)
    {
        HashSet<int> others = [.. clips.Select(c => c.Track).Where(t => t != track)];
        bool off = muted.SetEquals(others);
        muted.Clear();
        if (!off) muted.UnionWith(others);
        ShowMutes();
    }

    private void ShowMutes()
    {
        AutomationProperties.SetItemStatus(this, muted.Count == 0 ? string.Empty : $"{muted.Count} muted");
        InvalidateVisual();
        MutesChanged?.Invoke();
    }

    /// <summary>Shows all bars of the song.</summary>
    public void FitSong()
    {
        double room = ActualWidth - Names;
        if (room < 100) return;
        double end = clips.Select(c => c.End - 1).Concat(sections.Select(s => (double)s.Last)).DefaultIfEmpty(1).Max();
        barWidth = Math.Clamp((room - 6) / Math.Max(1, axis.Measures(end)), ArrangementZoom.MinBarWidth, 60);
        scrollBars = 0;
        Clamp();
        InvalidateVisual();
    }

    // a long song opens with all its bars in view, as in the lines; after that the zoom is what the person makes of it
    private void FitOnce()
    {
        if (fitted || clips.Count == 0 || ActualWidth - Names < 100) return;
        fitted = true;
        double before = barWidth;
        FitSong();
        barWidth = Math.Min(before, barWidth);
    }

    /// <summary>Lets every track sound again.</summary>
    public void ClearMutes()
    {
        muted.Clear();
        ShowMutes();
    }

    /// <summary>The mutes go along when tracks move down or up by one.</summary>
    /// <param name="from">The first track that moves.</param>
    /// <param name="by">1 for a new track, -1 for one that goes.</param>
    public void ShiftMutes(int from, int by)
    {
        List<int> moved = [.. muted.Where(t => by > 0 || t != from).Select(t => t >= from ? t + by : t)];
        muted.Clear();
        muted.UnionWith(moved);
    }

    /// <summary>The first track with room for a clip on some bars, for a pattern that is placed without a track.</summary>
    /// <returns>The track.</returns>
    public int FirstEmpty()
    {
        HashSet<int> used = [.. clips.Select(c => c.Track)];
        return Enumerable.Range(1, ViewTracks.Last).FirstOrDefault(t => !used.Contains(t), ViewTracks.Last);
    }

    /// <summary>The clip under a point.</summary>
    /// <param name="p">The point.</param>
    /// <returns>The clip, the last one drawn first, or null.</returns>
    internal TrackClip? ClipAt(Point p) => p.X < Names || p.Y < RulerHeight ? null : clips.LastOrDefault(c => Box(c.Track, c.At, c.Span).Contains(p));

    /// <summary>The place of a bar on a track, for a test.</summary>
    /// <param name="track">The track.</param>
    /// <param name="bar">The bar, from 1.</param>
    /// <returns>The point, in the middle of the track.</returns>
    internal Point PlaceOf(int track, double bar) => new(BarX(bar - 1), Top(track) + (rowHeight / 2));

    /// <summary>A press of the left button on the clips.</summary>
    /// <param name="p">The place.</param>
    internal void Press(Point p)
    {
        int track = TrackAt(p.Y);
        if (host.Tool == PlaylistTool.Mute)
        {
            ToggleMute(track);
            return;
        }

        TrackClip? hit = ClipAt(p);
        if (hit is not null)
        {
            if (!picks.Contains(hit.Key)) picks.Clear();
            chosen = hit.Key;
            host.Chose(hit);
            InvalidateVisual();
        }
        else if (host.Tool == PlaylistTool.Select || framing)
        {
            frame = new Rect(p, p);
            return;
        }

        if (host.Locked) return;
        if (host.Tool == PlaylistTool.Erase)
        {
            sweep = new Sweep(null, 0, 0, [], hit is null ? [] : [hit]);
            return;
        }

        if (host.Tool == PlaylistTool.Cut)
        {
            double cut = hit is null ? 0 : 1 + OnStep(BarAt(p.X), StepOf(hit));
            if (hit is { Whole: false } && cut > hit.At + 1e-6 && cut < hit.End - 1e-6) host.Cut(hit, cut);
            return;
        }

        if (hit is not null)
        {
            Rect box = Box(hit.Track, hit.At, hit.Span);
            double edge = Math.Min(6, box.Width / 3);
            Part part = hit.Whole ? Part.Middle : p.X <= box.Left + edge ? Part.Start : p.X >= box.Right - edge ? Part.End : Part.Middle;
            drag = new Drag(hit, part, BarAt(p.X), hit.At, hit.Span, hit.Track, false);
            return;
        }

        Unpick();
        if (host.Tool != PlaylistTool.Draw) return;
        if (Drawn is not { } item)
        {
            host.Say("No pattern is chosen.");
            return;
        }

        sweep = new Sweep(item, track, Math.Max(1, item.Bars), [(int)Math.Floor(BarAt(p.X)) + 1], []);
        InvalidateVisual();
    }

    /// <summary>The mouse moves with the button down.</summary>
    /// <param name="p">The place.</param>
    /// <param name="copy">Whether a clip that is moved is copied.</param>
    internal void DragTo(Point p, bool copy)
    {
        if (sweep is { } s)
        {
            if (askLane is { } ask && (p - ask.At).Length > 4) askLane = null;   // a wipe, no question
            if (s.Item is null)
            {
                if (ClipAt(p) is { } hit && !s.Wiped.Contains(hit)) s.Wiped.Add(hit);
            }
            else
            {
                int bar = Math.Max(1, (int)Math.Floor(BarAt(p.X)) + 1);
                while (s.Places[^1] + s.Length <= bar && s.Places[^1] + (2 * s.Length) - 1 <= TimelineEdits.MaxBar) s.Places.Add(s.Places[^1] + s.Length);
            }

            InvalidateVisual();
            return;
        }

        if (frame is { } was)
        {
            frame = new Rect(was.TopLeft, was.TopLeft);
            frameTo = p;
            InvalidateVisual();
            return;
        }

        if (drag is not { } d) return;
        if (d.Part == Part.Middle && picks.Count > 1)
        {
            DragMany(d, p, copy);
            return;
        }

        TrackClip clip = d.Clip;
        copy = d.Copy || (copy && d.Part == Part.Middle && !clip.Whole);
        double step = StepOf(clip), by = OnStep(BarAt(p.X) - d.From, step), last = TimelineEdits.MaxBar + 1;
        List<(double At, double End)> others = clip.Pattern is not null || clip.Drum is not null ? []
            : [.. clips.Where(c => c.Pattern is null && c.Key.Block == clip.Key.Block && (copy || c.Index != clip.Index)).Select(c => (c.At, c.End))];
        (double at, double span) = (clip.At, clip.Span);
        int first = FirstBar(clip);
        switch (d.Part)
        {
            case Part.Middle when !clip.Whole:
                at = ClipRoom.Moved(others, clip.At, clip.Span, Math.Clamp(clip.At + by, first, Math.Max(first, last - clip.Span)), last, copy);
                break;
            case Part.Start:
                at = ClipRoom.Start(others, clip.At, clip.End, Math.Clamp(clip.At + by, first, Math.Max(clip.At, clip.End - step)));
                span = clip.End - at;
                break;
            case Part.End:
                span = ClipRoom.End(others, clip.At, clip.End, Math.Clamp(clip.End + by, Math.Min(clip.End, clip.At + step), last)) - clip.At;
                break;
        }

        int track = d.Part == Part.Middle ? Math.Clamp(TrackAt(p.Y), 1, ViewTracks.Last) : clip.Track;
        Drag next = d with { At = at, Span = span, Track = track, Copy = copy };
        if (next == d) return;
        drag = next;
        InvalidateVisual();
    }

    // a pattern stands on whole bars; a sound and a curve go by the grid of the Playlist
    private double StepOf(TrackClip clip) => clip.Pattern is null && clip.Drum is null ? host.Step : 1;

    private static double OnStep(double bars, double step) => Math.Round(Math.Round(bars / step) * step, 6);

    // the first bar a clip can begin at: a pattern and a curve lie inside their block
    private static int FirstBar(TrackClip clip) => clip.Pattern is null && clip.Drum is null && clip.Curve is null ? 1 : clip.Origin;

    /// <summary>The button comes up: what was drawn, wiped or moved goes to the song.</summary>
    internal void Release()
    {
        if (ReleaseMany()) return;
        (Drag? moved, Sweep? swept) = (drag, sweep);
        (drag, sweep) = (null, null);
        InvalidateVisual();
        if (askLane is { } lane && swept is { Item: null, Wiped.Count: 0 })
        {
            askLane = null;
            host.LaneMenu(lane.Track, lane.Bar);
            return;
        }

        askLane = null;
        if (swept is { Item: { } item }) host.Place(item, swept.Places, swept.Length, swept.Track);
        else if (swept is { Wiped.Count: > 0 }) host.Remove([.. swept.Wiped]);
        if (moved is not { } d) return;
        bool still = TrackModel.Same(d.At, d.Clip.At) && TrackModel.Same(d.Span, d.Clip.Span);
        if (still && d.Track == d.Clip.Track) return;
        if (!d.Copy)
        {
            long before = host.Revision;
            host.Move(d.Clip, d.At, d.Span, d.Track);
            // it stands there at once: the song is read again a moment later
            if (host.Revision != before) clips = [.. clips.Select(c => c.Key == d.Clip.Key ? c with { At = d.At, Span = d.Span, Track = d.Track } : c)];
        }
        else if (still) host.Say("The copy lies on the same bars: put it on other bars.");
        else host.Copy(d.Clip, d.At, d.Track);
    }

    /// <inheritdoc/>
    protected override Visual GetVisualChild(int index) => index == 0 ? head : throw new ArgumentOutOfRangeException(nameof(index));

    /// <inheritdoc/>
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new DrawnViewPeer(this, "TracksView", Places);

    /// <summary>Gives where the clips stand, a line for each.</summary>
    /// <returns>The lines.</returns>
    internal string Places() => string.Join('\n', clips.Select(c =>
        string.Create(CultureInfo.InvariantCulture, $"clip|{c.Track}|{c.Block}|{c.Index}|{c.At}|{c.Span}")));

    /// <inheritdoc/>
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        FitOnce();
        Clamp();
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= Names || h <= RulerHeight) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.DrawRectangle(StudioMaterials.RowBack, null, new Rect(0, 0, w, h));
        dc.PushClip(new RectangleGeometry(new Rect(Names, RulerHeight, w - Names, h - RulerHeight)));
        for (int track = 1; track <= Count; track++)
        {
            if (Top(track) > h || Top(track) + rowHeight < RulerHeight) continue;
            if (track % 2 == 0) dc.DrawRectangle(StudioMaterials.Shade, null, new Rect(Names, Top(track), w - Names, rowHeight));
        }

        int step = Step();
        int first = Math.Max(0, (int)Math.Floor(BarAt(Names))), last = (int)Math.Ceiling(BarAt(w)) + 1, line = barWidth >= 6 ? 1 : step;
        for (int bar = first - (first % line); bar <= last; bar += line)
        {
            double x = Math.Round(BarX(bar)) + 0.5;
            dc.DrawLine(BarPen, new Point(x, RulerHeight), new Point(x, h));
        }

        if ((loopDraft ?? loop) is { } looped)
        {
            double from = Math.Max(Names, BarX(looped.Start - 1)), to = Math.Min(w, BarX(looped.End));
            if (to > from) dc.DrawRectangle(LoopFill, null, new Rect(from, RulerHeight, to - from, h - RulerHeight));
        }

        flags.DrawLines(dc, BarX, new Rect(Names, RulerHeight, w - Names, h - RulerHeight));
        foreach (TrackClip clip in clips)
        {
            bool moving = drag is { Copy: false } d && d.Clip == clip && picks.Count < 2;
            DrawClip(dc, moving ? clip with { Track = drag!.Track, At = drag.At, Span = drag.Span } : Going(clip), clip.Key == chosen || picks.Contains(clip.Key), dpi);
        }

        DrawMany(dc);
        if (drag is { Copy: true } copied && picks.Count < 2) dc.DrawRoundedRectangle(GhostFill, GhostPen, Box(copied.Track, copied.At, copied.Span), 3, 3);
        if (sweep is { } s)
        {
            foreach (int at in s.Places) dc.DrawRoundedRectangle(GhostFill, GhostPen, Box(s.Track, at, s.Length), 3, 3);
            foreach (TrackClip gone in s.Wiped) dc.DrawRoundedRectangle(WipeFill, null, Box(gone.Track, gone.At, gone.Span), 3, 3);
        }

        dc.Pop();
        DrawRuler(dc, w, dpi, first - (first % step), last, step);
        DrawNames(dc, h, dpi);
        DrawHead();
    }

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        double notches = e.Delta / 120.0;
        ModifierKeys held = Keyboard.Modifiers;
        if ((held & (ModifierKeys.Control | ModifierKeys.Shift)) == (ModifierKeys.Control | ModifierKeys.Shift)) ZoomLines(notches);
        else if ((held & ModifierKeys.Control) != 0) ZoomBars(notches, e.GetPosition(this).X - Names);
        else if ((held & ModifierKeys.Shift) != 0) scrollBars -= notches * 60 / barWidth;
        else scrollY -= notches * rowHeight * 2;
        Clamp();
        InvalidateVisual();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        Focus();
        e.Handled = true;
        if (Busy || hand.Held || grab.Held) return;   // another button while one is down
        Point p = e.GetPosition(this);
        if (e.ChangedButton == MouseButton.Middle)
        {
            if (rulerPress is null && !flags.Held) TakeHand(p);
            return;
        }

        if (e.ChangedButton == MouseButton.Left && flags.At(p) < 0 && OnHead(p))
        {
            grab.Take(p.X, HeadX!.Value, playBar!.Value);
            CaptureMouse();
            return;
        }

        if (p.Y < RulerHeight)
        {
            RulerDown(e, p);
            return;
        }

        int track = TrackAt(p.Y);
        if (track < 1 || track > Count) return;
        if (p.X < Names)
        {
            if (e.ChangedButton == MouseButton.Right && p.X >= Names - 24) Solo(track);
            else if (e.ChangedButton == MouseButton.Right) host.TrackMenu(track);
            else if (e.ChangedButton != MouseButton.Left) return;
            else if (p.X >= Names - 24) ToggleMute(track);
            else if (e.ClickCount == 2 && !host.Locked) host.Rename(track);
            return;
        }

        if (e.ChangedButton == MouseButton.Right)
        {
            if (Keyboard.Modifiers == ModifierKeys.Alt && ClipAt(p) is { } heard) HearClip(heard);
            else RightDown(p, track, e.StylusDevice is not null);
            return;
        }

        if (e.ChangedButton != MouseButton.Left) return;
        if (e.ClickCount == 2)
        {
            if (ClipAt(p) is { } opened) host.Open(opened);
            return;
        }

        if (ClipAt(p) is { } one && (Keyboard.Modifiers & (RackGestures.Nectar ? ModifierKeys.Control : ModifierKeys.Shift)) != 0)
        {
            TogglePick(one);
            return;
        }

        framing = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        Press(p);
        framing = false;
        if (Busy) CaptureMouse();
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        Point p = e.GetPosition(this);
        if (HandTo(p)) return;
        if (flags.Held)
        {
            flags.DragTo(p.X, BarOf(p.X), host.Locked);
            Cursor = host.Locked ? null : Cursors.SizeWE;
            InvalidateVisual();
            return;
        }

        if (grab.Held)
        {
            grab.MoveTo(p.X, Names, ActualWidth, BarAt);
            DrawHead();
            return;
        }

        if (rulerPress is { } press)
        {
            loopDraft = Math.Abs(p.X - press) > 4 ? LoopRange.Of(BarOf(press), BarOf(Math.Max(Names, p.X))) : null;
            InvalidateVisual();
            return;
        }

        if (Busy)
        {
            DragTo(p, RackGestures.Nectar ? (Keyboard.Modifiers & ModifierKeys.Shift) != 0 : (Keyboard.Modifiers & ModifierKeys.Control) != 0);
            return;
        }

        Cursor = flags.At(p) >= 0 ? Cursors.Hand : OnHead(p) ? Cursors.SizeWE : ClipAt(p) is not { } clip ? null
            : host.Tool is PlaylistTool.Cut or PlaylistTool.Erase or PlaylistTool.Mute ? Cursors.Cross
            : !clip.Whole && Box(clip.Track, clip.At, clip.Span) is var box && Math.Min(p.X - box.Left, box.Right - p.X) <= Math.Min(6, box.Width / 3) ? Cursors.SizeWE : null;
    }

    /// <inheritdoc/>
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (hand.Held)
        {
            if (e.ChangedButton == MouseButton.Middle) ReleaseMouseCapture();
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
                host.Seek(to);
            }

            DrawHead();
            return;
        }

        if (rulerPress is { } press)
        {
            (LoopRange? range, rulerPress, loopDraft) = (loopDraft, null, null);
            ReleaseMouseCapture();
            if (range is { } bars) host.Loop(bars);
            else host.Seek(Math.Max(1, BarAt(press) + 1));
            InvalidateVisual();
            return;
        }

        if (!Busy) return;
        Release();
        ReleaseMouseCapture();
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (hand.Drop()) Cursor = null;
        if (grab.Cancel()) DrawHead();   // Esc, or another window: the line goes on with the playback
        Cancel();   // Release took both already when the button came up
    }

    /// <summary>A pattern of the list hangs over the tracks: it is drawn where it would lie.</summary>
    /// <param name="item">The pattern.</param>
    /// <param name="p">The place.</param>
    /// <returns>Whether it can be put there.</returns>
    internal bool Hang(PatternItem item, Point p)
    {
        int track = TrackAt(p.Y);
        bool here = !host.Locked && p.X >= Names && p.Y >= RulerHeight && track >= 1 && track <= Count;
        Sweep? next = here ? new Sweep(item, track, Math.Max(1, item.Bars), [(int)Math.Floor(BarAt(p.X)) + 1], []) : null;
        if (next?.Track != sweep?.Track || next?.Places[0] != sweep?.Places[0]) InvalidateVisual();
        sweep = next;
        return here;
    }

    /// <inheritdoc/>
    protected override void OnDragOver(DragEventArgs e)
    {
        if (e.Data.GetData(typeof(PatternItem)) is not PatternItem item) return;
        e.Effects = Hang(item, e.GetPosition(this)) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnDragLeave(DragEventArgs e) => Cancel();

    /// <inheritdoc/>
    protected override void OnDrop(DragEventArgs e)
    {
        if (e.Data.GetData(typeof(PatternItem)) is not PatternItem item) return;
        if (Hang(item, e.GetPosition(this))) Release();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && (Busy || flags.Held || hand.Held || grab.Held))
        {
            ReleaseMouseCapture();
            e.Handled = true;
            return;
        }

        StudioCommand? command = KeyMap.FromPress(e.Key, e.SystemKey, Keyboard.Modifiers) is { } chord ? KeyMap.ViewCommandFor(TimelineView.OwnKeys(), "playlist", chord) : null;
        if (command is not null && PlaylistView.ToolOf(command.Id) is { } tool)
        {
            host.Take(tool);
            e.Handled = true;
            return;
        }

        if (command is not null && MarkersOf?.Invoke() is { } markers && MarkerMenus.Do(markers, command.Id))
        {
            e.Handled = true;
            return;
        }

        if (ManyKey(command?.Id, e.Key))
        {
            e.Handled = true;
            return;
        }

        if (clips.FirstOrDefault(c => c.Key == chosen) is not { } clip) return;
        if (command is not null && Do(command.Id, clip))
        {
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Enter: host.Open(clip); break;
            case Key.Apps:
                MenuBar = 0;
                host.ClipMenu(clip);
                break;
            case Key.Delete when !host.Locked: host.Remove([clip]); break;
            case Key.Up when !host.Locked && clip.Track > 1: host.Move(clip, clip.At, clip.Span, clip.Track - 1); break;
            case Key.Down when !host.Locked && clip.Track < ViewTracks.Last: host.Move(clip, clip.At, clip.Span, clip.Track + 1); break;
            case Key.Left when !host.Locked && !clip.Whole && clip.At - 1 >= FirstBar(clip): host.Move(clip, clip.At - 1, clip.Span, clip.Track); break;
            case Key.Right when !host.Locked && !clip.Whole && clip.End + 1 <= TimelineEdits.MaxBar + 1: host.Move(clip, clip.At + 1, clip.Span, clip.Track); break;
            case Key.Up or Key.Down or Key.Left or Key.Right: break;   // the focus stays here at the edge
            default: e.Handled = false; break;
        }
    }

    /// <summary>Does a command of the Playlist with the chosen clip.</summary>
    /// <param name="command">The id of the command.</param>
    /// <param name="clip">The clip.</param>
    /// <returns>Whether it is a command for a clip on a track.</returns>
    internal bool Do(string command, TrackClip clip)
    {
        switch (command)
        {
            case "pl-duplicate" when !host.Locked && !clip.Whole: host.Copy(clip, StepOf(clip) < 1 ? clip.End : Math.Ceiling(clip.End - 1e-6), clip.Track); return true;
            case "pl-deselect":
                Unpick();
                return true;
            case "pl-mute": ToggleMute(clip.Track); return true;
            case "pl-solo": Solo(clip.Track); return true;
            case "pl-hear": host.Hear(muted); return true;
            case "pl-rename" when !host.Locked: host.Style(clip); return true;
            default: return false;
        }
    }

    private void RightDown(Point p, int track, bool touch)
    {
        TrackClip? hit = ClipAt(p);
        MenuBar = BarOf(p.X);
        if (hit is null && (!RackGestures.Nectar || host.Locked))
        {
            host.LaneMenu(track, MenuBar);
            return;
        }

        askLane = hit is null ? (track, MenuBar, p) : null;

        if (hit is not null)
        {
            Rect box = Box(hit.Track, hit.At, hit.Span);
            bool onName = p.X - Math.Max(box.Left, Names) <= RackGestures.NameWidth(box.Width), alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
            if (RackGestures.RightClick(RackGestures.Nectar, touch, alt, onName, hit.Whole || host.Locked) == ClipRightClick.Menu)
            {
                if (!picks.Contains(hit.Key)) picks.Clear();
                chosen = hit.Key;
                host.Chose(hit);
                InvalidateVisual();
                host.ClipMenu(hit);
                return;
            }
        }

        sweep = new Sweep(null, 0, 0, [], hit is null ? [] : [hit]);
        InvalidateVisual();
        CaptureMouse();
    }

    private void RulerDown(MouseButtonEventArgs e, Point p)
    {
        if (p.X < Names)
        {
            if (e.ChangedButton != MouseButton.Left || muted.Count == 0) return;
            if (HearRect.Contains(p)) host.Hear(muted);
            else if (ClearRect.Contains(p)) ClearMutes();
            return;
        }

        if (flags.At(p) is >= 0 and var flag)
        {
            if (MarkersOf?.Invoke() is not { } place) return;
            if (e.ChangedButton == MouseButton.Right) SectionMenus.Open(this, MarkerMenus.Items(place, flag), "marker");
            else if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2) MarkerMenus.Rename(place, flag);
            else if (e.ChangedButton == MouseButton.Left)
            {
                flags.Press(flag, p.X);
                CaptureMouse();
            }

            return;
        }

        if (e.ChangedButton == MouseButton.Right) host.SectionMenu(sections, loop, BarOf(p.X));
        if (e.ChangedButton != MouseButton.Left) return;
        if (p.Y < SectionHeight && SongSections.At(sections, BarOf(p.X)) is >= 0 and var index)
        {
            if (e.ClickCount == 2) host.RenameSection(sections, index);
            else host.Loop(LoopRange.Of(sections[index].At, sections[index].Last));
            return;
        }

        rulerPress = p.X;
        CaptureMouse();
    }

    private void Cancel()
    {
        if (!Busy && rulerPress is null && !flags.Held) return;
        flags.Cancel();
        (drag, sweep, rulerPress, loopDraft, askLane, frame, frameTo, going) = (null, null, null, null, null, null, null, []);
        InvalidateVisual();
    }

    // the shape of the curve over the body of its clip, on its own range of values
    private void DrawCurve(DrawingContext dc, TrackClip clip, CurvePart curve, Rect box, Color colour)
    {
        if (box.Width < 3 || AutomationModel.Parse(curve.Curve, curve.Range.Decimals) is not { } points || curve.Last >= points.Count) return;
        double top = box.Top + (box.Height >= 20 ? StudioSizes.ClipHead + 2 : 2), high = Math.Max(2, box.Bottom - top - 3);
        (double low, double most) = (points.Min(p => AutomationModel.PartOfValue(curve.Range, p.Value)), points.Max(p => AutomationModel.PartOfValue(curve.Range, p.Value)));
        Point At(double bar, double value) => new(
            Math.Clamp(BarX(bar + curve.Shift - 1), box.Left, box.Right),
            top + (high * (most - low < 1e-6 ? 0.5 : 1 - ((AutomationModel.PartOfValue(curve.Range, value) - low) / (most - low)))));
        StreamGeometry shape = new();
        using (StreamGeometryContext g = shape.Open())
        {
            IReadOnlyList<(double Bar, double Value)> path = curve.First == curve.Last
                ? [(points[curve.First].Bar, points[curve.First].Value)] : AutomationModel.DrawnPath([.. points.Skip(curve.First).Take(curve.Last - curve.First + 1)]);
            // the value before a clip that only sets one shows as a step
            double before = curve.First == curve.Last && curve.First > 0 ? points[curve.First - 1].Value : path[0].Value;
            g.BeginFigure(At(path[0].Bar, before), false, false);
            foreach ((double bar, double value) in path) g.LineTo(At(bar, value), true, true);
            g.LineTo(new Point(box.Right, At(path[^1].Bar, path[^1].Value).Y), true, true);
        }

        shape.Freeze();
        dc.DrawGeometry(null, new Pen(StudioMaterials.Solid(StudioMaterials.Mix(colour, Colors.White, 0.45)), 1.4), shape);
    }

    private void DrawClip(DrawingContext dc, TrackClip clip, bool picked, double dpi)
    {
        Rect box = Box(clip.Track, clip.At, clip.Span);
        if (box.Right < Names || box.Left > ActualWidth || box.Bottom < RulerHeight || box.Top > ActualHeight) return;
        Color colour = host.ColourOf(clip);
        StudioMaterials.Clip(dc, box, colour, picked ? StudioMaterials.ChosenClip : null, clip.Whole);
        bool headed = box.Height >= 20;
        if (clip.Curve is { } curve) DrawCurve(dc, clip, curve, box, colour);
        else if (headed && host.NotesOf(clip) is { } art) notes.Draw(dc, clip.Block + "\n" + clip.Pattern + clip.Drum, art, (clip.At, clip.Span), box, (Names, ActualWidth), barWidth, BarX, colour);
        double left = Math.Max(box.Left, Names) + 5, room = box.Right - 5 - left;
        if (room >= 14)
        {
            string name = clip.Whole ? clip.Name + " (whole song)" : clip.Name;
            dc.DrawText(Words(name, 9.5, clip.Whole ? StudioMaterials.LightInkBrush : StudioMaterials.DarkInkBrush, dpi, room), new Point(left, box.Top - 1));
        }

        if (muted.Contains(clip.Track) || (search.Length > 0 && !clip.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
            && !clip.Source.Contains(search, StringComparison.OrdinalIgnoreCase))) dc.DrawRectangle(Veil, null, box);
    }

    private void DrawRuler(DrawingContext dc, double w, double dpi, int first, int last, int step)
    {
        dc.DrawRectangle(StudioMaterials.RowBack, null, new Rect(0, 0, w, RulerHeight));
        dc.PushClip(new RectangleGeometry(new Rect(Names, 0, w - Names, RulerHeight)));
        foreach (SongSection s in sections)
        {
            double from = BarX(s.At - 1), to = BarX(s.At - 1 + s.Length);
            if (to < Names || from > w) continue;
            Rect band = new(from + 1, 1, Math.Max(2, to - from - 2), SectionHeight - 2);
            dc.DrawRoundedRectangle(SectionFill, null, band, 3, 3);
            double left = Math.Max(band.Left, Names) + 4, room = band.Right - 4 - left;
            if (room >= 12) dc.DrawText(Words(s.Name, 10, StudioMaterials.LightInkBrush, dpi, room), new Point(left, 0));
        }

        for (int bar = first; bar <= last; bar += step)
        {
            double x = Math.Round(BarX(bar)) + 0.5;
            dc.DrawLine(BarPen, new Point(x, BarsHeight - 8), new Point(x, BarsHeight));
            dc.DrawText(Words((bar + 1).ToString(CultureInfo.InvariantCulture), 11, StudioMaterials.DimInkBrush, dpi, step * barWidth), new Point(x + 3, SectionHeight + 3));
        }

        if ((loopDraft ?? loop) is { } looped)
        {
            double from = Math.Max(Names, BarX(looped.Start - 1)), to = Math.Min(w, BarX(looped.End));
            if (to > from) dc.DrawRectangle(LoopBar, null, new Rect(from, BarsHeight - 5, to - from, 5));
        }

        flags.Draw(dc, BarX, new Rect(Names, BarsHeight, w - Names, flags.Height), dpi);

        dc.Pop();
        dc.DrawText(Words(muted.Count == 0 ? "Tracks" : $"{muted.Count} muted", 10.5, StudioMaterials.DimInkBrush, dpi, Names - 92), new Point(8, SectionHeight + 4));
        if (muted.Count == 0) return;
        DrawKey(dc, HearRect, "Hear", dpi);
        DrawKey(dc, ClearRect, "Clear", dpi);
    }

    // the name of the clips of a track without a name of its own, when they all have the same one
    private string? OnlyName(int track)
    {
        string? found = null;
        foreach (TrackClip clip in clips)
        {
            if (clip.Track != track) continue;
            if (found is not null && found != clip.Name) return null;
            found = clip.Name;
        }

        return found;
    }

    private void DrawNames(DrawingContext dc, double h, double dpi)
    {
        dc.PushClip(new RectangleGeometry(new Rect(0, RulerHeight, Names, h - RulerHeight)));
        for (int track = 1; track <= Count; track++)
        {
            double top = Top(track);
            if (top > h || top + rowHeight < RulerHeight) continue;
            StudioMaterials.Head(dc, new Rect(0, top, Names, rowHeight - 1), null);
            bool named = names.TryGetValue(track, out string? name);
            string said = named ? name! : OnlyName(track) ?? $"Track {track.ToString(CultureInfo.InvariantCulture)}";
            FormattedText text = Words(said, 11.5, named ? StudioMaterials.LightInkBrush : StudioMaterials.DimInkBrush, dpi, Names - 40);
            dc.DrawText(text, new Point(10, top + ((rowHeight - text.Height) / 2)));
            StudioMaterials.Led(dc, new Point(Names - 13, top + (rowHeight / 2)), 4, muted.Contains(track) ? null : StudioMaterials.Green);
        }

        dc.Pop();
        dc.DrawLine(BarPen, new Point(Names - 0.5, 0), new Point(Names - 0.5, h));
        dc.DrawLine(BarPen, new Point(0, RulerHeight - 0.5), new Point(ActualWidth, RulerHeight - 0.5));
    }

    private readonly HeadGrab grab = new();

    private double? HeadX => playBar is { } now ? BarX(now - 1) : null;

    private bool OnHead(Point at) => HeadGrab.Over(at, HeadX, Names, SectionHeight, RulerHeight);

    private void DrawHead()
    {
        using DrawingContext dc = head.RenderOpen();
        if ((grab.Bar ?? playBar) is not { } now || ActualHeight <= RulerHeight) return;
        double x = BarX(now - 1);
        if (x < Names || x > ActualWidth) return;
        dc.DrawRectangle(StudioMaterials.PinkBrush, null, new Rect(x - 0.75, RulerHeight, 1.5, ActualHeight - RulerHeight));
        HeadGrab.DrawMark(dc, StudioMaterials.PinkBrush, x, RulerHeight);
    }

    private static void DrawKey(DrawingContext dc, Rect box, string word, double dpi)
    {
        StudioMaterials.Key(dc, box, null);
        FormattedText text = Words(word, 10.5, StudioMaterials.LightInkBrush, dpi, box.Width);
        dc.DrawText(text, new Point(box.X + ((box.Width - text.WidthIncludingTrailingWhitespace) / 2), box.Y + ((box.Height - text.Height) / 2)));
    }

    private static FormattedText Words(string text, double size, Brush brush, double dpi, double room) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, brush, dpi)
        {
            MaxTextWidth = Math.Max(1, room),
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
        };

    private void ZoomBars(double steps, double anchor)
    {
        (barWidth, scrollBars) = ArrangementZoom.Zoom(barWidth, scrollBars, Math.Max(0, anchor), steps);
        Clamp();
        InvalidateVisual();
    }

    private readonly HandPan hand = new();

    /// <summary>Takes hold of the tracks: the middle button goes down.</summary>
    /// <param name="p">The mouse.</param>
    internal void TakeHand(Point p)
    {
        hand.Take(p, scrollBars * barWidth, scrollY);
        Cursor = Cursors.ScrollAll;
        CaptureMouse();
    }

    /// <summary>Moves the tracks along with the mouse while they are held.</summary>
    /// <param name="p">The mouse.</param>
    /// <returns>Whether they are held.</returns>
    internal bool HandTo(Point p)
    {
        if (!hand.Held) return false;
        (double x, double y) = hand.To(p);
        (scrollBars, scrollY) = (x / barWidth, y);
        Clamp();
        InvalidateVisual();
        return true;
    }

    /// <summary>Whether the start of the chosen clip is in view, and of which block it is (for a test).</summary>
    /// <returns>The block, or null.</returns>
    internal string? ChosenInView()
    {
        if (clips.FirstOrDefault(c => c.Key == chosen) is not { } clip) return null;
        double x = BarX(clip.At - 1), y = Top(clip.Track);
        return x >= Names && x < ActualWidth && y >= RulerHeight && y < ActualHeight ? clip.Block : null;
    }

    /// <summary>Chooses the first clip of a block and brings it into view.</summary>
    /// <param name="block">The block.</param>
    public void ShowClip(string block)
    {
        if (clips.Where(c => c.Block == block).OrderBy(c => c.At).FirstOrDefault() is not { } clip) return;
        chosen = clip.Key;
        double top = (clip.Track - 1) * rowHeight, room = Math.Max(rowHeight, ActualHeight - RulerHeight);
        if (top < scrollY) scrollY = top;
        else if (top + rowHeight > scrollY + room) scrollY = top + rowHeight - room;
        double at = axis.Measures(clip.At - 1);
        if (at < scrollBars || at > scrollBars + (Math.Max(0, ActualWidth - Names) / barWidth) - 1) scrollBars = Math.Max(0, at - 1);
        Clamp();
        InvalidateVisual();
    }

    private void Clamp()
    {
        scrollY = Math.Clamp(scrollY, 0, Math.Max(0, (Count * rowHeight) - Math.Max(0, ActualHeight - RulerHeight)));
        scrollBars = Math.Clamp(scrollBars, 0, axis.Measures(TimelineEdits.MaxBar));
    }

    private int Step()
    {
        int step = 1;
        while (step * barWidth < 36 && step < 4096) step *= 2;
        return step;
    }

    private double Top(int track) => RulerHeight + ((track - 1) * rowHeight) - scrollY;

    private int TrackAt(double y) => (int)Math.Floor((y - RulerHeight + scrollY) / rowHeight) + 1;

    private double BarX(double bar0) => Names + ((axis.Measures(bar0) - scrollBars) * barWidth);

    private double BarAt(double x) => axis.BarAt(scrollBars + ((x - Names) / barWidth));

    private int BarOf(double x) => Math.Max(1, (int)Math.Floor(BarAt(x)) + 1);

    private Rect Box(int track, double at, double span)
    {
        double left = BarX(at - 1), right = BarX(at - 1 + span);
        return new Rect(left + 0.5, Top(track) + 1, Math.Max(2, right - left - 1), rowHeight - 2);
    }

    private sealed record Drag(TrackClip Clip, Part Part, double From, double At, double Span, int Track, bool Copy);

    private sealed record Sweep(PatternItem? Item, int Track, int Length, List<int> Places, List<TrackClip> Wiped);
}
