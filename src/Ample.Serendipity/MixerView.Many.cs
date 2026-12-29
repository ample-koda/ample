using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// A mixer with many inputs: the strips fold into one strip per group of the song, and into one per 16 inputs for what is in no group (<see cref="ManyLines"/>). A closed strip has its name,
/// the number of inputs, a meter, and M and S for all of them. The chosen strip, the soloed ones and the groups that were opened stay in view.
/// </summary>
public sealed partial class MixerView
{
    private readonly FoldState folds = new();
    private IReadOnlyList<BoardGroup> boardGroups = [];
    private HashSet<string> knownLanes = [];
    private HashSet<string>? soundingBlocks;   // null: nobody says it, so every input is in view
    private double[] places = [];
    private int placesStamp = -1;

    /// <summary>Gives the mixer the groups of the song; it folds by them. Before <see cref="Show"/>.</summary>
    /// <param name="groups">The groups.</param>
    internal void UseGroups(IReadOnlyList<BoardGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        if (boardGroups.Count == groups.Count && boardGroups.Zip(groups).All(p => p.First.Shown == p.Second.Shown && p.First.Members.SequenceEqual(p.Second.Members))) return;
        boardGroups = groups;
        if (every.Count > 0) ShowStrips();
    }

    /// <summary>Tells which blocks sound at the playhead; only used with "only what sounds".</summary>
    /// <param name="blocks">The blocks; null when nobody knows.</param>
    internal void ShowSounding(HashSet<string>? blocks)
    {
        if (blocks is null ? soundingBlocks is null : soundingBlocks?.SetEquals(blocks) == true) return;
        soundingBlocks = blocks;
        if (ManyLines.Choice == Ample.Storage.Projects.ProjectManyLines.Sounding && drag == Drag.None && wheelStrip is null) ShowStrips();
    }

    /// <summary>The level that the meter of an input shows now.</summary>
    /// <param name="mixer">The mixer or bus.</param>
    /// <param name="index">The input, from 0.</param>
    /// <returns>The level, 0 to 1.</returns>
    internal float LevelOfLane(string mixer, int index) => laneLevels.GetValueOrDefault((mixer, index));

    /// <summary>Gets the closed strips in view: the name and the number of inputs (a test).</summary>
    internal IReadOnlyList<(string Title, int Inputs, bool Open)> FoldStrips => [.. strips.Where(s => s.Kind == StripKind.Fold).Select(s => (s.Title, s.Lanes.Count, folds.IsOpen(FoldKey(s))))];

    /// <summary>Gets the sources of the inputs that have a strip of their own (a test).</summary>
    internal IReadOnlyList<string> LanesInView => [.. strips.Where(s => s.Kind == StripKind.Lane && s.Index >= 0).Select(s => s.Title)];

    private static string FoldKey(Strip s) => s.Block + "\n" + s.Title;

    private static string LaneKey(Strip s) => s.Block + "\n" + s.Title;

    private string? GroupOf(Strip lane) => BlockGroups.Of(boardGroups, lane.Title)?.Shown;

    private bool everyFits;

    // whether so many strips are seen with one turn of the scroll bar; nothing is folded then
    private bool Fits(int count) => ActualWidth > 0 && (count * (StripWidth + Gap)) + GroupGap <= 2 * ActualWidth;

    private void FoldForWidth()
    {
        string? one = OpenedMixer;
        if (Fits(every.Count(s => one is null || s.Kind == StripKind.Master || s.Block == one)) != everyFits && drag == Drag.None) ShowStrips();
    }

    // the strips of the mixer in view, folded when it has many inputs and they take more than two widths
    private List<Strip> Folded(List<Strip> seen)
    {
        List<Strip> lanes = [.. seen.Where(s => s.Kind == StripKind.Lane && s.Index >= 0)];
        everyFits = Fits(seen.Count);
        folds.Folds = !everyFits && ManyLines.Folds(ManyLines.Choice, lanes.Count, ManyLines.From);
        bool onlySounding = ManyLines.Choice == Ample.Storage.Projects.ProjectManyLines.Sounding;
        HashSet<string> keys = [.. lanes.Select(LaneKey)];
        HashSet<string> added = folds.Folds && knownLanes.Count > 0 && knownLanes.Overlaps(keys) ? [.. keys.Where(k => !knownLanes.Contains(k))] : [];
        knownLanes = keys;
        if (onlySounding && soundingBlocks is { } now) return [.. seen.Where(s => s.Kind != StripKind.Lane || Kept(s) || now.Contains(s.Title))];
        if (!folds.Folds) return seen;

        List<Strip> list = [];
        foreach (IGrouping<string, Strip> mixer in seen.GroupBy(s => s.Block, StringComparer.Ordinal))
        {
            List<Strip> own = [.. mixer.Where(s => s.Kind == StripKind.Lane && s.Index >= 0)];
            foreach (ManyPart part in ManyLines.Parts([.. own.Select(s => new ManyLine(GroupOf(s), s.Index + 1))]))
            {
                Strip fold = new()
                {
                    Kind = StripKind.Fold,
                    Block = mixer.Key,
                    Title = part.Title,
                    Sub = string.Create(CultureInfo.InvariantCulture, $"{part.Lines.Count} input{(part.Lines.Count == 1 ? string.Empty : "s")}"),
                    Lanes = [.. part.Lines.Select(i => own[i])],
                };
                if (fold.Lanes.Any(l => added.Contains(LaneKey(l)))) folds.Set(FoldKey(fold), true);   // a new sound opens its group
                list.Add(fold);
                list.AddRange(fold.Lanes.Where(l => ManyLines.Shows(true, folds.IsOpen(FoldKey(fold)), Kept(l), null)));
            }

            list.AddRange(mixer.Where(s => !own.Contains(s)));
        }

        return list;
    }

