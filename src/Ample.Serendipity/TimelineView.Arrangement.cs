using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The work on clips and bars of the arrangement that the web Studio has (plan/native-studio-gaps.md C3, C4, C5, C7), kept apart from the drawing and dragging of
/// <see cref="TimelineView"/>: exact timing of a clip (double click, Enter), the clip menu (timing, split, copy, play, source, delete), keys to move and resize a clip, the ruler as a
/// keyboard stop for the chosen bars, the sections of the song as bands above the ruler, and a play button per lane that plays that block on its own.
/// </summary>
public sealed partial class TimelineView
{
    /// <summary>The height of the strip of the sections above the ruler.</summary>
    private const double SectionHeight = 16;

    private static readonly Color[] SectionColours =
    [
        StudioTheme.Rgb(0x5B, 0x8D, 0xEF), StudioTheme.Rgb(0xE0, 0x83, 0x3A), StudioTheme.Rgb(0x4F, 0xAE, 0x8B),
        StudioTheme.Rgb(0xB5, 0x65, 0xD9), StudioTheme.Rgb(0xD9, 0xA4, 0x41), StudioTheme.Rgb(0xD9, 0x5F, 0x7A),
    ];

    private static readonly Brush[] SectionFills = [.. SectionColours.Select(c => (Brush)Frozen(new SolidColorBrush(Color.FromArgb(0x55, c.R, c.G, c.B))))];
    private static readonly Pen[] SectionPens = [.. SectionColours.Select(c => Frozen(new Pen(new SolidColorBrush(c), 1)))];
    private static readonly Brush SectionBack = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x25, 0x25, 0x26)));
    private static readonly Pen FocusPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x00, 0x7A, 0xCC)), 1.5));
    private static readonly Brush LaneButton = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xD9, 0xE0, 0xE7)));
    private static readonly Brush LaneButtonBack = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x33, 0x33, 0x37)));

    private List<SongSection> sections = [];
    private string? soloBlock;
    private bool rulerFocused;   // the ruler is the keyboard stop before the clips: arrows choose bars there

    /// <summary>A clip asks for its exact timing (double click, Enter): the block and its part.</summary>
    public event Action<string, int>? TimingRequested;

    /// <summary>A clip is split at a bar: the block, its part and the first bar of the second piece.</summary>
    public event Action<string, int, int>? ClipSplitRequested;

    /// <summary>A clip is copied to the bars right after it: the block and its part.</summary>
    public event Action<string, int>? ClipCopyRequested;

    /// <summary>A block is played on its own (the play button of its lane, Ctrl+Enter on a clip, the clip menu).</summary>
    public event Action<string>? ClipPlayRequested;

    /// <summary>The sections of the song change (a new one, a rename, a move, a removal): the edit of the text.</summary>
    public event Action<Func<string, SongEditResult>>? SectionsEdited;

    /// <summary>Gets the sections the view shows (for a test).</summary>
    public IReadOnlyList<SongSection> Sections => sections;

    /// <summary>Gets whether the ruler has the keyboard (for a test).</summary>
    public bool RulerFocused => rulerFocused;

    /// <summary>Shows which block plays on its own (its lane button shows stop), or null.</summary>
    /// <param name="block">The block, or null.</param>
    public void SetSoloBlock(string? block)
    {
        if (soloBlock == block) return;
        soloBlock = block;
        InvalidateVisual();
    }

    // the last bar of the song as the arrangement sees it: the end of its last clip, at least 16
    private int SongLastBar() => Math.Max(16, lanes.SelectMany(l => l.Parts).Select(p => p.At + p.Length - 1).DefaultIfEmpty(16).Max());

    // the play button of a lane: at the right end of its header
    private Rect LaneButtonRect(int lane) => new(HeaderWidth - 28, LaneTop(lane) + ((LaneHeight - 20) / 2), 22, 20);

    // drawn after the view: the strip of the sections, the play buttons of the lanes, the focus ring of the ruler
    private void DrawArrangementExtras(DrawingContext dc, double w, double dpi)
    {
        double areaWidth = Math.Max(0, w - HeaderWidth);
        dc.DrawRectangle(SectionBack, null, new Rect(0, 0, w, SectionHeight));
        dc.PushClip(new RectangleGeometry(new Rect(HeaderWidth, 0, areaWidth, SectionHeight)));
        for (int i = 0; i < sections.Count; i++)
        {
            SongSection s = sections[i];
            double x1 = BarX(s.At - 1), x2 = BarX(s.At - 1 + s.Length);
            if (x2 < HeaderWidth || x1 > w) continue;
            Rect band = new(x1 + 1, 1, Math.Max(2, x2 - x1 - 2), SectionHeight - 2);
            dc.DrawRoundedRectangle(SectionFills[i % SectionFills.Length], SectionPens[i % SectionPens.Length], band, 3, 3);
            double left = Math.Max(band.Left, HeaderWidth) + 4, room = band.Right - 4 - left;
            if (room >= 12) dc.DrawText(Text(s.Name, SmallFace, 10, TextBrush, dpi, room), new Point(left, 1));
        }

        dc.Pop();
        dc.DrawText(Text("Sections", SmallFace, 10, Muted, dpi, HeaderWidth - 12), new Point(8, 1));

        // a play button per lane: the block on its own (stop while it plays)
        dc.PushClip(new RectangleGeometry(new Rect(0, RulerHeight, HeaderWidth, Math.Max(0, ActualHeight - RulerHeight))));
        for (int i = 0; i < lanes.Count; i++)
        {
            Rect b = LaneButtonRect(i);
            if (b.Bottom < RulerHeight || b.Top > ActualHeight) continue;
            dc.DrawRoundedRectangle(LaneButtonBack, null, b, 4, 4);
            Point c = new(b.X + (b.Width / 2), b.Y + (b.Height / 2));
            if (lanes[i].Name == soloBlock)
            {
                dc.DrawRectangle(LaneButton, null, new Rect(c.X - 4, c.Y - 4, 8, 8));
            }
            else
            {
                StreamGeometry play = new();
                using (StreamGeometryContext g = play.Open())
                {
                    g.BeginFigure(new Point(c.X - 3, c.Y - 5), true, true);
                    g.LineTo(new Point(c.X + 5, c.Y), true, false);
                    g.LineTo(new Point(c.X - 3, c.Y + 5), true, false);
                }

                play.Freeze();
                dc.DrawGeometry(LaneButton, null, play);
            }
        }

        dc.Pop();
        if (rulerFocused && ShotFocus.Shows(this) && keyboardUsed)
        {
            dc.DrawRectangle(null, FocusPen, new Rect(HeaderWidth + 1, SectionHeight + 1, Math.Max(0, areaWidth - 2), RulerHeight - SectionHeight - 2));
        }
    }

    // the mouse on the strip of the sections and the lane buttons; true when it was handled here (the clip menu opens when the right button is let go)
    private bool ArrangementMouseDown(MouseButtonEventArgs e, Point at)
    {
        if (at.Y < SectionHeight && at.X > HeaderWidth)
        {
            int bar = Math.Max(1, (int)Math.Floor(BarAt(at.X)) + 1);
            int index = SongSections.At(sections, bar);
            if (e.ChangedButton == MouseButton.Left && index >= 0)
            {
                SongSection s = sections[index];
                if (e.ClickCount == 2) RenameSection(index);
                else ChooseBars(LoopRange.Of(s.At, s.Last));   // a click on a band chooses its bars
            }
            else if (e.ChangedButton == MouseButton.Right)
            {
                SectionMenu(bar, index);
            }

            e.Handled = true;
            return true;
        }

        int lane = LaneAt(at.Y);
        if (e.ChangedButton == MouseButton.Left && lane >= 0 && at.X < HeaderWidth && LaneButtonRect(lane).Contains(at))
        {
            Select(lanes[lane].Name, -1);
            ClipPlayRequested?.Invoke(lanes[lane].Name);
            InvalidateVisual();
            e.Handled = true;
            return true;
        }

        return false;
    }

    // a right click on a clip that did not drag the view: select it and open its menu
    private void ClipMenuAt(Point at)
    {
        if (ClipAt(at) is not { } hit) return;
        Select(lanes[hit.Lane].Name, hit.Part);
        InvalidateVisual();
        ClipMenu(hit.Lane, hit.Part, (int)Math.Floor(BarAt(at.X)) + 1);
    }

    // keys of the arrangement; true when handled
    private bool ArrangementKey(KeyEventArgs e)
    {
        ModifierKeys mods = Keyboard.Modifiers;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Tab && (mods & (ModifierKeys.Control | ModifierKeys.Alt)) == 0) return TabWithRuler((mods & ModifierKeys.Shift) != 0);
        if (rulerFocused) return RulerKey(key, mods);
        // the clip keys are commands of the key map (Settings > Shortcuts lists them and a person can change them); Tab, the arrows and Delete stay the view's own
        if (KeyMap.FromPress(e.Key, e.SystemKey, mods) is not { } chord || KeyMap.ViewCommandFor(OwnKeys(), "arrangement", chord) is not { } command) return false;
        return ClipCommand(command.Id);
    }

    // a clip command of the key map on the chosen clip, as the text has it now
    internal bool ClipCommand(string id)
    {
        ReadBeforeKey();
        if (SelectedBlock is not { } block || selectedPart < 0) return false;
        int lane = lanes.FindIndex(l => l.Name == block);
        return lane >= 0 && selectedPart < lanes[lane].Parts.Count && RunClipCommand(id, block, lanes[lane].Parts[selectedPart]);
    }

    /// <summary>Gets the person's own keys (Settings > Shortcuts); the window sets it, like the keys of the piano roll.</summary>
    public static Func<IReadOnlyDictionary<string, string>?> OwnKeys { get; set; } = () => null;

    // runs a clip command of the key map on the chosen clip
    private bool RunClipCommand(string id, string block, Part part)
    {
        switch (id)
        {
            case "arr-play-block":
                ClipPlayRequested?.Invoke(block);   // the player of the clip: the block on its own
                return true;
            case "arr-show-source":
                SourceRequested?.Invoke(block);   // the block in the source editor
                return true;
            case "arr-timing":
                TimingRequested?.Invoke(block, selectedPart);
                return true;
            case "arr-move-earlier" or "arr-move-later":
                (int movedAt, int movedLength) = ArrangementKeys.Moved(part.At, part.Length, id == "arr-move-later" ? 1 : -1);
                (movedAt, movedLength) = InRoom(lanes.First(l => l.Name == block).Parts, selectedPart, (part.At, part.Length), (movedAt, movedLength), lanes.First(l => l.Name == block).Flows);
                if (movedAt != part.At) PartChanged?.Invoke(block, selectedPart, movedAt, movedLength, true);
                return true;
            case "arr-shorter" or "arr-longer":
                (int sizedAt, int sizedLength) = ArrangementKeys.Resized(part.At, part.Length, id == "arr-longer" ? 1 : -1);
                (sizedAt, sizedLength) = InRoom(lanes.First(l => l.Name == block).Parts, selectedPart, (part.At, part.Length), (sizedAt, sizedLength), lanes.First(l => l.Name == block).Flows);
                if (sizedLength != part.Length) PartChanged?.Invoke(block, selectedPart, sizedAt, sizedLength, false);
                return true;
            case "arr-split":
                if (ArrangementKeys.SplitBar(part.At, part.Length, playBar) is { } splitAt) ClipSplitRequested?.Invoke(block, selectedPart, splitAt);
                return true;
            case "arr-copy":
                ClipCopyRequested?.Invoke(block, selectedPart);
                return true;
            case "arr-deselect":
                Select(null, -1);
                InvalidateVisual();
                return true;
            default:
                return false;
        }
    }

    // Tab: the ruler is the first stop of the view, then the clips (Shift+Tab from the first clip goes back to the ruler, from the ruler out of the view)
    private bool TabWithRuler(bool back)
    {
        List<(int Lane, int Part)> order = [.. lanes.SelectMany((l, i) => l.Parts.Select((p, j) => (Lane: i, Part: j, p.At))).OrderBy(c => c.Lane).ThenBy(c => c.At).Select(c => (c.Lane, c.Part))];
        int lane = SelectedBlock is null ? -1 : lanes.FindIndex(l => l.Name == SelectedBlock);
        (int Lane, int Part)? current = lane >= 0 && selectedPart >= 0 ? (lane, selectedPart) : null;
        if (rulerFocused)
        {
            SetRulerFocus(false);
            if (back) return false;   // out of the view
            if (order.Count == 0) return false;
            Select(lanes[order[0].Lane].Name, order[0].Part);
            keyboardUsed = true;
            InvalidateVisual();
            return true;
        }

        if ((!back && current is null) || (back && current is { } c && order.Count > 0 && order[0] == c))
        {
            Select(null, -1);
            SetRulerFocus(true);
            keyboardUsed = true;
            return true;
        }

        return false;   // the clips: the keyboard navigation of the view
    }

    // the ruler keys: arrows move the chosen bars, Shift+arrows change how many, Enter plays them, Delete (or Escape) clears them
    private bool RulerKey(Key key, ModifierKeys mods)
    {
        switch (key)
        {
            case Key.Left or Key.Right when (mods & ~ModifierKeys.Shift) == 0:
                ChooseBars(ArrangementKeys.RulerStep(loop, key == Key.Right ? 1 : -1, (mods & ModifierKeys.Shift) != 0, SongLastBar()));
                return true;
            case Key.Enter when mods == ModifierKeys.None:
                if (loop is { } range) SeekRequested?.Invoke(range.Start);   // the song plays from the chosen bars (and loops them)
                return true;
            case Key.Escape or Key.Delete or Key.Back when mods == ModifierKeys.None:
                // Escape is also the Stop of the window (it takes the key first), so Delete clears the chosen bars as well
                if (loop is not null) ChooseBars(null);
                return true;
            default:
                return false;
        }
    }

    private void SetRulerFocus(bool on)
    {
        rulerFocused = on;
        System.Windows.Automation.AutomationProperties.SetItemStatus(this, on ? RangeStatus() : string.Empty);
        InvalidateVisual();
    }

    // what the ruler says: the chosen bars (said aloud by a screen reader)
    private string RangeStatus() => loop is not { } r ? "ruler, no bars chosen" : r.Start == r.End
        ? "Bar " + r.Start.ToString(CultureInfo.InvariantCulture) + " selected"
        : "Bars " + r.Start.ToString(CultureInfo.InvariantCulture) + " to " + r.End.ToString(CultureInfo.InvariantCulture) + " selected";

    // the chosen bars (the loop range of the song): set or cleared, told to the song
    private void ChooseBars(LoopRange? range)
    {
        loop = range;
        LoopChanged?.Invoke(range);
        if (rulerFocused) System.Windows.Automation.AutomationProperties.SetItemStatus(this, RangeStatus());
        InvalidateVisual();
    }

    // the keys of a clip command as the menu shows them (the person's own, else the default)
    private static string Keys(string id) => KeyMap.KeysOf(OwnKeys(), id);

    private void ClipMenu(int lane, int partIndex, int barUnderMouse)
    {
        string block = lanes[lane].Name;
        Part p = lanes[lane].Parts[partIndex];
        int? splitAt = barUnderMouse > p.At && barUnderMouse < p.At + p.Length ? barUnderMouse : ArrangementKeys.SplitBar(p.At, p.Length, playBar);
        string timing = $"Edit timing · bar {p.At.ToString(CultureInfo.InvariantCulture)}, {p.Length.ToString(CultureInfo.InvariantCulture)} bars";
        ShowMenu(
            "playlist-clip",
            (timing, Keys("arr-timing"), true, () => TimingRequested?.Invoke(block, partIndex)),
            (splitAt is { } s ? $"Split at bar {s.ToString(CultureInfo.InvariantCulture)}" : "Split (the clip is one bar)", Keys("arr-split"), splitAt is not null,
                () => { if (splitAt is { } bar) ClipSplitRequested?.Invoke(block, partIndex, bar); }
        ),
            ("Copy after it", Keys("arr-copy"), true, () => ClipCopyRequested?.Invoke(block, partIndex)),
            (soloBlock == block ? "Stop playing this block" : "Play this block on its own", Keys("arr-play-block"), true, () => ClipPlayRequested?.Invoke(block)),
            ("Show in the source editor", Keys("arr-show-source"), true, () => SourceRequested?.Invoke(block)),
            ("Delete clip", "Del", lanes[lane].Parts.Count > 1, () => RemovePart(block, partIndex)));
    }

    private void SectionMenu(int bar, int index)
    {
        if (index >= 0)
        {
            SongSection s = sections[index];
            List<(string, string, bool, Action)> items = [("Rename section...", "Double-click", true, () => RenameSection(index))];
            if (loop is { } r && (r.Start != s.At || r.End != s.Last))
            {
                items.Add(($"Set to bars {r.Start.ToString(CultureInfo.InvariantCulture)} to {r.End.ToString(CultureInfo.InvariantCulture)}", string.Empty, true,
                    () => SectionsEdited?.Invoke(t => ViewEdits.SectionChange(t, index, null, r.Start, r.End - r.Start + 1))));
            }

            items.Add(("Remove section", string.Empty, true, () => SectionsEdited?.Invoke(t => ViewEdits.SectionRemove(t, index))));
            ShowMenu("sections", [.. items]);
            return;
        }

        int at = loop?.Start ?? bar, length = loop is { } chosen ? chosen.End - chosen.Start + 1 : 8;
        ShowMenu("plain", ($"New section at bars {at.ToString(CultureInfo.InvariantCulture)} to {(at + length - 1).ToString(CultureInfo.InvariantCulture)}...", string.Empty, true, () =>
        {
            if (ArrangementDialogs.AskName(Window.GetWindow(this), "New section", SongSections.FreshName(sections)) is { Length: > 0 } name)
            {
                SectionsEdited?.Invoke(t => ViewEdits.SectionAdd(t, new SongSection(name, at, length)));
            }
        }
        ));
    }

    private void RenameSection(int index)
    {
        if (index < 0 || index >= sections.Count) return;
        if (ArrangementDialogs.AskName(Window.GetWindow(this), "Rename section", sections[index].Name) is { Length: > 0 } name && name != sections[index].Name)
        {
            SectionsEdited?.Invoke(t => ViewEdits.SectionChange(t, index, name, null, null));
        }
    }

    // a context menu at the mouse, in the font of the Studio
    private void ShowMenu(string plan, params (string Header, string Keys, bool Enabled, Action Run)[] items)
    {
        ContextMenu menu = new() { PlacementTarget = this, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint, FontFamily = new FontFamily("Segoe UI"), FontSize = 12 };
        foreach ((string header, string keys, bool enabled, Action run) in items)
        {
            MenuItem item = new() { Header = header, InputGestureText = keys, IsEnabled = enabled };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }

        ThingMenu.Open(menu, plan);
    }
}
