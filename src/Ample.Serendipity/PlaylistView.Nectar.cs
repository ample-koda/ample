using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// Drawing and wiping clips (issue 35), a drag with Shift that copies, and the mark on a clip without notes (issue 6). The scheme is the behaviour <c>mouse.scheme</c>; in the AMPLE
/// scheme the Playlist answers as it always did. One sweep is one change of the song, asked for when the button comes up; Escape asks for nothing.
/// </summary>
public sealed partial class PlaylistView
{
    private static readonly Pen SilentPen = DashedPen(StudioTheme.Rgb(0xE5, 0xA0, 0x00));
    private static readonly Pen GhostPen = DashedPen(StudioTheme.Rgb(0xFF, 0x4F, 0xA3));
    private static readonly Brush GhostFill = Frozen(StudioTheme.Argb(0x40, 0xFF, 0x4F, 0xA3));
    private static readonly Brush WipeFill = Frozen(StudioTheme.Argb(0x90, 0xE0, 0x3A, 0x3A));
    private static readonly Brush SilentText = Frozen(StudioTheme.Rgb(0xE5, 0xA0, 0x00));
    private const double SilentWidth = 86;   // the words "no notes here", which are a button

    private Dictionary<(string Block, int At), string> silent = [];   // the clips without a note, and why (L015)
    private readonly Dictionary<string, int> lastLength = new(StringComparer.Ordinal);   // the length of the clip of a line that was touched last
    private Sweep? sweep;

    // whether a clip that is copied plays the pattern again (the behaviour clip.place), or goes on in the notes as a second part does in the text
    private static bool Repeats => StudioBehaviour.Of("clip.place") == "repeat";
    private (PlaylistLine Line, int Bar)? hoverSpot;

    /// <summary>Raised to play a clip again on other bars: its block, its part, the first bar and the bars.</summary>
    public event Action<string, int, int, int>? ClipRepeatRequested;

    /// <summary>Raised to give a clip notes of its own, on a line of its own: its block and the part.</summary>
    public event Action<string, int>? ClipUniqueRequested;

    /// <summary>Raised to give a clip without notes the notes of the first clip of its block: the block and the part.</summary>
    public event Action<string, int>? ClipFillRequested;

    /// <summary>Raised to take several clips away in one change: the block and the part of each.</summary>
    public event Action<IReadOnlyList<(string Block, int Part)>>? ClipsRemoveRequested;

    /// <summary>Raised to place clips on a line in one change: the block, the first bars and the length of each.</summary>
    public event Action<string, IReadOnlyList<int>, int>? ClipsPlaceRequested;

    /// <summary>Gets why nothing is heard in a clip, or null when it has notes.</summary>
    /// <param name="clip">The clip.</param>
    /// <returns>The reason.</returns>
    internal string? SilenceOf(PlaylistClip clip) => clip.Fine ? null :
        silent.TryGetValue((clip.Source, clip.At), out string? why) || silent.TryGetValue((clip.Block, clip.At), out why) ? why : FileSilence(clip);

    // read from the warnings of the check, so the Playlist and the error list always say the same
    private void ReadSilence(AmpleDocument doc)
    {
        silent = [];
        foreach (Diagnostic d in doc.Diagnostics.Where(d => d.Code == "L015"))
        {
            if (ClipSilence.Read(d.Message) is { } said) silent[(said.Block, said.At)] = said.Why;
        }
    }

