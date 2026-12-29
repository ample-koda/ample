using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>The icons that only AMPLE Metal draws, in the 24 x 24 box of <see cref="BarGlyph"/>, each with lines and no fill.</summary>
internal static class StudioIcons
{
    /// <summary>A new song, an open folder and a disk.</summary>
    internal static readonly Geometry New = Of("M6 3h8l4 4v14H6zM14 3v4h4"), Open = Of("M3 19V5h6l2 3h8v3M3 19l3-8h16l-3 8z"), Save = Of("M4 4h13l3 3v13H4zM8 4v5h7V4M8 20v-6h8v6");

    /// <summary>One step back and one step on.</summary>
    internal static readonly Geometry Undo = Of("M8 5L4 9l4 4M4 9h10a5 5 0 0 1 0 10h-3"), Redo = Of("M16 5l4 4-4 4M20 9H10a5 5 0 0 0 0 10h3");

    /// <summary>The panels.</summary>
    internal static readonly Geometry Project = Of("M3 5h18v14H3zM3 9h18"), Toolbox = Of("M3 8h18v11H3zM8 8V5h8v3M3 13h18"),
        Mixer = Of("M6 4v16M12 4v16M18 4v16M4 9h4M10 15h4M16 7h4"), Properties = Of("M9 6h11M9 12h11M9 18h11M4 6h1M4 12h1M4 18h1");

    /// <summary>A looking glass, the lanes and a note.</summary>
    internal static readonly Geometry Search = Of("M10 4a6 6 0 1 0 0.01 0zM14.5 14.5L20 20"), Lanes = Of("M3 5h9M3 10h15M3 15h7M3 20h12"),
        Note = Of("M9 17V5l10-2v12M9 17a2.5 2.5 0 1 1-5 0a2.5 2.5 0 1 1 5 0M19 15a2.5 2.5 0 1 1-5 0a2.5 2.5 0 1 1 5 0");

    /// <summary>The tools of the Playlist: an arrow, a pencil, scissors, an eraser and a speaker with a cross.</summary>
    internal static readonly Geometry Select = Of("M6 3l12 10h-6l-4 6z"), Draw = Of("M4 20l1-4L16 5l3 3L8 19zM14 7l3 3"),
        Cut = Of("M6 6a2.5 2.5 0 1 0 0.01 0zM6 13a2.5 2.5 0 1 0 0.01 0zM8 10L20 18M8 14L20 6"), Erase = Of("M4 15L13 6l6 6-7 7H8zM9 10l6 6"),
        Silence = Of("M4 10h4l5-4v12l-5-4H4zM16 10l4 4M20 10l-4 4");

    /// <summary>The note in the tab of a song, as a picture.</summary>
    internal static readonly ImageSource SongTab = StaticFrozen.Of(new DrawingImage(new DrawingGroup
    {
        Transform = new ScaleTransform(0.6, 0.6),
        Children = { new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(-3, -3, 30, 30))), new GeometryDrawing(null, new Pen(Brushes.White, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Note) },
    }));

    private static Geometry Of(string path) => StaticFrozen.Of(Geometry.Parse(path));
}
