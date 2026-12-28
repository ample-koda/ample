using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The Playlist in AMPLE Metal: low lines under dark heads of groups that open and close, and the notes in the clips. The other themes draw none of this. Closing a group is a matter of the
/// view: the song is not changed.
/// </summary>
public sealed partial class PlaylistView
{
    private readonly ClipNotes clipNotes = new();

    /// <summary>Gets or sets what gives the notes of a block as a small drawing (AMPLE Metal).</summary>
    internal Func<string, NoteArt?>? NoteArtOf { get; set; }

    /// <summary>Closes every group, or opens them all.</summary>
    /// <param name="closed">True to close them.</param>
    public void CloseGroups(bool closed)
    {
        folds.SetAll(ShownGroups().Select(g => g.Title).Concat(pendingGroups.Select(g => g.Shown)), !closed);
        BuildRows();
        ClampScroll();
        InvalidateVisual();
    }

    /// <summary>Makes the bars wider or narrower, as Ctrl with the wheel does, around the middle of the view.</summary>
    /// <param name="steps">The steps; a positive number is wider.</param>
    public void ZoomBars(double steps)
    {
        (barWidth, scrollBars) = ArrangementZoom.Zoom(barWidth, scrollBars, Math.Max(0, (ActualWidth - HeaderWidth) / 2), steps);
        ClampScroll();
        InvalidateVisual();
    }

    /// <summary>Gets the kind and the name of each row, from the top (a test).</summary>
    internal IEnumerable<string> RowNames => rows.Select(r => $"{r.Kind} {r.Text}");

    /// <summary>Shows all bars of the song.</summary>
    public void FitSong()
    {
        double room = ActualWidth - HeaderWidth;
        if (room < 100) return;
        barWidth = Math.Clamp((room - 6) / Math.Max(1, axis.Measures(LastBar())), ArrangementZoom.MinBarWidth, 60);
        scrollBars = 0;
        ClampScroll();
        InvalidateVisual();
    }

    private bool fitted;

    // AMPLE Metal opens a song with all its bars in view; after that the zoom is what the person makes of it
    private void FitSongOnce()
    {
        double room = ActualWidth - HeaderWidth;
        if (fitted || !StudioMaterials.On || layout.Lines.Count == 0 || room < 100) return;
        fitted = true;
        barWidth = Math.Clamp((room - 6) / Math.Max(1, axis.Measures(LastBar())), ArrangementZoom.MinBarWidth, barWidth);
        scrollBars = 0;
    }

    private void ToggleGroup(string title)
    {
        folds.Set(title, !folds.IsOpen(title));
        BuildRows();
        ClampScroll();
        InvalidateVisual();
    }

    // The rows of AMPLE Metal. A line with more than one sound (what goes into one bus) has a row for each sound,
    // under the group of that sound. A bus that holds one whole group has its keys on the head of that group; another bus has a row of its own.
    private List<Row> GroupedRows(Dictionary<string, PlaylistLine> byId)
    {
        List<(string Title, PlaylistGroup? From, List<Row> Rows, PlaylistLine? Head)> groups = [];
        foreach (PlaylistGroup group in ShownGroups())
        {
            foreach (string id in group.Lines)
            {
                if (!byId.TryGetValue(id, out PlaylistLine? line)) continue;
                List<string> parts = PartsOf(line);
                List<Row> own = Under(group.Title, group);
                int at = groups.FindIndex(g => g.Title == group.Title);
                if (parts.Count > 1 && groups[at].Head is null && parts.TrueForAll(p => (BlockGroups.Of(pendingGroups, p)?.Shown ?? group.Title) == group.Title))
                {
                    groups[at] = groups[at] with { Head = line };   // the bus of the whole group: its head has the keys of the line
                }
                else
                {
                    own.Add(new Row(RowKind.Line, LineHeight, line, null, line.Name) { Parts = parts.Count > 1 });
                }

                AddChain(own, line);
                if (parts.Count < 2) continue;
                foreach (string part in parts) Under(BlockGroups.Of(pendingGroups, part)?.Shown ?? group.Title, group).Add(new Row(RowKind.Part, LineHeight, line, part, part));
            }
        }

        // the groups of the board in their own order, then the other ones
        List<Row> list = [];
        foreach ((string title, PlaylistGroup? from, List<Row> under, PlaylistLine? line) in groups.OrderBy(g => pendingGroups.ToList().FindIndex(b => b.Shown == g.Title) is >= 0 and var at ? at : int.MaxValue))
        {
            string? id = pendingGroups.FirstOrDefault(b => b.Shown == title)?.Id;
            List<Row> seen = [.. under.Where(r => r.Line is not { } owner || ShowsLine(title, owner))];
            if (seen.Count == 0 && HidesEmptyGroups) continue;
            // a group with only some sounds of a line has no keys and no clips for the whole of it
            List<PlaylistLine> members = under.Exists(r => r.Kind == RowKind.Part) && line is null ? [] : [.. under.Select(r => r.Line).OfType<PlaylistLine>().Distinct()];
            list.Add(new Row(RowKind.Group, GroupHeight, line, null, title) { Key = title, Members = members, Group = id, Count = under.Count(r => r.Kind == RowKind.Part || r is { Kind: RowKind.Line, Parts: false }), Partial = from?.Partial == true });
            list.AddRange(seen);
        }

        return list;

        List<Row> Under(string title, PlaylistGroup from)
        {
            int at = groups.FindIndex(g => g.Title == title);
            if (at >= 0) return groups[at].Rows;
            groups.Add((title, from.Title == title ? from : null, [], null));
            return groups[^1].Rows;
        }
    }

