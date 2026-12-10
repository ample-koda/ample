namespace Ample.Serendipity;

/// <summary>
/// Every place of the Studio that puts a popup by <see cref="TipPlacement"/>, with its own space to the line. The popups call these, never
/// <see cref="TipPlacement.Place"/> itself, so <c>TipPlacementCallersTests</c> runs the same cases against every one of them.
/// </summary>
internal static class TipCallers
{
    /// <summary>A place: size of the popup, the line (top, bottom), the token and the room, all in the coordinates the popup is placed in.</summary>
    /// <param name="width">The width of the popup.</param>
    /// <param name="height">The height of the popup.</param>
    /// <param name="lineTop">The top of the line.</param>
    /// <param name="lineBottom">The bottom of the line.</param>
    /// <param name="token">The token (the hovered word, the caret, the chip, the button, the click).</param>
    /// <param name="room">The room the popup must stay in.</param>
    /// <returns>The place.</returns>
    internal delegate TipPlace Placer(double width, double height, double lineTop, double lineBottom, TipBox token, TipBox room);

    /// <summary>The hover popup of the code editor (tips and value details).</summary>
    internal static readonly Placer Hover = (w, h, top, bottom, token, room) => TipPlacement.Place(w, h, top, bottom, token, room);

    /// <summary>The popup at the caret (the quick-action list).</summary>
    internal static readonly Placer Caret = (w, h, top, bottom, token, room) => TipPlacement.Place(w, h, top, bottom, token, room, gap: 2);

    /// <summary>The tip of a fold chip ("Unfold line"): the line is the whole line, not the chip.</summary>
    internal static readonly Placer FoldChip = (w, h, top, bottom, token, room) => TipPlacement.Place(w, h, top, bottom, token, room, gap: 2);

    /// <summary>The tooltips of the board's zoom bar: the button is the line.</summary>
    internal static readonly Placer ZoomBar = (w, h, top, bottom, token, room) => TipPlacement.Place(w, h, top, bottom, token, room);

    /// <summary>The right-click menu of the code editor.</summary>
    internal static readonly Placer Menu = (w, h, top, bottom, token, room) => TipPlacement.Place(w, h, top, bottom, token, room, gap: 2);

    /// <summary>The right-click menu of the position display of the transport bar: the display is the line.</summary>
    internal static readonly Placer DisplayMenu = (w, h, top, bottom, token, room) => TipPlacement.Place(w, h, top, bottom, token, room, gap: 2);

    /// <summary>All of them, for the tests.</summary>
    internal static readonly (string Name, Placer Place)[] All =
        [("hover", Hover), ("caret", Caret), ("fold chip", FoldChip), ("zoom bar", ZoomBar), ("menu", Menu), ("display menu", DisplayMenu)];
}
