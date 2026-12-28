using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>
/// A song with many lines in the Playlist: its groups are closed and lines without a group stand in blocks of 16 (<see cref="ManyLines"/>). A closed group is one bar with its name, the
/// number of lines, a meter, M and S for all of them and their clips small. The chosen line, the soloed lines and the groups that were opened stay in view.
/// </summary>
public sealed partial class PlaylistView
{
    private readonly FoldState folds = new();
    private readonly DrawingVisual groupLevels = new();   // on its own layer: a meter that moves does not draw the rows again
    private readonly Dictionary<string, IReadOnlyList<BandClip>> smallClips = new(StringComparer.Ordinal);   // by group, for the rows as they are
    private HashSet<string> known = [];      // the lines of the song before, to see a new one
    private HashSet<string> sounding = [];   // the lines with a clip at the playhead ("only what sounds")
    private double soundingAt = double.NaN;
    private string search = string.Empty;
    private bool levelsDrawn;
    private (string Choice, int From) many;   // the choice the rows were made with

    /// <summary>Gets or sets what gives the level (0 to 1) of an input of a mixer now: the mixer and the input from 0.</summary>
    internal Func<string, int, float>? LevelOf { get; set; }

    /// <summary>Gets or sets what is looked for: only the lines with it in their name or in one of their blocks are in view. Empty: every line.</summary>
    internal string Search
    {
        get => search;
        set
        {
            string next = (value ?? string.Empty).Trim();
            if (next == search) return;
            search = next;
            scrollY = 0;
            Refold(always: true);
        }
    }

    /// <summary>Gets how many lines the search finds.</summary>
    internal int Found => layout.Lines.Count(l => ManyLines.Matches(search, NamesOf(l)));

    /// <summary>Gets the blocks of the lines that have a clip at the playhead (only with "only what sounds"); null while the Playlist does not know the lines of the song.</summary>
    internal HashSet<string>? SoundingBlocks => stale || layout.Lines.Count == 0 ? null : [.. layout.Lines.Where(l => sounding.Contains(LineKey(l))).SelectMany(l => l.Blocks)];

    /// <summary>Gets a value indicating whether the lines of the song are folded.</summary>
    internal bool FoldsLines => folds.Folds;

    // whether what is chosen or soloed can change which lines are in view
    private bool Narrowed => folds.Folds || (ManyLines.Choice == ProjectManyLines.Sounding && search.Length == 0);

    private static IEnumerable<string> NamesOf(PlaylistLine line) => line.Blocks.Prepend(line.Name);

    // the groups of the song as they are shown: while the lines are folded, lines that are in no group of the song stand in blocks
    private IReadOnlyList<PlaylistGroup> ShownGroups()
    {
        if (!folds.Folds) return layout.Groups;
        Dictionary<string, PlaylistGroup> own = new(StringComparer.Ordinal);
        Dictionary<string, string> groupOf = new(StringComparer.Ordinal);
        foreach (PlaylistGroup group in layout.Groups.Where(g => g.Custom))
        {
            own.TryAdd(group.Title, group);
            foreach (string id in group.Lines) groupOf.TryAdd(id, group.Title);
        }

        int number = 0;
        List<ManyLine> lines = [.. layout.Lines.Select(l => groupOf.TryGetValue(l.Id, out string? title) ? new ManyLine(title, 0) : new ManyLine(null, ++number))];
        return [.. ManyLines.Parts(lines).Select(p => p.Block ? new PlaylistGroup(p.Title, false, false, [.. p.Lines.Select(i => layout.Lines[i].Id)]) : own[p.Title])];
    }

    // before the rows are made from a song: whether it folds, and the group of a new sound opens
    private void FollowMany(IReadOnlyCollection<string> keys)
    {
        many = (ManyLines.Choice, ManyLines.From);
        folds.Folds = ManyLines.Folds(ManyLines.Choice, layout.Lines.Count, ManyLines.From);
        if (folds.Folds && known.Count > 0 && known.Overlaps(keys))
        {
            HashSet<string> added = [.. layout.Lines.Where(l => !known.Contains(LineKey(l))).Select(l => l.Id)];
            if (added.Count > 0) foreach (PlaylistGroup group in ShownGroups().Where(g => g.Lines.Any(added.Contains))) folds.Set(group.Title, true);
        }

        known = [.. keys];
        ReadSounding(playBar ?? 1);
    }

