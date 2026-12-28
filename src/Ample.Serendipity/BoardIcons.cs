using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>The icons of the bar at the lower right of the board, drawn as lines in a box of <see cref="Size"/>.</summary>
internal static class BoardIcons
{
    /// <summary>The width and height of an icon.</summary>
    public const double Size = 16;

    private static readonly Dictionary<string, Geometry> Shapes = new(StringComparer.Ordinal)
    {
        ["map"] = Lines("M2,3 H14 V13 H2 Z M8,8 H12 V11 H8 Z"),                                                             // the board and the part in view
        ["lights"] = Lines("M6,11 C6,9.5 4,8.8 4,6 A4,4 0 1 1 12,6 C12,8.8 10,9.5 10,11 Z M6.5,13.5 H9.5"),                 // a lamp
        ["waves"] = Lines("M2,7 V9 M5,4.5 V11.5 M8,2.5 V13.5 M11,5 V11 M14,7 V9"),                                          // the bars of a sound
        ["fit"] = Lines("M2,5.5 V2 H5.5 M10.5,2 H14 V5.5 M14,10.5 V14 H10.5 M5.5,14 H2 V10.5"),                             // the four corners
    };

    /// <summary>The icon of a button.</summary>
    /// <param name="act">The button.</param>
    /// <returns>The lines, or null for a button with a word.</returns>
    public static Geometry? Of(string act) => Shapes.GetValueOrDefault(act);

    private static Geometry Lines(string path)
    {
        Geometry shape = Geometry.Parse(path);
        shape.Freeze();
        return shape;
    }
}