    // a press on the clips in the Nectar scheme; false when the Playlist answers as in the AMPLE scheme
    private bool NectarDown(MouseButtonEventArgs e, Point at, Row? row)
    {
        if (e.ChangedButton == MouseButton.Left && ToolDown(at)) return true;   // before the words of a silent clip: the tool was chosen
        if (ClipAt(at) is { } filled && e.ChangedButton == MouseButton.Left && SilenceOf(filled.Clip) is not null
            && SilentRect(ClipRect(RowAt(at.Y)!, filled.Clip.Start, filled.Clip.Span)).Contains(at))
        {
            Choose(filled.Line, filled.Clip);
            ClipFillRequested?.Invoke(filled.Clip.Block, filled.Clip.Index);   // the words are a button in both schemes: only a silent clip has them
            return true;
        }

        if (row is not { Kind: RowKind.Line, Line: { } line }) return false;
        if (e.ChangedButton == MouseButton.Right)
        {
            if (!RackGestures.Nectar) return false;
            if (ClipAt(at) is { } hit)
            {
                Rect box = ClipRect(row, hit.Clip.Start, hit.Clip.Span);
                bool onName = at.X - Math.Max(box.Left, HeaderWidth) <= RackGestures.NameWidth(box.Width);
                bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0, touch = e.StylusDevice is not null;
                if (RackGestures.RightClick(true, touch, alt, onName, hit.Clip.Implicit) == ClipRightClick.Menu) return false;
            }

            StartSweep(new Sweep(null, string.Empty, 0), at);
            CaptureMouse();
            return true;
        }

        if (e.ChangedButton != MouseButton.Left) return false;
        if (ClipAt(at) is { } chosen)
        {
            if (!RackGestures.Nectar || e.ClickCount != 2 || chosen.Clip.Implicit) return false;
            dragging = null;
            Choose(chosen.Line, chosen.Clip);
            // the notes of the clip, as in the web; a clip without notes has its menu here, because the right button deletes
            string? notes = chosen.Line.NoteSides.FirstOrDefault(s => s.Instrument == chosen.Clip.Block)?.Steps.FirstOrDefault(s => types.GetValueOrDefault(s) == "midi-clip");
            if (notes is not null) EditorRequested?.Invoke(notes, "notes");
            else ClipMenu(chosen.Line, chosen.Clip, (int)Math.Floor(BarAt(at.X)) + 1);
            return true;
        }

        if (!Draws) return false;
        if (e.ClickCount > 1) return true;   // the second click of a double click does not place a second clip
        if (ClipBlock(line) is not { } block || line.Clips.Any(c => c.Implicit)) return false;
        Choose(line, null, null);
        StartSweep(new Sweep(line, block, UsualLength(line)), at);
        CaptureMouse();
        return true;
    }

    private void StartSweep(Sweep made, Point at)
    {
        heldRevision = TextRevision();
        sweep = made;
        SweepTo(at);
    }

    private int UsualLength(PlaylistLine line) => lastLength.TryGetValue(LineKey(line), out int length) ? length : line.Clips.FirstOrDefault(c => !c.Implicit)?.Length ?? 4;

    // the sweep goes on: more clips one behind the other, or more clips to wipe
    private void SweepTo(Point at)
    {
        if (sweep is not { } s) return;
        if (s.Line is not { } line)
        {
            if (ClipAt(at) is { Clip.Implicit: false } hit) s.Wiped[(hit.Clip.Block, hit.Clip.Index)] = (hit.Clip.Start, hit.Clip.Span);
            InvalidateVisual();
            return;
        }

        int bar = Math.Max(1, (int)Math.Floor(BarAt(Math.Max(HeaderWidth, at.X))) + 1);
        int next = s.Places.Count == 0 ? bar : s.Places[^1] + s.Length;
        while (next <= bar && next + s.Length - 1 <= TimelineEdits.MaxBar)
        {
            int from = next;
            if (line.Clips.Any(c => from < c.At + c.Length && c.At < from + s.Length))
            {
                if (s.Places.Count == 0) s.Places.Add(from);   // the song says why it cannot be there
                break;
            }

            s.Places.Add(from);
            next += s.Length;
        }

        InvalidateVisual();
    }

    private bool NectarMove(Point at)
    {
        if (sweep is not null)
        {
            SweepTo(at);
            return true;
        }

        if (dragging is { Mode: DragMode.Move } d && RackGestures.Nectar && !d.Copy && (Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            dragging = d with { Copy = true };   // it stays a copy when Shift is let go
            InvalidateVisual();
        }

        (PlaylistLine, int)? spot = null;
        if (Draws && dragging is null && at.X >= HeaderWidth && ClipAt(at) is null && RowAt(at.Y) is { Kind: RowKind.Line, Line: { } line } && ClipBlock(line) is not null)
        {
            spot = (line, Math.Max(1, (int)Math.Floor(BarAt(at.X)) + 1));
        }

        if (spot != hoverSpot)
        {
            hoverSpot = spot;
            InvalidateVisual();
        }

        return false;
    }

    internal bool NectarUp()
    {
        if (sweep is not { } s) return false;
        sweep = null;
        ReleaseMouseCapture();
        InvalidateVisual();
        ReadChange();
        if (!StillThere(s))
        {
            Said?.Invoke(SongChanged);
            return true;
        }

        if (s.Line is { } line && s.Places.Count > 0)
        {
            lastLength[LineKey(line)] = s.Length;
            ClipsPlaceRequested?.Invoke(s.Block, s.Places, s.Length);
        }
        else if (s.Line is null && s.Wiped.Count > 0)
        {
            PlaylistClip? chosen = SelectedClip();
            long before = TextRevision();
            ClipsRemoveRequested?.Invoke([.. s.Wiped.Keys]);
            // a block that would lose all its clips keeps them
            if (TextRevision() != before && chosen is not null && s.Wiped.Keys.Count(k => k.Block == chosen.Block) is var taken && taken < (ClipsOf(chosen.Block)?.Count ?? 0))
            {
                Gone(chosen, chosen.Block, [.. s.Wiped.Keys.Where(k => k.Block == chosen.Block).Select(k => k.Part)]);
            }
        }

        return true;
    }

    // every clip of a wipe is the one that was touched; clips that are drawn have their line
    private bool StillThere(Sweep s)
    {
        bool Touched(PlaylistClip c) => s.Wiped.TryGetValue((c.Block, c.Index), out (double Start, double Span) was) && Stands(c, was.Start, was.Span);
        if (s.Line is not null) return layout.Lines.Any(l => ClipBlock(l) == s.Block);
        return layout.Lines.SelectMany(l => l.Clips).Where(Touched).Select(c => (c.Block, c.Index)).Distinct().Count() == s.Wiped.Count;
    }

    /// <inheritdoc/>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (hoverSpot is null && cutSpot is null) return;
        hoverSpot = null;
        cutSpot = null;
        InvalidateVisual();
    }