    private bool ReadSounding(double bar)
    {
        soundingAt = Math.Floor(bar * 4);
        HashSet<string> now = ManyLines.Choice != ProjectManyLines.Sounding ? []
            : [.. layout.Lines.Where(l => ManyLines.Sounds(l.Clips.Select(c => (c.Start, c.Span)), bar)).Select(LineKey)];
        if (now.SetEquals(sounding)) return false;
        sounding = now;
        return true;
    }

    // the playhead moved: other lines sound (looked at four times a bar, and never while a clip is dragged)
    private void FollowSounding()
    {
        double bar = playBar ?? 1;
        if (ManyLines.Choice != ProjectManyLines.Sounding || dragging is not null || Math.Floor(bar * 4) == soundingAt || !ReadSounding(bar)) return;
        Refold();
    }

    private bool ShowsLine(string group, PlaylistLine line)
    {
        string key = LineKey(line);
        bool kept = key == selectedLine || soloed.Contains(key);
        bool? only = search.Length > 0 ? ManyLines.Matches(search, NamesOf(line))
            : ManyLines.Choice == ProjectManyLines.Sounding ? kept || sounding.Contains(key) : null;
        return ManyLines.Shows(folds.Folds, folds.IsOpen(group), kept, only);
    }

    // a group whose lines are all left out by a search, or because none of them sounds, is left out as well
    private bool HidesEmptyGroups => search.Length > 0 || ManyLines.Choice == ProjectManyLines.Sounding;

    // makes the rows again when another line is chosen, soloed or heard
    private void Refold(bool always = false)
    {
        if (!always && !Narrowed) return;
        BuildRows();
        ClampScroll();
        InvalidateVisual();
    }

    private void ManyChanged()
    {
        if (layout.Lines.Count == 0) return;
        FollowMany([.. layout.Lines.Select(LineKey)]);
        Refold(always: true);
    }

    // ---------- the bar of a closed group ----------

    private bool IsClosed(Row row) => row is { Kind: RowKind.Group, Key: { } key } && !folds.IsOpen(key);

    // M and S of a group: of the bus that all of it goes into, else of each of its lines
    private bool HasGroupKeys(Row row) => row.Line is not null || (row.Members.Count > 0 && (folds.Folds || IsClosed(row)));

    private bool All(HashSet<string> marks, Row row) => row.Line is { } line ? marks.Contains(LineKey(line)) : row.Members.All(l => marks.Contains(LineKey(l)));

    private void ToggleGroupMarks(HashSet<string> marks, Row row)
    {
        bool all = All(marks, row);
        foreach (PlaylistLine line in row.Members)
        {
            if (all) marks.Remove(LineKey(line));
            else marks.Add(LineKey(line));
        }

        UpdateStatus();
        Refold();
        InvalidateVisual();
        MarksChanged?.Invoke(true);
    }

    private void DrawSmallClips(DrawingContext dc, Row row, double width)
    {
        if (!IsClosed(row) || row.Members.Count == 0) return;
        if (!smallClips.TryGetValue(row.Key!, out IReadOnlyList<BandClip>? clips))
        {
            smallClips[row.Key!] = clips = ManyLines.Small([.. row.Members.Select(l => (IReadOnlyList<(double, double)>)[.. l.Clips.Select(c => (c.Start, c.Span))])]);
        }

        Brush fill = StudioMaterials.On ? StudioMaterials.Solid(GroupColour(row) ?? StudioMaterials.Pink) : Accent;
        double top = RowTop(row) + 3, high = Math.Max(1, (row.Height - 6) / ManyLines.Bands);
        foreach (BandClip clip in clips)
        {
            double left = Math.Max(HeaderWidth, BarX(clip.Start - 1)), right = Math.Min(width, BarX(clip.Start - 1 + clip.Length));
            if (right > left) dc.DrawRectangle(fill, null, new Rect(left, top + (clip.Band * high), Math.Max(1, right - left - 0.5), Math.Max(1, high - 1)));
        }
    }

