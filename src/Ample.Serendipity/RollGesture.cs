using System.Globalization;
using System.Windows;

namespace Ample.Serendipity;

/// <summary>The tools of the roll bar: what a plain drag on the grid does.</summary>
public enum RollTool
{
    /// <summary>A press on empty grid places a note; a drag moves it.</summary>
    Draw,

    /// <summary>A drag puts notes one behind the other.</summary>
    Paint,

    /// <summary>A drag wipes the notes it passes.</summary>
    Delete,

    /// <summary>A drag draws a line and cuts every note it crosses.</summary>
    Slice,

    /// <summary>A drag is a selection band.</summary>
    Select,

    /// <summary>A drag zooms to the box.</summary>
    Zoom,

    /// <summary>A drag plays from there and sounds what it passes.</summary>
    Play,
}

/// <summary>One tool of the strip.</summary>
/// <param name="Tool">The tool.</param>
/// <param name="Id">The name in the settings.</param>
/// <param name="Name">The name people read.</param>
/// <param name="Key">The key it has when nobody changed it.</param>
/// <param name="Command">The command of <see cref="KeyMap"/> that chooses it.</param>
/// <param name="Does">One plain sentence about what it does.</param>
/// <param name="Icon">The outline of its icon, in a box of 16 by 16.</param>
public sealed record RollToolInfo(RollTool Tool, string Id, string Name, string Key, string Command, string Does, string Icon);

/// <summary>Which edge of a note a press is on.</summary>
public enum NoteEdge
{
    /// <summary>Neither: the note moves.</summary>
    None,

    /// <summary>The start: it moves, the end stays.</summary>
    Left,

    /// <summary>The end.</summary>
    Right,
}

/// <summary>
/// The rules of the gestures of the roll that do not need a window: the tools and their keys, the edges of a note, what a paint drag puts down, where a slice line cuts, the
/// row height, the frame of the overview bar and the line of the status bar. Pure, so each of them has a test.
/// </summary>
public static class RollGesture
{
    /// <summary>The lowest height of a row of the roll, in pixels.</summary>
    public const double MinRow = 8;

    /// <summary>The highest height of a row of the roll.</summary>
    public const double MaxRow = 40;

    /// <summary>The height of a row when nobody chose.</summary>
    public const double FirstRow = 16;

    /// <summary>The fewest pixels of a beat.</summary>
    public const double MinBeatPixels = 4;

    /// <summary>The most pixels of a beat.</summary>
    public const double MaxBeatPixels = 600;

    /// <summary>The pixels at the edge of a note where a press resizes it.</summary>
    public const double EdgeGrab = 6;

    /// <summary>Gets the tools in the order of the strip.</summary>
    public static IReadOnlyList<RollToolInfo> Tools { get; } =
    [
        new(RollTool.Draw, "draw", "Draw", "P", "roll-tool-draw", "Click the grid to place a note, drag to move it. Shift and a drag sets its length.", "M3,13 L3,10.5 L10.5,3 L13,5.5 L5.5,13 Z M9,4.5 L11.5,7"),
        new(RollTool.Paint, "paint", "Paint", "B", "roll-tool-paint", "Drag over the grid to put notes one after the other.", "M3,3 H13 V8 H3 Z M8,8 V13.5"),
        new(RollTool.Delete, "delete", "Delete", "D", "roll-tool-delete", "Drag over notes to wipe them.", "M4,4 L12,12 M12,4 L4,12"),
        new(RollTool.Slice, "slice", "Slice", "C", "roll-tool-slice", "Drag a line across notes to cut them at the snap; a click cuts one note.", "M8,2 V14 M3,5 L6,8 L3,11 M13,5 L10,8 L13,11"),
        new(RollTool.Select, "select", "Select", "E", "roll-tool-select", "Drag a box around notes to select them.", "M3,3 H13 V13 H3 Z"),
        new(RollTool.Zoom, "zoom", "Zoom", "Z", "roll-tool-zoom",
            "Drag a box to zoom to it. A right click shows the whole clip, and again the view of before.",
            "M7,3 A4,4 0 1 1 7,11 A4,4 0 1 1 7,3 M10,10 L14,14"),
        new(RollTool.Play, "play", "Play", "Y", "roll-tool-play",
            "Drag over the grid or the ruler to play from there and hear the notes you pass. A right click pauses.",
            "M2.5,6 H5 L8.5,3 V13 L5,10 H2.5 Z M10.5,6 Q12,8 10.5,10 M12.3,4 Q15.3,8 12.3,12"),
    ];

    /// <summary>Finds a tool by the name in the settings.</summary>
    /// <param name="id">The name.</param>
    /// <returns>The tool; Draw for a name that is not known.</returns>
    public static RollTool ToolOf(string? id) => Tools.FirstOrDefault(t => t.Id == id)?.Tool ?? RollTool.Draw;

    /// <summary>Describes a tool.</summary>
    /// <param name="tool">The tool.</param>
    /// <returns>Its description.</returns>
    public static RollToolInfo Info(RollTool tool) => Tools.First(t => t.Tool == tool);