    // the sounds of a line, in the order of its clips
    private static List<string> PartsOf(PlaylistLine line) => [.. line.Sources.Select(s => s.Block).OfType<string>().Where(b => line.Clips.Any(c => c.Source == b || c.Block == b)).Distinct(StringComparer.Ordinal)];

    private static bool ShowsClip(Row row, PlaylistClip clip) => row.Kind == RowKind.Part ? clip.Source == row.Block || clip.Block == row.Block : !row.Parts;

    private void DrawPartHead(DrawingContext dc, Row row, PlaylistLine line, string part, bool heard, double top, double dpi)
    {
        dc.DrawRectangle(StudioMaterials.RowBack, null, new Rect(0, top, NameWidth, row.Height));
        if (part == SelectedBlock || (SelectedClip() is { } clip && line.Clips.Contains(clip) && ShowsClip(row, clip))) dc.DrawRectangle(StudioMaterials.Solid(Color.FromArgb(0x50, 0xF0, 0x56, 0x8F)), null, new Rect(4, top, NameWidth - 4, row.Height - 1));
        dc.DrawRectangle(StudioMaterials.Solid(BlockColour(part, line)), null, new Rect(0, top, 4, row.Height - 1));
        dc.DrawText(Text(part, SmallFace, 12, heard ? StudioMaterials.LightInkBrush : StudioMaterials.DimInkBrush, dpi, NameWidth - 34), new Point(26, top + 3));
    }

    private static Rect HeadMute(double top) => new(NameWidth - 42, top + 1.5, 18, 14);

    private static Rect HeadSolo(double top) => new(NameWidth - 21, top + 1.5, 18, 14);

    // a click on the head of a group: its keys, the menu of its bus, or open and close
    private void GroupDown(MouseButtonEventArgs e, Point at, Row head)
    {
        double top = RowTop(head);
        Choose(head.Line, null);
        if (e.ChangedButton == MouseButton.Right)
        {
            if (head.Line is { } line) LineMenu(line);
            else OpenMenu([LinesItem()]);
        }
        else if (head.Line is { } muting && HeadMute(top).Contains(at)) ToggleMute(muting.Id);
        else if (head.Line is { } soloing && HeadSolo(top).Contains(at)) ToggleSolo(soloing.Id);
        else if (head.Line is null && HasGroupKeys(head) && HeadMute(top).Contains(at)) ToggleGroupMarks(muted, head);
        else if (head.Line is null && HasGroupKeys(head) && HeadSolo(top).Contains(at)) ToggleGroupMarks(soloed, head);
        else ToggleGroup(head.Key ?? head.Text);
    }

    // the colour of a head: that of its group on the board, else that of its first line with one
    private Color? GroupColour(Row row)
    {
        if (row.Group is { } id && groupColours.OfGroup(id) is { } own) return own;
        if (layout.Groups.FirstOrDefault(g => g.Title == row.Key) is not { } group) return null;
        // the tint of one line is not that of its group
        return layout.Lines.Where(l => group.Lines.Contains(l.Id)).SelectMany(l => l.Blocks.Prepend(l.TakeBlock))
            .Select(groupColours.OfGroupOf).FirstOrDefault(c => c is not null);
    }

