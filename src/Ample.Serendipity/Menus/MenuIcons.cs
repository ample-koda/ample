using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>The icons of the rows of buttons in the right-click menus, drawn as lines in a box of 18.</summary>
internal static class MenuIcons
{
    private static readonly Dictionary<string, Geometry> Shapes = new(StringComparer.Ordinal)
    {
        ["play"] = Of("M5,3 L15,9 L5,15 Z"),
        ["mute"] = Of("M2,7 V11 H5 L9,14 V4 L5,7 Z M12,7 L16,11 M16,7 L12,11"),
        ["unmute"] = Of("M2,7 V11 H5 L9,14 V4 L5,7 Z M12,6 A4,4 0 0 1 12,12 M14,3.5 A7,7 0 0 1 14,14.5"),
        ["solo"] = Of("M3,12 V9 A6,6 0 0 1 15,9 V12 M2,11 H5 V16 H2 Z M13,11 H16 V16 H13 Z"),
        ["bypass"] = Of("M9,2 V9 M5.5,4.5 A6,6 0 1 0 12.5,4.5"),
        ["cut"] = Of("M7.5,14 A2.5,2.5 0 1 1 2.5,14 A2.5,2.5 0 1 1 7.5,14 Z M15.5,14 A2.5,2.5 0 1 1 10.5,14 A2.5,2.5 0 1 1 15.5,14 Z M6,12 L13,2 M12,12 L5,2"),
        ["copy"] = Of("M6,6 H15 V16 H6 Z M12,6 V2 H3 V12 H6"),
        ["paste"] = Of("M3,3 H15 V16 H3 Z M6,1.5 H12 V4.5 H6 Z M6,9 H12 M6,12 H12"),
        ["duplicate"] = Of("M2,5 H10 V13 H2 Z M14,6 V12 M11,9 H17"),
        ["left"] = Of("M16,9 H3 M7,4 L2,9 L7,14"),
        ["right"] = Of("M2,9 H15 M11,4 L16,9 L11,14"),
        ["up"] = Of("M9,16 V3 M4,8 L9,3 L14,8"),
        ["down"] = Of("M9,2 V15 M4,10 L9,15 L14,10"),
        ["reset"] = Of("M4,7 A6,6 0 1 1 3,11 M3,3 V8 H8"),
        ["none"] = Of("M4,4 L14,14 M14,4 L4,14"),
        ["find"] = Of("M12.5,7.5 A5,5 0 1 1 2.5,7.5 A5,5 0 1 1 12.5,7.5 Z M11.5,11.5 L16,16"),
    };

    /// <summary>The icon with a name.</summary>
    /// <param name="name">The name in the plan.</param>
    /// <returns>The lines, or null.</returns>
    public static Geometry? Named(string name) => Shapes.GetValueOrDefault(name);

    private static Geometry Of(string path) => StaticFrozen.Of(Geometry.Parse(path));
}