    /// <summary>The tip of a tool: the act, its key as it is now, and what it does.</summary>
    /// <param name="tool">The tool.</param>
    /// <returns>The text.</returns>
    public static string Tip(RollTool tool)
    {
        RollToolInfo info = Info(tool);
        string key = KeyMap.Now(info.Command) ?? info.Key;
        return $"{info.Name} ({key}): {info.Does}";
    }

    /// <summary>Which edge of a note a press at an x is on. A note shorter than three grabs has a third at each end and the middle third always moves.</summary>
    /// <param name="x">The x of the press.</param>
    /// <param name="left">The left side of the note.</param>
    /// <param name="right">The right side of the note.</param>
    /// <returns>The edge.</returns>
    public static NoteEdge EdgeAt(double x, double left, double right)
    {
        double width = right - left;
        if (!(width > 0)) return NoteEdge.None;
        double zone = Math.Min(EdgeGrab, width / 3);
        return x >= right - zone ? NoteEdge.Right : x <= left + zone ? NoteEdge.Left : NoteEdge.None;
    }

    /// <summary>Holds a row height to its limits; a number that is not one gives the first height.</summary>
    /// <param name="height">The height.</param>
    /// <returns>The height.</returns>
    public static double ClampRow(double height) => double.IsFinite(height) ? Math.Clamp(height, MinRow, MaxRow) : FirstRow;

    /// <summary>Holds the pixels of a beat to their limits.</summary>
    /// <param name="pixels">The pixels.</param>
    /// <returns>The pixels.</returns>
    public static double ClampBeat(double pixels) => double.IsFinite(pixels) ? Math.Clamp(pixels, MinBeatPixels, MaxBeatPixels) : 40;

    /// <summary>The scroll that keeps the pitch under the mouse where it was when the rows get another height.</summary>
    /// <param name="rowsAbove">How many rows (with a fraction) lie above the mouse, from the top of all 128 rows.</param>
    /// <param name="mouseFromTop">The y of the mouse, from the top of the grid.</param>
    /// <param name="newRow">The new height of a row.</param>
    /// <returns>The scroll from the top; never under 0.</returns>
    public static double ScrollForRow(double rowsAbove, double mouseFromTop, double newRow) => Math.Max(0, (rowsAbove * newRow) - mouseFromTop);

    /// <summary>The row height that shows a number of rows in a grid of a height.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="gridHeight">The height of the grid.</param>
    /// <returns>The height, held to its limits.</returns>
    public static double RowForRows(double rows, double gridHeight) => ClampRow(gridHeight / Math.Max(1, rows));

    /// <summary>The starts of the notes a paint drag puts down, from where the last one ended to where the mouse is. A place that is not free is passed over, and the stretch goes on.</summary>
    /// <param name="next">The start of the next note.</param>
    /// <param name="upTo">The beat of the mouse.</param>
    /// <param name="length">The length of each note.</param>
    /// <param name="clipEnd">Where the clip ends; a note never starts at or after it.</param>
    /// <param name="free">Whether a note may be put at a start.</param>
    /// <returns>The starts and where the next one will go.</returns>
    public static (List<double> Starts, double Next) PaintStarts(double next, double upTo, double length, double clipEnd, Func<double, bool> free)
    {
        ArgumentNullException.ThrowIfNull(free);
        List<double> starts = [];
        if (!(length > 1e-6) || !double.IsFinite(next) || !double.IsFinite(upTo)) return (starts, next);
        for (int guard = 0; guard < 4096 && next <= upTo + 1e-9 && next < clipEnd - 1e-6; guard++)
        {
            if (free(next)) starts.Add(next);
            next = Math.Round(next + length, 6);
        }

        return (starts, next);
    }

    /// <summary>The x where a line crosses a note: at the middle of the note's row. A line along one row cuts only where it starts.</summary>
    /// <param name="from">One end of the line.</param>
    /// <param name="to">The other end.</param>
    /// <param name="note">The rectangle of the note.</param>
    /// <returns>The x, or null when the line does not cross the note.</returns>
    public static double? CutX(Point from, Point to, Rect note)
    {
        double middle = note.Top + (note.Height / 2);
        if (Math.Abs(to.Y - from.Y) < 1e-6) return note.Contains(from) ? from.X : null;
        if (middle < Math.Min(from.Y, to.Y) || middle > Math.Max(from.Y, to.Y)) return null;
        double x = from.X + ((to.X - from.X) * (middle - from.Y) / (to.Y - from.Y));
        return x >= note.Left && x <= note.Right ? x : null;
    }

    /// <summary>How many beats wide the view is after Shift+1 to Shift+4.</summary>
    /// <param name="number">1 the whole clip, 2 one bar, 3 four bars, 4 eight bars.</param>
    /// <param name="clipBeats">The length of the clip.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The beats, or null for another number.</returns>
    public static double? PresetBeats(int number, double clipBeats, double beatsPerBar)
    {
        double bar = beatsPerBar > 0 ? beatsPerBar : 4;
        return number switch
        {
            1 => Math.Max(bar, clipBeats),
            2 => bar,
            3 => bar * 4,
            4 => bar * 8,
            _ => null,
        };
    }