    private bool Kept(Strip s) => s.Solo || ReferenceEquals(s, keep) || way.Contains(s.Title);

    private Strip? keep;   // the strip that is chosen

    // another strip is chosen: one that was only in view because it was chosen goes back into its group
    private void KeepChosen()
    {
        Strip? before = keep;
        keep = chosen >= 0 && chosen < strips.Count ? strips[chosen] : null;
        if (Narrowed && before is { Kind: StripKind.Lane } && !ReferenceEquals(before, keep) && drag == Drag.None) ShowStrips();
    }

    private static bool IsSameStrip(Strip a, Strip b) => ReferenceEquals(a, b) || (a.Kind == b.Kind && a.Block == b.Block && a.Index == b.Index && a.Title == b.Title);

    private bool Narrowed => folds.Folds || ManyLines.Choice == Ample.Storage.Projects.ProjectManyLines.Sounding;

    private void ToggleFold(Strip fold)
    {
        folds.Set(FoldKey(fold), !folds.IsOpen(FoldKey(fold)));
        ShowStrips();
    }

    // M or S of a closed strip: all of its inputs, in one step of Undo
    private void ToggleAll(Strip fold, bool solo)
    {
        bool on = !fold.Lanes.All(l => solo ? l.Solo : l.Mute);
        Together(() =>
        {
            foreach (Strip lane in fold.Lanes.Where(l => (solo ? l.Solo : l.Mute) != on))
            {
                if (solo) lane.Solo = on;
                else lane.Mute = on;
                Commit(lane, solo ? "solo" : "mute");
            }
        }, $"{fold.Title}: {(solo ? "solo" : "mute")} {(on ? "on" : "off")}");
        if (solo) ShowStrips();
    }

    private bool PressFold(Strip fold, double left, Point at)
    {
        if (MuteRect(left).Contains(at)) ToggleAll(fold, solo: false);
        else if (SoloRect(left).Contains(at)) ToggleAll(fold, solo: true);
        else ToggleFold(fold);
        return true;
    }

    private bool FoldKeys(Strip fold, Key key, ModifierKeys mods)
    {
        if (mods != ModifierKeys.None) return false;
        if (key is Key.Enter or Key.Space) ToggleFold(fold);
        else if (key == Key.M) ToggleAll(fold, solo: false);
        else if (key == Key.S) ToggleAll(fold, solo: true);
        else return key is Key.Up or Key.Down;
        return true;
    }

    private string FoldStatus(Strip fold) =>
        $"{fold.Title}, {fold.Sub}, {(folds.IsOpen(FoldKey(fold)) ? "open" : "closed")}{(fold.Lanes.All(l => l.Mute) ? ", muted" : string.Empty)}{(fold.Lanes.All(l => l.Solo) ? ", solo" : string.Empty)}";

    private void DrawFold(DrawingContext dc, Strip fold, double left, double h, double dpi)
    {
        bool metal = StudioMaterials.On, open = folds.IsOpen(FoldKey(fold));
        Color? colour = metal && fold.Lanes.Count > 0 && GroupOf(fold.Lanes[0]) is not null ? ColourOf(fold.Lanes[0]) : null;
        Rect whole = new(left + 0.5, 0.5, StripWidth - 1, Math.Max(0, h - 1));
        if (metal)
        {
            StudioMaterials.Plate(dc, whole, StudioMaterials.StripFace(colour));
            StudioMaterials.Head(dc, new Rect(left + 1, 1, StripWidth - 2, 18), colour);
        }
        else
        {
            dc.DrawRectangle(StripBack, LinePen, whole);
        }

        Brush ink = colour is null ? TextBrush : StudioMaterials.DarkInkBrush, dim = metal ? StudioMaterials.DimInkBrush : DimBrush;
        dc.DrawText(Text(open ? "▾" : "▸", 11, ink, dpi, Face), new Point(left + 4, metal ? 2.5 : 4));
        dc.DrawText(Text(fold.Title, 11, ink, dpi, BoldFace, StripWidth - 20), new Point(left + 16, metal ? 2.5 : 4));
        MixerStripPlan plan = Plan;
        FormattedText count = Text(fold.Sub, 10, dim, dpi, Face, StripWidth - 8);
        dc.DrawText(count, new Point(left + ((StripWidth - count.Width) / 2), plan.Low && !metal ? 40 : metal ? 30 : 48));
        Rect meter = At(left, plan.Meter);
        DrawMeter(dc, new Rect(left + ((StripWidth - 24) / 2), meter.Y, 24, meter.Height), fold.Lanes.Count == 0 ? 0 : fold.Lanes.Max(l => LevelOfLane(l.Block, l.Index)));
        DrawButton(dc, MuteRect(left), "M", fold.Lanes.All(l => l.Mute), MuteOn, dpi);
        DrawButton(dc, SoloRect(left), "S", fold.Lanes.All(l => l.Solo), SoloOn, dpi);
    }

    // where every strip begins, before the scroll: worked out once per list of strips
    private double[] Places()
    {
        if (placesStamp == stripsStamp && places.Length == strips.Count) return places;
        double[] made = new double[strips.Count];
        double x = Gap;
        for (int i = 0; i < made.Length; i++)
        {
            if (i > 0) x += StripWidth + Gap + (strips[i].Block != strips[i - 1].Block ? GroupGap : 0);
            made[i] = x;
        }

        (places, placesStamp) = (made, stripsStamp);
        return made;
    }

    private void ManyChanged()
    {
        if (every.Count > 0 && drag == Drag.None && wheelStrip is null) ShowStrips();
    }
}
