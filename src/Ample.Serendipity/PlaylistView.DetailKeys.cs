using System.Globalization;
using System.Windows.Input;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The keyboard on the detail rows of an open chain: Up and Down reach them, <see cref="PlaylistDetailKeys"/> says what the other keys do.</summary>
public sealed partial class PlaylistView
{
    private (string Block, string Label)? chosenDetail;
    private int chosenItem;

    private bool IsChosen(Row row) => row.Detail is { } d && chosenDetail == (d.Block, d.Label);

    private PlaylistDetail? ChosenDetail() => rows.FirstOrDefault(IsChosen)?.Detail;

    private void ChooseDetail(Row row)
    {
        if (row.Detail is not { } d) return;
        Choose(row.Line, null, row.Block);
        SelectedStep = null;   // the keys belong to the detail row, not to the chain row of the same block
        chosenDetail = (d.Block, d.Label);
        chosenItem = 0;
        UpdateStatus();
    }

    private (string Block, string Parameter)? wantedCurve;   // a curve to show whose row is not made yet: the song is still being checked
    private bool mixCurves;

    /// <summary>
    /// Gets or sets whether the curves of blocks that are on no line (a mixer, a bus, the master) have a row under the master: the lanes view has no other place where they are drawn.
    /// </summary>
    public bool MixCurves
    {
        get => mixCurves;
        set
        {
            if (mixCurves == value) return;
            mixCurves = value;
            BuildRows();
            InvalidateVisual();
        }
    }

    /// <summary>Shows the row of a curve: its line opens, the row is chosen and comes into view, so its points can be dragged and the keys work on
    /// them. A curve that was just made comes with the next check.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter, or the path of an option inside a section.</param>
    public void ShowCurve(string block, string parameter)
    {
        wantedCurve = (block, parameter);
        FindWantedCurve();
    }

    private void FindWantedCurve()
    {
        if (wantedCurve is not { } wanted) return;
        if (layout.Lines.FirstOrDefault(l => l.Blocks.Contains(wanted.Block)) is { } line && open.Add(LineKey(line))) BuildRows();
        Row? row = rows.FirstOrDefault(r => r.Detail is { Kind: PlaylistDetailKind.Curve } d && d.Block == wanted.Block && d.Parameter == wanted.Parameter);
        if (row is null) return;
        wantedCurve = null;
        ChooseDetail(row);
        ScrollIntoView(row);
        InvalidateVisual();
    }

    // the curves of the blocks on no line
    private IEnumerable<Row> MixRows()
    {
        if (!mixCurves || pendingDoc is not { } doc) yield break;
        HashSet<string> onLine = [.. layout.Lines.SelectMany(l => l.Blocks)];
        foreach (BlockNode block in doc.Blocks.Where(b => !b.Skipped && !onLine.Contains(b.Name)))
        {
            foreach (PlaylistDetail detail in PlaylistDetailRows.For(doc, block.Name, null, null, effectSpec).Where(d => d.Kind == PlaylistDetailKind.Curve))
            {
                yield return new Row(RowKind.Detail, CurveHeight, null, block.Name, detail.Label) { Detail = detail };
            }
        }
    }

    private bool DetailKey(Key key, ModifierKeys mods)
    {
        if (ChosenDetail() is not { } d) return false;
        if (mods == ModifierKeys.None && key == Key.Enter) { BlockOpened?.Invoke(d.Block); return true; }
        if (d.Kind == PlaylistDetailKind.Drums && ((mods == ModifierKeys.None && key == Key.Apps) || (mods == ModifierKeys.Shift && key == Key.F10)))
        {
            DrumsMenu(d, Math.Clamp(chosenItem, 0, d.Sections.Count - 1));
            return true;
        }

        if (PlaylistDetailKeys.Press(d, chosenItem, key, mods) is not { } result) return false;
        chosenItem = result.Item;
        if (result.Points is { } points && !points.SequenceEqual(d.Points)) WritePoints(d, points);
        if (result.Sections is { } sections && !sections.SequenceEqual(d.Sections)) WriteSections(d, sections);
        UpdateStatus();
        return true;
    }

    // what a screen reader reads for the chosen detail row
    private string? DetailStatus()
    {
        if (ChosenDetail() is not { } d) return null;
        if (d.Kind == PlaylistDetailKind.Curve && d.Points.Count > 0)
        {
            AutoPoint p = d.Points[Math.Clamp(chosenItem, 0, d.Points.Count - 1)];
            return string.Create(CultureInfo.InvariantCulture, $"{d.Label}: point at bar {p.Bar}, {p.Value} {d.Range?.Unit}");
        }

        if (d.Kind == PlaylistDetailKind.Drums && d.Sections.Count > 0)
        {
            int at = Math.Clamp(chosenItem, 0, d.Sections.Count - 1);
            return string.Create(CultureInfo.InvariantCulture, $"{d.Label}: section {at + 1} {d.Sections[at].Name}, {d.Sections[at].Bars} bars");
        }

        if (d.Kind == PlaylistDetailKind.Patterns) return d.Label + ": " + DryRunPlan.Counted(d.Spans.Count, "pattern") + ", Enter opens the tracker";
        if (d.Kind == PlaylistDetailKind.Notes) return d.Label + ": " + DryRunPlan.Counted(d.Notes.Count, "note") + ", Enter opens the tracker";
        if (d.Clips.Count == 0) return d.Label + ": no clips";
        PlaylistPiece clip = d.Clips[Math.Clamp(chosenItem, 0, d.Clips.Count - 1)];
        return string.Create(CultureInfo.InvariantCulture, $"{d.Label}: {clip.Name} at bar {clip.At} for {clip.Bars}");
    }
}
