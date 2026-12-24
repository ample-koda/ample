using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The detail rows of an open chain (plan/native-studio-gaps.md L1.2, L1.3): an automation curve whose points are dragged in the lane (double click adds or removes
/// one), the sections of a drum song (drag to move, drag the right edge to resize, right click for more) and one row per channel of a sequencer. Every change is one
/// parameter of the block, so Undo takes it back.
/// </summary>
public sealed partial class PlaylistView
{
    private const double CurveHeight = 40;
    private const double PointReach = 7;
    private DetailDrag? detailDrag;

    /// <summary>Raised to write a parameter of a block from a detail row; an empty value takes the parameter away.</summary>
    public event Action<string, string, string>? DetailChanged;

    /// <summary>Gets or sets what reads the file a sequencer names (the caller resolves it inside the project); null shows no channels.</summary>
    public Func<string, string?>? ReadSequence { get; set; }

    /// <summary>Gets or sets what gives the patterns and notes of a tracker block; it answers at once, with null while they are worked out (<see cref="TrackerRead"/> follows).</summary>
    public Func<string, Ample.Engine.Tracker.TrackerArrangement?>? ReadTracker { get; set; }

    /// <summary>The patterns of a tracker block are there now: the rows are made again.</summary>
    public void TrackerRead()
    {
        if (pendingDoc is null) return;
        BuildRows();
        InvalidateVisual();
    }

    /// <summary>Raised to change the sequence a sequencer keeps in the song: the block, and the change of its sequence text (null: no change).</summary>
    public event Action<string, Func<string, SongEditContext, SongEditResult>>? SequenceEdited;

    private IEnumerable<Row> DetailRowsOf(PlaylistLine line)
    {
        if (pendingDoc is not { } doc) yield break;
        foreach (string block in line.Blocks)
        {
            foreach (PlaylistDetail detail in PlaylistDetailRows.For(doc, block, ReadSequence, ReadTracker, effectSpec))
            {
                double height = detail.Kind == PlaylistDetailKind.Curve ? CurveHeight : SubHeight;
                yield return new Row(RowKind.Detail, height, line, block, detail.Label) { Detail = detail };
            }
        }
    }

    private static double CurveY(double top, double height, AutoRange range, double value) =>
        top + height - 4 - (AutomationModel.PartOfValue(range, value) * (height - 8));

    private static double CurveValue(double top, double height, AutoRange range, double y) =>
        AutomationModel.ValueOfPart(range, (top + height - 4 - y) / Math.Max(1, height - 8));

    // what the row shows now: the draft of a drag, else what the song says
    private IReadOnlyList<AutoPoint> PointsOf(PlaylistDetail d) => detailDrag is { } g && g.Detail == d && g.Points is { } p ? p : d.Points;

    private IReadOnlyList<PatternSection> SectionsOf(PlaylistDetail d) => detailDrag is { } g && g.Detail == d && g.Sections is { } s ? s : d.Sections;

    private IReadOnlyList<PlaylistPiece> PiecesOf(PlaylistDetail d)
    {
        if (d.Kind == PlaylistDetailKind.Channel) return detailDrag is { } g && g.Detail == d && g.Clips is { } c ? c : d.Clips;
        int shown = (int)Math.Ceiling(BarAt(ActualWidth)) + 1;
        if (d.Again is { } clips)
        {
            // the song of patterns begins again in every clip
            return [.. clips.SelectMany(c => PlaylistDetailRows.Pieces(SectionsOf(d), d.Start + c.Offset, Math.Min(shown, d.Start + c.Offset + c.Bars - 1)))];
        }

        return PlaylistDetailRows.Pieces(SectionsOf(d), d.Start, Math.Min(shown, d.Start + Math.Max(1, layout.SongBars) - 1));
    }

    private void DrawDetail(DrawingContext dc, Row row, double w, double dpi)
    {
        if (row.Detail is not { } d) return;
        double top = RowTop(row);
        if (d.Kind == PlaylistDetailKind.Curve && d.Range is { } range)
        {
            IReadOnlyList<AutoPoint> points = PointsOf(d);
            Point At(AutoPoint p) => new(BarX(p.Bar + d.Start - 2 + d.Late), CurveY(top, row.Height, range, p.Value));   // where it is heard
            Point previous = new(HeaderWidth, At(points[0]).Y);
            foreach ((double bar, double value) in AutomationModel.DrawnPath(points))   // a segment shape is drawn as the engine plays it
            {
                Point next = new(BarX(bar + d.Start - 2 + d.Late), CurveY(top, row.Height, range, value));
                dc.DrawLine(SendPen, previous, next);
                previous = next;
            }

            dc.DrawLine(SendPen, previous, new Point(Math.Max(previous.X, w), previous.Y));
            foreach (AutoPoint p in points) dc.DrawEllipse(Accent, null, At(p), 3.5, 3.5);
            if (IsChosen(row)) dc.DrawEllipse(null, SendPen, At(points[Math.Clamp(chosenItem, 0, points.Count - 1)]), 6, 6);
            return;
        }

        if (d.Kind is PlaylistDetailKind.Patterns or PlaylistDetailKind.Notes)
        {
            DrawTracker(dc, row, d, top, w, dpi);
            return;
        }

        foreach (PlaylistPiece piece in PiecesOf(d))
        {
            Rect box = new(BarX(piece.At - 1) + 1, top + 3, Math.Max(2, BarX(piece.At - 1 + piece.Bars) - BarX(piece.At - 1) - 2), row.Height - 6);
            if (box.Right < HeaderWidth || box.Left > w) continue;
            (Brush fill, _) = ClipColours(types.GetValueOrDefault(d.Block) ?? string.Empty);
            bool marked = IsChosen(row) && (d.Kind == PlaylistDetailKind.Drums ? piece.Index == chosenItem : d.Clips.ElementAtOrDefault(chosenItem) == piece);
            dc.DrawRoundedRectangle(fill, marked ? SendPen : null, box, 3, 3);
            double left = Math.Max(box.Left, HeaderWidth) + 4, room = box.Right - 4 - left;
            if (room >= 16) dc.DrawText(Text(piece.Name, SmallFace, 10, TextBrush, dpi, room), new Point(left, box.Top + 1));
        }
    }

    // the borders of the patterns stand on the frames where they begin, which need not be a bar line
    private void DrawTracker(DrawingContext dc, Row row, PlaylistDetail d, double top, double w, double dpi)
    {
        (Brush fill, _) = ClipColours("tracker");
        if (d.Kind == PlaylistDetailKind.Notes)
        {
            if (d.Notes.Count == 0) return;
            int low = d.Notes.Min(n => n.Pitch), high = d.Notes.Max(n => n.Pitch);
            foreach (Ample.Engine.Tracker.TrackerSpanNote note in d.Notes)
            {
                double left = BarX(note.At), right = Math.Max(left + 1.5, BarX(note.At + note.Bars));
                if (right < HeaderWidth || left > w) continue;
                double part = high == low ? 0.5 : (note.Pitch - low) / (double)(high - low);
                dc.DrawRectangle(fill, null, new Rect(Math.Max(left, HeaderWidth), top + row.Height - 6 - (part * (row.Height - 10)), right - Math.Max(left, HeaderWidth), 2.5));
            }

            return;
        }

        foreach (Ample.Engine.Tracker.TrackerSpan span in d.Spans)
        {
            double from = BarX(span.At), to = BarX(span.At + span.Bars);
            if (to < HeaderWidth || from > w) continue;
            Rect box = new(from + 0.5, top + 3, Math.Max(1, to - from - 1), row.Height - 6);
            dc.DrawRoundedRectangle(fill, null, box, 2, 2);
            double left = Math.Max(box.Left, HeaderWidth) + 4, room = box.Right - 4 - left;
            if (room >= 16) dc.DrawText(Text(span.Name, SmallFace, 10, TextBrush, dpi, room), new Point(left, box.Top + 1));
        }
    }

    private void DrawDetailHeader(DrawingContext dc, Row row, double top, double dpi)
    {
        dc.DrawText(Text(row.Text, SmallFace, 10.5, IsChosen(row) ? TextBrush : Muted, dpi, NameWidth - 40), new Point(36, top + 4));
        if (row.Detail is { Kind: PlaylistDetailKind.Curve, Range: { } range })
        {
            string span = string.Create(CultureInfo.InvariantCulture, $"{range.Min} to {range.Max} {range.Unit}");
            dc.DrawText(Text(span, SmallFace, 9.5, Muted, dpi, NameWidth - 40), new Point(36, top + 20));
        }
    }

    private bool DetailDown(MouseButtonEventArgs e, Point at, Row? row)
    {
        if (row is not { Kind: RowKind.Detail, Detail: { } d }) return false;
        ChooseDetail(row);
        Focus();
        if (d.Kind == PlaylistDetailKind.Channel && at.X >= HeaderWidth && !(e.ChangedButton == MouseButton.Left && e.ClickCount == 2))
        {
            ChannelDown(e, at, d);
            return true;
        }

        if (at.X < HeaderWidth || d.Kind is PlaylistDetailKind.Channel or PlaylistDetailKind.Patterns or PlaylistDetailKind.Notes)
        {
            if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2) BlockOpened?.Invoke(d.Block);
            return true;
        }

        if (d.Kind == PlaylistDetailKind.Curve && d.Range is { } range && e.ChangedButton == MouseButton.Left)
        {
            CurveDown(e, at, row, d, range);
        }
        else if (d.Kind == PlaylistDetailKind.Drums)
        {
            DrumsDown(e, at, d);
        }

        return true;
    }

    private void CurveDown(MouseButtonEventArgs e, Point at, Row row, PlaylistDetail d, AutoRange range)
    {
        double top = RowTop(row);
        int hit = -1;
        for (int i = 0; i < d.Points.Count && hit < 0; i++)
        {
            Point p = new(BarX(d.Points[i].Bar + d.Start - 2 + d.Late), CurveY(top, row.Height, range, d.Points[i].Value));
            if ((p - at).Length <= PointReach) hit = i;
        }

        if (e.ClickCount == 2)
        {
            detailDrag = null;
            if (hit >= 0 && d.Points.Count > 1) WritePoints(d, d.Points.Where((_, i) => i != hit));
            else if (hit < 0) WritePoints(d, d.Points.Append(new AutoPoint(Snap(at.X, d), CurveValue(top, row.Height, range, at.Y))));
            return;
        }

        if (hit < 0) return;
        detailDrag = new(d, hit, false, at, top, row.Height);
        CaptureMouse();
    }

    // a point lands on a quarter of a bar, counted from the start of the block
    private double Snap(double x, PlaylistDetail d) => 1 + Math.Max(0, (Math.Round((BarAt(x) - d.Late) * 4) / 4) - (d.Start - 1));

    private void WritePoints(PlaylistDetail d, IEnumerable<AutoPoint> points) => DetailChanged?.Invoke(d.Block, d.Parameter, AutomationModel.Format(points));

    private void WriteSections(PlaylistDetail d, IReadOnlyList<PatternSection> sections) =>
        DetailChanged?.Invoke(d.Block, d.Parameter, DrumPatternSet.FormatSong(sections));

    private void DrumsDown(MouseButtonEventArgs e, Point at, PlaylistDetail d)
    {
        double bar = BarAt(at.X) + 1;
        PlaylistPiece? piece = PiecesOf(d).FirstOrDefault(p => bar >= p.At && bar < p.At + p.Bars);
        if (e.ChangedButton == MouseButton.Right)
        {
            DrumsMenu(d, piece?.Index ?? -1);
            return;
        }

        if (e.ChangedButton != MouseButton.Left || piece is null) return;
        bool edge = BarX(piece.At - 1 + piece.Bars) - at.X <= 6;
        detailDrag = new(d, piece.Index, edge, at, 0, 0);
        CaptureMouse();
    }

    private void DrumsMenu(PlaylistDetail d, int index)
    {
        List<object> items = [];
        if (index >= 0)
        {
            PatternSection section = d.Sections[index];
            items.Add(Item("Repeat this section", string.Empty, true, () => WriteSections(d, DrumPatternSet.AddSection(d.Sections, section.Name, section.Bars, index + 1))));
            foreach (string name in d.Patterns)
            {
                items.Add(Item("Play " + name + " here", string.Empty, name != section.Name,
                    () => WriteSections(d, DrumPatternSet.SetSectionName(d.Sections, index, name))));
            }

            items.Add(Item("Remove this section", string.Empty, d.Sections.Count > 1, () => WriteSections(d, DrumPatternSet.RemoveSection(d.Sections, index))));
        }

        foreach (string name in d.Patterns)
        {
            items.Add(Item("Add " + name + " at the end", string.Empty, true, () => WriteSections(d, DrumPatternSet.AddSection(d.Sections, name))));
        }

        OpenMenu(items);
    }

    // a clip of a channel: drag to move, drag its right edge to change its length, right-click for the menu (the web Playlist does the same)
    private void ChannelDown(MouseButtonEventArgs e, Point at, PlaylistDetail d)
    {
        double bar = BarAt(at.X) + 1;
        int local = -1;
        for (int i = 0; i < d.Clips.Count && local < 0; i++)
        {
            if (bar >= d.Clips[i].At && bar < d.Clips[i].At + d.Clips[i].Bars) local = i;
        }

        if (e.ChangedButton == MouseButton.Right)
        {
            ChannelMenu(d, local, (int)Math.Floor(bar));
            return;
        }

        if (e.ChangedButton != MouseButton.Left || local < 0 || !d.Embedded) return;
        PlaylistPiece piece = d.Clips[local];
        bool edge = BarX(piece.At - 1 + piece.Bars) - at.X <= 6;
        detailDrag = new(d, local, edge, at, 0, 0);
        CaptureMouse();
    }

    private void EditSequence(PlaylistDetail d, Func<string, SongEditContext, SongEditResult> edit) => SequenceEdited?.Invoke(d.Block, edit);

    private void ChannelMenu(PlaylistDetail d, int local, int bar)
    {
        List<object> items = [];
        if (!d.Embedded)
        {
            items.Add(Item("The clips are in a sequence file: edit them in the sequencer", string.Empty, false, () => { }));
        }
        else if (local >= 0)
        {
            PlaylistPiece piece = d.Clips[local];
            foreach (string name in d.Patterns)
            {
                items.Add(Item("Play " + name + " here", string.Empty, name != piece.Name, () => EditSequence(d, (t, c) => EmbeddedSequence.SetClip(t, c.Parse, d.Block, piece.Index, pattern: name))));
            }

            items.Add(Item("Delete this clip", string.Empty, true, () => EditSequence(d, (t, c) => EmbeddedSequence.RemoveClip(t, c.Parse, d.Block, piece.Index))));
        }
        else
        {
            int inside = Math.Max(1, bar - d.Start + 1);
            foreach (string name in d.Patterns)
            {
                int bars = d.PatternBars.GetValueOrDefault(name, 1);
                string where = Math.Max(d.Start, bar).ToString(CultureInfo.InvariantCulture);
                items.Add(Item("Add a clip of " + name + " at bar " + where, string.Empty, true, () =>
                    EditSequence(d, (t, c) => EmbeddedSequence.AddClip(t, c.Parse, d.Block, name, d.Track, inside, bars))));
            }
        }

        items.Add(Item("Open the sequencer", string.Empty, true, () => BlockOpened?.Invoke(d.Block)));
        OpenMenu(items);
    }

    private bool DetailMove(Point at)
    {
        if (detailDrag is not { } g) return false;
        PlaylistDetail d = g.Detail;
        if (d.Kind == PlaylistDetailKind.Channel)
        {
            if (Math.Abs(at.X - g.Press.X) < 4 && !g.Moved) return true;
            PlaylistPiece piece = d.Clips[g.Index];
            int delta = (int)Math.Round(BarAt(at.X) - BarAt(g.Press.X));
            PlaylistPiece next = g.Edge
                ? piece with { Bars = Math.Clamp(piece.Bars + delta, 1, SequenceEdits.MaxBar) }
                : piece with { At = Math.Clamp(piece.At + delta, d.Start, d.Start + SequenceEdits.MaxBar - 1) };
            detailDrag = g with { Clips = [.. d.Clips.Select((c, i) => i == g.Index ? next : c)], Moved = true };
            InvalidateVisual();
            return true;
        }

        if (d.Kind == PlaylistDetailKind.Curve && d.Range is { } range)
        {
            AutoPoint moved = new(Snap(at.X, d), CurveValue(g.Top, g.Height, range, at.Y));
            detailDrag = g with { Points = AutomationModel.Move(d.Points, g.Index, moved), Moved = true };
        }
        else
        {
            if (Math.Abs(at.X - g.Press.X) < 4 && !g.Moved) return true;
            PatternSection section = d.Sections[g.Index];
            IReadOnlyList<PatternSection> next;
            if (g.Edge)
            {
                next = DrumPatternSet.SetBars(d.Sections, g.Index, section.Bars + (int)Math.Round(BarAt(at.X) - BarAt(g.Press.X)));
            }
            else
            {
                int round = Math.Max(1, d.Sections.Sum(s => s.Bars));
                double into = Math.Max(0, BarAt(at.X) - (d.Start - 1)) % round;
                next = DrumPatternSet.MoveSection(d.Sections, g.Index, PlaylistDetailRows.DropIndex(d.Sections, g.Index, into));
            }

            detailDrag = g with { Sections = next, Moved = true };
        }

        InvalidateVisual();
        return true;
    }

    private bool DetailUp()
    {
        if (detailDrag is not { } g) return false;
        detailDrag = null;
        ReleaseMouseCapture();
        InvalidateVisual();
        if (g.Points is { } points && !points.SequenceEqual(g.Detail.Points)) WritePoints(g.Detail, points);
        if (g.Sections is { } sections && !sections.SequenceEqual(g.Detail.Sections)) WriteSections(g.Detail, sections);
        if (g.Clips is { } clips && clips[g.Index] != g.Detail.Clips[g.Index])
        {
            PlaylistPiece moved = clips[g.Index];
            int? at = g.Edge ? null : moved.At - g.Detail.Start + 1, bars = g.Edge ? moved.Bars : null;
            EditSequence(g.Detail, (t, c) => EmbeddedSequence.SetClip(t, c.Parse, g.Detail.Block, moved.Index, at, bars));
        }
        return true;
    }

    private sealed record DetailDrag(PlaylistDetail Detail, int Index, bool Edge, Point Press, double Top, double Height)
    {
        public bool Moved { get; init; }

        public IReadOnlyList<AutoPoint>? Points { get; init; }

        public IReadOnlyList<PatternSection>? Sections { get; init; }

        public IReadOnlyList<PlaylistPiece>? Clips { get; init; }
    }
}