    /// <summary>Draws the meters of the closed groups in view at the level of now.</summary>
    internal void ShowGroupLevels()
    {
        List<Row> closed = LevelOf is null || layout.Lines.Count == 0 ? [] : [.. rows.Where(r => IsClosed(r) && r.Members.Count > 0 && RowTop(r) < ActualHeight && RowTop(r) + r.Height > RulerHeight)];
        if (closed.Count == 0 && !levelsDrawn) return;
        using DrawingContext dc = groupLevels.RenderOpen();
        levelsDrawn = closed.Count > 0;
        if (!levelsDrawn) return;
        dc.PushClip(new RectangleGeometry(new Rect(0, RulerHeight, NameWidth, Math.Max(0, ActualHeight - RulerHeight))));
        foreach (Row row in closed)
        {
            Rect box = GroupMeter(RowTop(row), row.Height);
            float level = LevelOfGroup(row);
            dc.DrawRectangle(StudioMaterials.On ? StudioMaterials.RowBack : Back, null, box);
            double part = level <= 0 ? 0 : Math.Clamp(((20 * Math.Log10(level)) + 60) / 60, 0, 1);
            if (part > 0) dc.DrawRectangle(StudioMaterials.On ? StudioMaterials.CyanBrush : Accent, null, new Rect(box.X, box.Y, box.Width * part, box.Height));
        }

        dc.Pop();
    }

    private static Rect GroupMeter(double top, double height) => new(20, top + height - 4, NameWidth - 72, 2);

    // the loudest line of the group
    private float LevelOfGroup(Row row)
    {
        float most = 0;
        foreach (PlaylistLine line in row.Members)
        {
            if (line is { Terminal: { } mixer, Port: > 0 }) most = Math.Max(most, LevelOf!(mixer, line.Port - 1));
        }

        return most;
    }

    /// <summary>Gets how many lines have a row of their own (a test).</summary>
    internal int LinesInView => rows.Count(r => r.Kind == RowKind.Line);

    /// <summary>Gets the closed groups in view with their level (a test).</summary>
    internal IReadOnlyList<(string Title, int Lines, float Level)> ClosedGroups => [.. rows.Where(IsClosed).Select(r => (r.Key!, r.Members.Count, LevelOf is null ? 0 : LevelOfGroup(r)))];

    // the head of a group in the first look; AMPLE Metal has its own (DrawGroupHead)
    private void DrawPlainGroup(DrawingContext dc, Row row, double top, double dpi)
    {
        dc.DrawRectangle(GroupBack, null, new Rect(0, top, NameWidth, row.Height));
        bool keys = row.Key is not null && HasGroupKeys(row);
        double left = 6;
        if (row.Key is not null)
        {
            dc.DrawText(Text(folds.IsOpen(row.Key) ? "▾" : "▸", Face, 12, Muted, dpi, 16), new Point(6, top + 2));
            left = 22;
        }

        double right = keys ? NameWidth - 48 : NameWidth - 6;
        if (IsClosed(row))
        {
            FormattedText count = Text(row.Count.ToString(CultureInfo.InvariantCulture), SmallFace, 10.5, Muted, dpi, 40);
            dc.DrawText(count, new Point(right - count.Width, top + 3));
            right -= count.Width + 6;
        }

        dc.DrawText(Text(row.Text, Face, 11, Muted, dpi, Math.Max(1, right - left)), new Point(left, top + 3));
        if (keys) DrawGroupKeys(dc, row, top, dpi);
    }

    private void DrawGroupKeys(DrawingContext dc, Row row, double top, double dpi)
    {
        DrawToggle(dc, HeadMute(top), "M", All(muted, row) ? MuteOn : null, dpi);
        DrawToggle(dc, HeadSolo(top), "S", All(soloed, row) ? SoloOn : null, dpi);
    }
}