    private void DrawGroupHead(DrawingContext dc, Row row, double top, double dpi)
    {
        dc.DrawRectangle(StudioMaterials.GroupBack, null, new Rect(0, top, NameWidth, row.Height));
        if (GroupColour(row) is { } colour) dc.DrawRectangle(StudioMaterials.Solid(colour), null, new Rect(0, top, NameWidth, 1));
        double right = NameWidth - 8;
        if (row.Line is { } line)
        {
            string key = LineKey(line);
            if (key == selectedLine && SelectedStep is null && selectedClip is null) dc.DrawRectangle(StudioMaterials.Solid(Color.FromArgb(0x50, 0xF0, 0x56, 0x8F)), null, new Rect(0, top + 1, NameWidth, row.Height - 1));
            DrawToggle(dc, HeadMute(top), "M", muted.Contains(key) ? MuteOn : null, dpi);
            DrawToggle(dc, HeadSolo(top), "S", soloed.Contains(key) ? SoloOn : null, dpi);
            if (buildStates.Count > 0 && PlaylistModel.LineState(line, buildStates) is { } build) dc.DrawEllipse(StateBrush(build.Kind), StudioMaterials.Edge, new Point(NameWidth - 66, top + (row.Height / 2)), 3, 3);
            if (line.TakeBlock is { } take && take == playingBlock) dc.DrawRectangle(Accent, null, new Rect(0, top, 4, row.Height));
            right = NameWidth - 48;
        }
        else if (HasGroupKeys(row))
        {
            DrawGroupKeys(dc, row, top, dpi);
            right = NameWidth - 48;
        }

        if (row.Count > 0) StudioMaterials.Arrow(dc, new Point(11, top + (row.Height / 2)), folds.IsOpen(row.Text));
        dc.DrawText(Text(row.Text, Face, 11.5, StudioMaterials.LightInkBrush, dpi, right - 50), new Point(20, top + 2));
        if (row.Count == 0) return;
        FormattedText count = Text(row.Count.ToString(CultureInfo.InvariantCulture), SmallFace, 11, StudioMaterials.DimInkBrush, dpi, 30);
        dc.DrawText(count, new Point(right - count.Width, top + 2));
    }

    private void DrawLineHead(DrawingContext dc, Row row, PlaylistLine line, string key, Color? colour, bool heard, double top, double dpi)
    {
        dc.DrawRectangle(StudioMaterials.RowBack, null, new Rect(0, top, NameWidth, row.Height));
        if (key == selectedLine) dc.DrawRectangle(StudioMaterials.Solid(Color.FromArgb(0x50, 0xF0, 0x56, 0x8F)), null, new Rect(4, top, NameWidth - 4, row.Height - 1));
        dc.DrawRectangle(StudioMaterials.Solid(colour ?? StudioMaterials.Pink), null, new Rect(0, top, 4, row.Height - 1));
        StudioMaterials.Arrow(dc, new Point(12, top + (LeastLine / 2)), open.Contains(key));
        bool state = buildStates.Count > 0;
        dc.DrawText(Text(line.Name, SmallFace, 12, heard ? StudioMaterials.LightInkBrush : StudioMaterials.DimInkBrush, dpi, NameWidth - 68 - (state ? 10 : 0)), new Point(20, top + 3));
        if (state && PlaylistModel.LineState(line, buildStates) is { } build) dc.DrawEllipse(StateBrush(build.Kind), StudioMaterials.Edge, new Point(NameWidth - 50, top + (LeastLine / 2)), 3, 3);
        DrawToggle(dc, MuteRect(top), "M", muted.Contains(key) ? MuteOn : null, dpi);
        DrawToggle(dc, SoloRect(top), "S", soloed.Contains(key) ? SoloOn : null, dpi);
        if (line.TakeBlock is { } take && take == playingBlock) dc.DrawRectangle(Accent, null, new Rect(0, top, 4, row.Height - 1));
    }

    // the words that have no room on a low line
    private string? HeadTip(Point at)
    {
        if (at.X >= NameWidth || at.Y < RulerHeight || RowAt(at.Y) is not { } row) return null;
        if (row.Kind == RowKind.Line && row.Line is { } line) return $"{line.Name}: {Summary(line)}";
        if (row is { Kind: RowKind.Loose, Block: { } loose }) return $"{loose}: {row.Text}";
        if (row is { Kind: RowKind.Group, Line: { } bus }) return $"{row.Text}: all go into {bus.Name}. M and S are for the whole group. {Summary(bus)}";
        return row is { Kind: RowKind.Group, Group: not null } ? $"{row.Text}: a group of the board{(row.Partial ? ", holds a part of a line" : string.Empty)}" : null;
    }
}
