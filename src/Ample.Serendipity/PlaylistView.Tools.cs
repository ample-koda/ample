using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>What the left button does on the clips of the Playlist.</summary>
public enum PlaylistTool
{
    /// <summary>It chooses and moves clips.</summary>
    Select,

    /// <summary>On an empty place it draws clips, one behind the other in a drag.</summary>
    Draw,

    /// <summary>It cuts a clip in two.</summary>
    Cut,

    /// <summary>It takes clips away.</summary>
    Erase,

    /// <summary>It mutes a line for listening, or lets it sound again; the song does not change.</summary>
    Mute,
}

/// <summary>The tools of the Playlist: the same edits as the mouse schemes and the menus, with a button for each. Until one is chosen the mouse scheme decides.</summary>
public sealed partial class PlaylistView
{
    private static readonly Pen CutPen = StaticFrozen.Of(new Pen(Brushes.White, 2));
    private PlaylistTool? tool;
    private (PlaylistLine Line, double At)? cutSpot;   // where a click would cut

    /// <summary>Raised when another tool is chosen.</summary>
    public event Action? ToolChanged;

    /// <summary>Gets or sets the tool.</summary>
    public PlaylistTool Tool
    {
        get => tool ?? (RackGestures.Nectar ? PlaylistTool.Draw : PlaylistTool.Select);
        set
        {
            tool = value;
            cutSpot = null;
            hoverSpot = null;
            InvalidateVisual();
            ToolChanged?.Invoke();
        }
    }

    private bool Draws => Tool == PlaylistTool.Draw;

    /// <summary>The tool a command chooses, or null.</summary>
    /// <param name="command">The id of the command.</param>
    /// <returns>The tool.</returns>
    internal static PlaylistTool? ToolOf(string command) => command switch
    {
        "pl-tool-draw" => PlaylistTool.Draw,
        "pl-tool-select" => PlaylistTool.Select,
        "pl-tool-cut" => PlaylistTool.Cut,
        "pl-tool-erase" => PlaylistTool.Erase,
        "pl-tool-mute" => PlaylistTool.Mute,
        _ => null,
    };

    /// <summary>What a press of the left button does with the tools Cut, Erase and Mute.</summary>
    /// <param name="at">The place.</param>
    /// <returns>True when the tool took it; false for another tool, or a place that is no line.</returns>
    internal bool ToolDown(Point at)
    {
        if (Tool is not (PlaylistTool.Cut or PlaylistTool.Erase or PlaylistTool.Mute) || at.X < HeaderWidth) return false;
        if (RowAt(at.Y) is not { Kind: RowKind.Line or RowKind.Part, Line: { } line }) return false;
        if (Tool == PlaylistTool.Mute)
        {
            ToggleMute(line.Id);
            return true;
        }

        if (Tool == PlaylistTool.Erase)
        {
            sweep = new Sweep(null, string.Empty, 0);
            SweepTo(at);
            CaptureMouse();
            return true;
        }

        if (ClipAt(at) is not { Clip.Implicit: false } hit) return true;
        Choose(hit.Line, hit.Clip);
        if (CutPlace(hit.Clip, at.X) is { } place) CutClip(hit.Clip.Block, hit.Clip.Index, place);
        return true;
    }

    // the place on the grid nearest to the mouse where a clip can be cut, or null at its ends
    private double? CutPlace(PlaylistClip clip, double x)
    {
        double step = GridBars < 1 ? GridBars : clip.Fine ? FreeBars : 1, place = OnGrid(BarAt(x) + 1, step);
        return place > clip.Start + 1e-6 && place < clip.Start + clip.Span - 1e-6 ? place : null;
    }

    private void ToolMove(Point at)
    {
        (PlaylistLine, double)? spot = Tool == PlaylistTool.Cut && ClipAt(at) is { Clip.Implicit: false } hit && CutPlace(hit.Clip, at.X) is { } place ? (hit.Line, place) : null;
        if (spot == cutSpot) return;
        cutSpot = spot;
        InvalidateVisual();
    }

    private Cursor? ToolCursor(Point at) => Tool is PlaylistTool.Cut or PlaylistTool.Erase or PlaylistTool.Mute && ClipAt(at) is { Clip.Implicit: false } ? Cursors.Cross : null;

    // the line where a click cuts
    private void DrawCut(DrawingContext dc)
    {
        if (cutSpot is not { } cut || !IsMouseOver || rows.FirstOrDefault(r => r.Kind is RowKind.Line or RowKind.Part && r.Line?.Id == cut.Line.Id) is not { } row) return;
        Rect box = ClipRect(row, cut.At, 1);
        if (box.Left >= HeaderWidth) dc.DrawLine(CutPen, new Point(Math.Round(box.Left), box.Top), new Point(Math.Round(box.Left), box.Bottom));
    }
}
