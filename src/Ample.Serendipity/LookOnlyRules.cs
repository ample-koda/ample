namespace Ample.Serendipity;

/// <summary>
/// What the window still does while an older state is only looked at (the web's <c>S.peek</c>): show, search, move around, play that state. It is a list of what is
/// allowed, so a command that is added later is off until somebody decides that it changes nothing.
/// </summary>
public static class LookOnlyRules
{
    // the commands of the key map that write nothing in the project; Play builds the older state in a folder of its own
    private static readonly HashSet<string> Commands = new(StringComparer.Ordinal)
    {
        "build-play", "build-play-alt", "play-live", "stop", "play-pause", "debug-stop", "view-properties", "view-explorer", "view-toolbox", "settings",
        "view-blocks", "view-source", "view-arrangement",
        "view-roll", "view-mixer", "view-playlist", "roll-window", "redux", "history", "branches", "history-graph", "compare", "look-only", "exit-preview", "close",
        "find-replace", "command-palette", "keyboard-shortcuts", "visualiser", "source-control", "bars-wider", "bars-narrower", "play-mode",
        "pattern-song", "pattern-next", "pattern-previous", "view-rack", "view-waveforms", "close-windows", "go-definition", "find-references",
        "show-on-board", "roll-at-caret", "ignore-session", "show-ignored", "check-output", "board-copy",
    };

    // menus whose items show or explain; the items in them that do more are named below
    private static readonly HashSet<string> Menus = new(StringComparer.Ordinal) { "View", "Play", "Options", "Assistance" };

    private static readonly HashSet<string> Never = new(StringComparer.Ordinal)
    {
        "Play/Record", "Play/Capture", "Play/Plugins on the keys", "Play/Shared with the song", "Play/Own copy", "Assistance/Doctor", "View/Waveform style",
    };

    private static readonly HashSet<string> Single = new(StringComparer.Ordinal) { "File/Exit", "Edit/Copy", "Edit/Select all" };

    /// <summary>Gets the ids of the allowed commands.</summary>
    public static IReadOnlyCollection<string> AllowedCommands => Commands;

    /// <summary>Gets the menu items that are named one by one, as "Menu/Item".</summary>
    public static IReadOnlyCollection<string> NamedItems => [.. Never, .. Single];

    /// <summary>Whether a command of the key map may run.</summary>
    /// <param name="command">The id.</param>
    /// <returns>True when it changes nothing.</returns>
    public static bool Allows(string? command) => command is not null && Commands.Contains(command);

    /// <summary>Whether a menu item may be chosen.</summary>
    /// <param name="menu">The name of the top menu.</param>
    /// <param name="item">The header of the item.</param>
    /// <param name="tag">Its tag ("keys:id" names a command of the key map, which then decides), or null.</param>
    /// <returns>True when it changes nothing.</returns>
    public static bool AllowsMenu(string? menu, string? item, string? tag)
    {
        if (tag is not null && tag.StartsWith("keys:", StringComparison.Ordinal)) return Allows(tag[5..]);
        string path = Plain(menu) + "/" + Plain(item);
        return !Never.Contains(path) && (Menus.Contains(Plain(menu)) || Single.Contains(path));
    }

    /// <summary>Whether a submenu stays shut, whatever is in it.</summary>
    /// <param name="menu">The name of the top menu.</param>
    /// <param name="item">The header of the submenu.</param>
    /// <returns>True when nothing in it may be chosen.</returns>
    public static bool Closes(string? menu, string? item) => Never.Contains(Plain(menu) + "/" + Plain(item));

    /// <summary>Whether a file of a revision can be shown (a text the Studio opens; the binary ones are kept in the history as well).</summary>
    /// <param name="path">The project path.</param>
    /// <param name="text">Its content.</param>
    /// <returns>True when it can.</returns>
    public static bool CanShow(string path, string? text) => text is not null && !text.Contains('\0', StringComparison.Ordinal) && FileSwitcher.CanOpen(path);

    private static string Plain(string? header) => (header ?? string.Empty).Replace("_", string.Empty, StringComparison.Ordinal).Trim().TrimEnd('…', '.');
}
