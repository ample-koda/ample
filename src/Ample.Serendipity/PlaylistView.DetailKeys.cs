using System.Globalization;
using System.Windows.Input;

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

        if (d.Clips.Count == 0) return d.Label + ": no clips";
        PlaylistPiece clip = d.Clips[Math.Clamp(chosenItem, 0, d.Clips.Count - 1)];
        return string.Create(CultureInfo.InvariantCulture, $"{d.Label}: {clip.Name} at bar {clip.At} for {clip.Bars}");
    }
}