    /// <summary>The pixels of a beat that show a number of beats in a width.</summary>
    /// <param name="beats">The beats.</param>
    /// <param name="width">The width.</param>
    /// <returns>The pixels, held to their limits.</returns>
    public static double BeatPixelsFor(double beats, double width) => ClampBeat(width / Math.Max(beats, 1.0 / 64));

    /// <summary>The frame of the overview bar: the part of the clip that is seen.</summary>
    /// <param name="scrollBeat">The beat at the left edge of the roll.</param>
    /// <param name="viewBeats">The beats the roll shows.</param>
    /// <param name="totalBeats">The beats of the clip (and the spare bar).</param>
    /// <param name="width">The width of the bar.</param>
    /// <returns>The left edge and the width of the frame, at least 8 pixels wide and inside the bar.</returns>
    public static (double X, double Width) Frame(double scrollBeat, double viewBeats, double totalBeats, double width)
    {
        if (!(width > 0) || !(totalBeats > 0)) return (0, Math.Max(0, width));
        double minimum = Math.Min(8, width);
        double w = Math.Clamp(viewBeats / totalBeats * width, minimum, width);
        double x = Math.Clamp(scrollBeat / totalBeats * width, 0, width - w);
        return (x, w);
    }

    /// <summary>The scroll (in beats) that puts the middle of the frame at an x of the bar.</summary>
    /// <param name="x">The x in the bar.</param>
    /// <param name="viewBeats">The beats the roll shows.</param>
    /// <param name="totalBeats">The beats of the clip.</param>
    /// <param name="width">The width of the bar.</param>
    /// <returns>The beat at the left edge of the roll; not under 0.</returns>
    public static double ScrollAt(double x, double viewBeats, double totalBeats, double width) =>
        !(width > 0) ? 0 : Math.Max(0, (Math.Clamp(x, 0, width) / width * totalBeats) - (viewBeats / 2));

    /// <summary>The view after the left or the right edge of the frame was dragged to an x: the beats from the left edge, and how many are shown.</summary>
    /// <param name="left">The x of the left edge of the frame.</param>
    /// <param name="right">The x of the right edge.</param>
    /// <param name="totalBeats">The beats of the clip.</param>
    /// <param name="width">The width of the bar.</param>
    /// <returns>The first beat shown and the beats shown (at least one sixteenth).</returns>
    public static (double First, double Beats) ViewOfFrame(double left, double right, double totalBeats, double width)
    {
        if (!(width > 0)) return (0, Math.Max(1.0 / 16, totalBeats));
        double a = Math.Clamp(Math.Min(left, right), 0, width), b = Math.Clamp(Math.Max(left, right), 0, width);
        return (a / width * totalBeats, Math.Max(1.0 / 16, (b - a) / width * totalBeats));
    }

    /// <summary>The line of the status bar for a place of the grid: "C5, bar 2 beat 3, 1/8".</summary>
    /// <param name="pitch">The pitch.</param>
    /// <param name="beat">The beats from bar 1.</param>
    /// <param name="grid">The bars.</param>
    /// <param name="snapValue">The note value of the snap ("1/8"), or "free".</param>
    /// <returns>The text.</returns>
    public static string Place(int pitch, double beat, RollBars grid, string snapValue)
    {
        ArgumentNullException.ThrowIfNull(grid);
        double at = Math.Max(0, beat);
        int bar = grid.BarOf(at);
        double inBar = at - grid.Start(bar) + 1;
        string where = $"bar {bar.ToString(CultureInfo.InvariantCulture)} beat {inBar.ToString("0.##", CultureInfo.InvariantCulture)}";
        return $"{PitchNames.Shown(Math.Clamp(pitch, 0, 127))}, {where}, {snapValue}";
    }

    /// <summary>The line of the status bar for a length that is dragged: "length 1/8".</summary>
    /// <param name="start">The start of the note.</param>
    /// <param name="length">Its length.</param>
    /// <param name="grid">The bars.</param>
    /// <returns>The text.</returns>
    public static string LengthLine(double start, double length, RollBars grid) => "Length " + RollTies.LengthText(start, length, grid);

    /// <summary>The pitches a Play drag sounds: the notes that start between two places it passed, or at a press the notes that sound at that place.</summary>
    /// <param name="notes">The notes (start, length, pitch).</param>
    /// <param name="from">Where the mouse was.</param>
    /// <param name="to">Where it is.</param>
    /// <param name="press">Whether this is the press: then the notes under the place sound.</param>
    /// <returns>The pitches, once each, in the order of the notes' starts.</returns>
    public static List<int> Passed(IReadOnlyList<(double Start, double Length, int Pitch)> notes, double from, double to, bool press)
    {
        ArgumentNullException.ThrowIfNull(notes);
        double low = Math.Min(from, to), high = Math.Max(from, to);
        return [.. notes
            .Where(n => press ? n.Start <= from + 1e-9 && n.Start + n.Length > from + 1e-9 : n.Start > low + 1e-9 && n.Start <= high + 1e-9)
            .OrderBy(n => n.Start)
            .Select(n => n.Pitch)
            .Distinct()];
    }
}