    // over the clips: what a click would place, what the sweep places or wipes, and the copy that follows the mouse
    private void DrawNectar(DrawingContext dc, double dpi)
    {
        void Ghost(PlaylistLine line, double at, double length, string text)
        {
            if (rows.FirstOrDefault(r => r.Kind is RowKind.Line or RowKind.Part && r.Line?.Id == line.Id) is not { } row) return;
            Rect box = ClipRect(row, at, length);
            dc.DrawRoundedRectangle(GhostFill, GhostPen, box, 4, 4);
            if (box.Width > 24) dc.DrawText(Text(text, SmallFace, 11.5, TextBrush, dpi, box.Width - 12), new Point(box.Left + 6, box.Top + ((box.Height - 16) / 2)));
        }

        if (sweep is { Line: { } placed } s) foreach (int at in s.Places) Ghost(placed, at, s.Length, placed.Name);
        else if (sweep is null && dragging is null && hoverSpot is { } spot && IsMouseOver) Ghost(spot.Line, spot.Bar, UsualLength(spot.Line), spot.Line.Name);
        if (sweep is { Line: null } wipe)
        {
            foreach (Row row in rows.Where(r => r.Kind is RowKind.Line or RowKind.Part && r.Line is not null))
            {
                foreach (PlaylistClip clip in row.Line!.Clips.Where(c => wipe.Wiped.ContainsKey((c.Block, c.Index)) && ShowsClip(row, c)))
                {
                    dc.DrawRoundedRectangle(WipeFill, null, ClipRect(row, clip.Start, clip.Span), 4, 4);
                }
            }
        }

        if (dragging is { Copy: true } copy && layout.Lines.FirstOrDefault(l => l.Clips.Any(c => c.Block == copy.Block && c.Index == copy.Index)) is { } from)
        {
            Ghost(from, copy.At, copy.Length, $"Copy to {SaidPlace(copy.At)}");
        }

        DrawCut(dc);
        if (drop is { } sound) DrawDrop(dc, sound, dpi);
    }

    private static Rect SilentRect(Rect box) => new(Math.Max(box.Left, box.Right - SilentWidth - 4), box.Top, Math.Min(SilentWidth, box.Width), box.Height);

    // a clip without notes is not filled: a dashed edge, a mark and the words that put notes in it
    private void DrawSilence(DrawingContext dc, PlaylistClip clip, Rect box, double dpi)
    {
        if (SilenceOf(clip) is null) return;
        dc.DrawRoundedRectangle(Back, SilentPen, box, 4, 4);
        FormattedText words = Text(box.Width >= 150 && !IsSoundFile(clip.Block) ? "! no notes here" : "! silent", SmallFace, 10.5, SilentText, dpi, SilentWidth * 2);
        if (words.Width > box.Width - 12) words = Text("!", SmallFace, 10.5, SilentText, dpi, SilentWidth);   // no room for the word: the mark alone, whole
        if (words.Width > box.Width - 4) return;
        double left = Math.Max(box.Left + ((box.Width - words.Width) / 2), box.Right - words.Width - 8);
        dc.DrawText(words, new Point(left, box.Top + ((box.Height - words.Height) / 2)));
    }

    // a sweep of the mouse: the clips it places on a line, or (no line) the clips it wipes
    private sealed record Sweep(PlaylistLine? Line, string Block, int Length)
    {
        public List<int> Places { get; } = [];

        public Dictionary<(string Block, int Part), (double Start, double Span)> Wiped { get; } = [];
    }
}
