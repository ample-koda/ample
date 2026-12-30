using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>One command of the Studio that a key can start.</summary>
/// <param name="Id">The id in settings.json ("build-play").</param>
/// <param name="Title">The name people read.</param>
/// <param name="DefaultKeys">The keys it has when the person changed nothing ("Ctrl+S"; empty for none).</param>
/// <param name="InText">Whether the keys also work while a text field has the focus (a save does; an undo belongs to the field).</param>
/// <param name="InEditor">Whether the keys also work in the code editor (Space types a space there).</param>
/// <param name="EditorOnly">Whether the keys work only in the code editor (IntelliSense, go to definition, rename): elsewhere the key goes on to the control.</param>
/// <param name="BoardOnly">Whether the keys work only on the block board (copy, paste, duplicate of blocks): elsewhere the key goes on to the control.</param>
/// <param name="View">The view that runs the keys when it has the focus ("roll"), or null for a command of the window. Keys of different views may be the same.</param>
public sealed record StudioCommand(string Id, string Title, string DefaultKeys, bool InText, bool InEditor = true, bool EditorOnly = false, bool BoardOnly = false, string? View = null);

/// <summary>A key with its modifiers, as the map compares them.</summary>
/// <param name="Key">The key.</param>
/// <param name="Modifiers">Ctrl, Shift, Alt, Windows.</param>
public readonly record struct KeyChord(Key Key, ModifierKeys Modifiers)
{
    /// <summary>Writes the chord as people read it ("Ctrl+Shift+S").</summary>
    /// <returns>The text.</returns>
    public override string ToString()
    {
        List<string> parts = [];
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(KeyMap.KeyName(Key));
        return string.Join("+", parts);
    }
}

/// <summary>The key that plays the song.</summary>
/// <param name="Keys">The keys, or null when the person took them away.</param>
/// <param name="Builds">Whether it is the key of Build and play (else that of Play or pause).</param>
public readonly record struct PlayKey(string? Keys, bool Builds);

/// <summary>
/// The shortcuts of the Studio (plan task L): every command with its default keys, the person's own keys from the settings on top, and the reading and writing of key texts.
/// One table: the window, the menu texts and the settings page all read it, so a key is never shown for one command and started for another.
/// </summary>
public static class KeyMap
{
    /// <summary>Gets every command that can have keys, in the order the settings show them.</summary>
    public static IReadOnlyList<StudioCommand> Commands { get; } =
    [
        new("build-play", "Build and play (goes on while a Debug build waits)", "F5", InText: true),
        new("build", "Build", "F6", InText: true),
        new("export-audio", "Export the song audio (WAV, FLAC or MP3)", "Ctrl+R", InText: true),
        new("build-alt", "Build (second keys)", "Ctrl+Shift+B", InText: true),
        new("play-live", "Play in the chosen mode (without the debugger)", "Ctrl+F5", InText: true),
        new("play-mode", "Switch the play mode (Build, Fuse, Pulse)", "L", InText: false, InEditor: false),
        new("plugins-on-keys", "Toggle own copy of plugins on the keys", "Ctrl+Alt+K", InText: false),
        new("ask-koda", "Ask Koda about the control with the focus", "Ctrl+F1", InText: true),
        new("view-properties", "Show or hide Properties", "F4", InText: true),
        new("view-explorer", "Show Project", "Ctrl+Alt+L", InText: true),
        new("view-toolbox", "Show the Toolbox", "Ctrl+Alt+X", InText: true),
        new("build-play-alt", "Build and play (second keys)", "Ctrl+B", InText: true),   // as in the browser Studio (spec transport)
        new("play-pause", "Play or pause", "Space", InText: false, InEditor: false),
        new("stop", "Stop", "Esc", InText: true),
        new("new-song", "New song", "Ctrl+N", InText: false),
        new("open-project", "Open project", "Ctrl+Shift+O", InText: false),
        new("save", "Save", "Ctrl+S", InText: true),
        new("save-all", "Save all", "Ctrl+Shift+S", InText: true),
        new("close", "Close the file", "Ctrl+F4", InText: true),
        new("undo", "Undo", "Ctrl+Z", InText: false),
        new("redo", "Redo", "Ctrl+Y", InText: false),
        new("redo-alt", "Redo (second keys)", "Ctrl+Shift+Z", InText: false),
        new("find-replace", "Find and replace", "Ctrl+H", InText: false),
        new("settings", "Settings", "Ctrl+,", InText: false),
        new("view-blocks", "Show the blocks", "Ctrl+1", InText: false),
        new("view-source", "Show the source", "Ctrl+2", InText: false),
        new("view-arrangement", "Show the arrangement", "Ctrl+3", InText: false),
        new("view-roll", "Show the piano roll", "Ctrl+4", InText: false),
        new("view-mixer", "Show the mixer", "Ctrl+5", InText: false),
        new("view-playlist", "Show the playlist", "Ctrl+6", InText: false),
        new("go-back", "Back to the view before (also the side button of the mouse)", "Alt+Left", InText: false),
        new("go-forward", "Forward again (also the other side button of the mouse)", "Alt+Right", InText: false),
        new("roll-window", "Piano roll in a window", "Ctrl+Shift+4", InText: false),
        new("tracker-window", "Tracker of the chosen block (or the first one)", "Shift+F9", InText: false),
        new("redux", "AMPLE Redux", "Ctrl+Alt+R", InText: true),
        new("history", "History of this file", string.Empty, InText: false),
        new("source-control", "Source Control panel", "Ctrl+Alt+G", InText: true),
        new("source-control-on", "Turn on source control for this project", string.Empty, InText: true),
        new("source-control-off", "Turn off source control for this project", string.Empty, InText: true),
        new("branches", "Branches of the project", "Ctrl+Alt+B", InText: true),
        new("history-graph", "History graph of the project (every checkpoint)", "Ctrl+Alt+H", InText: true),
        new("compare", "Compare two checkpoints of the project", "Ctrl+Alt+D", InText: true),
        new("checkpoint", "Make a checkpoint", "Ctrl+Alt+S", InText: true),
        new("new-branch", "New branch from here", string.Empty, InText: true),
        new("tag-here", "Tag this checkpoint", string.Empty, InText: true),
        new("merge", "Merge a branch into the open one", string.Empty, InText: true),
        new("promote", "Make a branch the main branch", string.Empty, InText: true),
        new("clean-history", "Clean up unreachable checkpoints", string.Empty, InText: true),
        new("look-only", "Look at an older checkpoint, read-only", string.Empty, InText: true),
        new("exit-preview", "Exit the preview of an older checkpoint", string.Empty, InText: true),
        new("file-switcher", "Go to a file (quick switcher)", "Ctrl+P", InText: true),
        new("file-switcher-alt", "Go to a file (second keys)", "Ctrl+T", InText: true),
        new("reopen-closed", "Reopen the tab that was closed last", "Ctrl+Shift+T", InText: true),
        new("open-files", "List the open files", "Ctrl+Alt+Down", InText: true),
        new("command-palette", "Command palette (every command, searchable)", "Ctrl+Shift+P", InText: true),
        new("keyboard-shortcuts", "Keyboard shortcuts overview", string.Empty, InText: true),
        new("visualiser", "Open the Visualiser (its own window; F11 or Alt+Enter full screen)", "Ctrl+Shift+Y", InText: true),
        new("revert", "Revert the file to the saved text", string.Empty, InText: true),
        new("bars-wider", "Arrangement: wider bars", "Ctrl+Alt++", InText: false),
        new("bars-narrower", "Arrangement: narrower bars", "Ctrl+Alt+-", InText: false),
        new("complete", "Show suggestions (IntelliSense)", "Ctrl+Space", InText: false, EditorOnly: true),
        new("go-definition", "Go to definition", "F12", InText: false, EditorOnly: true),
        new("find-references", "Find all references", "Shift+F12", InText: false, EditorOnly: true),
        new("rename", "Rename", "F2", InText: false, EditorOnly: true),
        new("quick-actions", "Quick actions and fixes", "Ctrl+.", InText: false, EditorOnly: true),
        new("quick-actions-alt", "Quick actions and fixes (second keys)", "Alt+Enter", InText: false, EditorOnly: true),
        new("format", "Format document", "Shift+Alt+F", InText: false, EditorOnly: true),
        new("show-on-board", "Show the block on the board (Ctrl+click on its name)", string.Empty, InText: false, EditorOnly: true),
        new("roll-at-caret", "Open the notes of the block at the caret: the piano roll window, or the patterns view of drums", "Ctrl+Alt+P", InText: false, EditorOnly: true),
        new("board-copy", "Copy blocks", "Ctrl+C", InText: false, InEditor: false, BoardOnly: true),
        new("board-cut", "Cut blocks", "Ctrl+X", InText: false, InEditor: false, BoardOnly: true),
        new("board-paste", "Paste blocks", "Ctrl+V", InText: false, InEditor: false, BoardOnly: true),
        new("board-paste-special", "Paste special: choose what goes along", "Ctrl+Shift+V", InText: false, InEditor: false, BoardOnly: true),
        new("board-duplicate", "Duplicate blocks", "Ctrl+D", InText: false, InEditor: false, BoardOnly: true),
        new("board-controls-window", "Show all controls of the block in a window", "Shift+F4", InText: false, InEditor: false, BoardOnly: true),
        new("board-delete-disconnect", "Delete blocks and their links", "Ctrl+Del", InText: false, InEditor: false, BoardOnly: true),
        new("board-group", "Group the chosen blocks", "Ctrl+G", InText: false, InEditor: false, BoardOnly: true),
        new("board-ungroup", "Ungroup", "Ctrl+Shift+G", InText: false, InEditor: false, BoardOnly: true),
        new("board-group-up", "Out of the group", "Alt+Up", InText: false, InEditor: false, BoardOnly: true),
        new("roll-copy", "Piano roll: copy notes", "Ctrl+C", InText: false, View: "roll"),
        new("roll-cut", "Piano roll: cut notes", "Ctrl+X", InText: false, View: "roll"),
        new("roll-paste", "Piano roll: paste notes (at the pointer, else the play position)", "Ctrl+V", InText: false, View: "roll"),
        new("roll-paste-text", "Piano roll: paste note text from the clipboard", "Ctrl+Shift+V", InText: false, View: "roll"),
        new("roll-duplicate", "Piano roll: duplicate the selection to the right", "Ctrl+D", InText: false, View: "roll"),
        new("roll-quantize", "Piano roll: quantize the selection (or all notes)", "Ctrl+Q", InText: false, View: "roll"),
        new("roll-split", "Piano roll: split notes at the play position", "S", InText: false, View: "roll"),
        new("roll-chord-inversion-up", "Piano roll: chord inversion up (the chords of the selection)", "Alt+Up", InText: false, View: "roll"),
        new("roll-chord-inversion-down", "Piano roll: chord inversion down (the chords of the selection)", "Alt+Down", InText: false, View: "roll"),
        new("roll-chord-drop2", "Piano roll: drop 2 (the chords of the selection)", "Alt+2", InText: false, View: "roll"),
        new("roll-chord-open", "Piano roll: open voicing (the chords of the selection)", "Shift+Alt+Up", InText: false, View: "roll"),
        new("roll-chord-close", "Piano roll: close voicing (the chords of the selection)", "Shift+Alt+Down", InText: false, View: "roll"),
        new("roll-tool-draw", "Piano roll tool: Draw", "P", InText: false, View: "roll"),
        new("roll-tool-paint", "Piano roll tool: Paint", "B", InText: false, View: "roll"),
        new("roll-tool-delete", "Piano roll tool: Delete", "D", InText: false, View: "roll"),
        new("roll-tool-slice", "Piano roll tool: Slice", "C", InText: false, View: "roll"),
        new("roll-tool-select", "Piano roll tool: Select", "E", InText: false, View: "roll"),
        new("roll-tool-zoom", "Piano roll tool: Zoom", "Z", InText: false, View: "roll"),
        new("roll-tool-play", "Piano roll tool: Play", "Y", InText: false, View: "roll"),
        new("roll-octave-up", "Piano roll: move the selection an octave up", "Ctrl+Up", InText: false, View: "roll"),
        new("roll-octave-down", "Piano roll: move the selection an octave down", "Ctrl+Down", InText: false, View: "roll"),
        new("roll-lane-up", "Piano roll: raise the value of the lane for the selection by 1", "Alt+PageUp", InText: false, View: "roll"),
        new("roll-lane-down", "Piano roll: lower the value of the lane for the selection by 1", "Alt+PageDown", InText: false, View: "roll"),
        new("roll-lane-up-10", "Piano roll: raise the value of the lane for the selection by 10", "Shift+Alt+PageUp", InText: false, View: "roll"),
        new("roll-lane-down-10", "Piano roll: lower the value of the lane for the selection by 10", "Shift+Alt+PageDown", InText: false, View: "roll"),
        new("roll-zoom-in", "Piano roll: zoom in on time", "PageUp", InText: false, View: "roll"),
        new("roll-zoom-out", "Piano roll: zoom out on time", "PageDown", InText: false, View: "roll"),
        new("roll-view-clip", "Piano roll: show the whole clip", "Shift+1", InText: false, View: "roll"),
        new("roll-view-1", "Piano roll: show one bar", "Shift+2", InText: false, View: "roll"),
        new("roll-view-4", "Piano roll: show four bars", "Shift+3", InText: false, View: "roll"),
        new("roll-view-8", "Piano roll: show eight bars", "Shift+4", InText: false, View: "roll"),
        new("roll-view-selection", "Piano roll: zoom to the selection", "Shift+5", InText: false, View: "roll"),
        new("roll-legato", "Piano roll: legato (each note reaches the next one)", "Ctrl+L", InText: false, View: "roll"),
        new("roll-glue", "Piano roll: glue notes that touch", "Ctrl+G", InText: false, View: "roll"),
        new("roll-chop", "Piano roll: chop notes into pieces", "Alt+U", InText: false, View: "roll"),
        new("roll-strum", "Piano roll: strum chords", "Alt+S", InText: false, View: "roll"),
        new("arr-timing", "Arrangement: exact timing of the chosen clip", "Enter", InText: false, View: "arrangement"),
        new("arr-play-block", "Arrangement: play the block of the chosen clip", "Ctrl+Enter", InText: false, View: "arrangement"),
        new("arr-show-source", "Arrangement: show the block of the chosen clip in the source", "Shift+Enter", InText: false, View: "arrangement"),
        new("arr-move-earlier", "Arrangement: move the chosen clip a bar earlier", "Ctrl+Left", InText: false, View: "arrangement"),
        new("arr-move-later", "Arrangement: move the chosen clip a bar later", "Ctrl+Right", InText: false, View: "arrangement"),
        new("arr-shorter", "Arrangement: make the chosen clip a bar shorter", "Shift+Left", InText: false, View: "arrangement"),
        new("arr-longer", "Arrangement: make the chosen clip a bar longer", "Shift+Right", InText: false, View: "arrangement"),
        new("arr-split", "Arrangement: split the chosen clip at the play position", "S", InText: false, View: "arrangement"),
        new("arr-copy", "Arrangement: copy the chosen clip after itself", "D", InText: false, View: "arrangement"),
        new("pl-mute", "Playlist: mute the chosen line (preview only)", "M", InText: false, View: "playlist"),
        new("pl-solo", "Playlist: solo the chosen line (preview only)", "Shift+M", InText: false, View: "playlist"),
        new("pl-chain", "Playlist: open or close the chain of the chosen line", "O", InText: false, View: "playlist"),
        new("pl-rename", "Playlist: rename the chosen line", "F2", InText: false, View: "playlist"),
        new("pl-hear", "Playlist: hear the mute and solo preview", "H", InText: false, View: "playlist"),
        new("suppress-here", "Suppress the warning here (# ample-ignore)", string.Empty, InText: false, EditorOnly: true),
        new("ignore-session", "Ignore the warning this session", string.Empty, InText: false, EditorOnly: true),
        new("show-ignored", "Show the ignored warnings", string.Empty, InText: false, EditorOnly: true),
        new("check-output", "What ample check would print", string.Empty, InText: false, EditorOnly: true),
        // debugging the build of a song (plan/native-studio-build-log.md BL6); F5 goes on while the build waits at a breakpoint
        new("debug-build", "Debug build (stops at breakpoints)", "Alt+F5", InText: true),
        new("debug-breakpoint", "Set or remove a breakpoint on the line", "F9", InText: false, EditorOnly: true),
        new("debug-step-over", "Debug: step over", "F10", InText: true),
        new("debug-step-into", "Debug: step into", "F11", InText: true),
        new("debug-step-out", "Debug: step out", "Shift+F11", InText: true),
        new("debug-stop", "Debug: stop debugging", "Shift+F5", InText: true),
        // the commands of the lanes (plan/nectar/CONTRACTS.md): no keys in the Visual Studio profile, so nothing changes for who has it; the Nectar profile gives them their keys
        new("pattern-song", "Play the pattern or the song", string.Empty, InText: false, InEditor: false),
        new("new-pattern", "New pattern", string.Empty, InText: false),
        new("pattern-next", "Next pattern", string.Empty, InText: false),
        new("pattern-previous", "Previous pattern", string.Empty, InText: false),
        new("record", "Record", string.Empty, InText: false, InEditor: false),
        new("metronome", "Metronome", string.Empty, InText: true),
        new("count-in", "Count-in", string.Empty, InText: true),
        new("typing-keyboard", "Play notes with the computer keyboard", string.Empty, InText: true),
        new("view-waveforms", "Show or hide the waveforms on the blocks", "Ctrl+Alt+W", InText: true),
        new("view-rack", "Show the channel rack", string.Empty, InText: true),
        new("export-wav", "Export the song as WAV", string.Empty, InText: true),
        new("export-mp3", "Export the song as MP3", string.Empty, InText: true),
        new("save-new-version", "Save a new version (song_2, song_3 ...)", string.Empty, InText: true),
        new("close-windows", "Close the loose windows", string.Empty, InText: true),
        new("new-song-template", "New song from template", string.Empty, InText: false),
        new("import-project", "Bring a song from another program (MIDI and audio)", string.Empty, InText: true),
        new("board-deselect", "Deselect the blocks", string.Empty, InText: false, InEditor: false, BoardOnly: true),
        new("roll-flam", "Piano roll: flam (a soft note just before each note)", string.Empty, InText: false, View: "roll"),
        new("roll-slide", "Piano roll: slide (the selected notes bend the note that sounds)", "Shift+S", InText: false, View: "roll"),
        new("roll-deselect", "Piano roll: deselect", string.Empty, InText: false, View: "roll"),
        new("arr-deselect", "Arrangement: deselect", string.Empty, InText: false, View: "arrangement"),
        new("pl-duplicate", "Playlist: duplicate the selection to the right", string.Empty, InText: false, View: "playlist"),
        new("pl-deselect", "Playlist: deselect", string.Empty, InText: false, View: "playlist"),
        new("pl-marker-add", "Playlist: new marker at the play position", "Alt+T", InText: false, View: "playlist"),
        new("pl-marker-previous", "Playlist: go to the marker before", "Alt+PageUp", InText: false, View: "playlist"),
        new("pl-marker-next", "Playlist: go to the next marker", "Alt+PageDown", InText: false, View: "playlist"),
        new("pl-select-all", "Playlist: choose every clip on the tracks", "Ctrl+A", InText: false, View: "playlist"),
        new("pl-view-selection", "Playlist: zoom to the chosen clips on the tracks", "Shift+5", InText: false, View: "playlist"),
        new("pl-tool-draw", "Playlist: draw clips", string.Empty, InText: false, View: "playlist"),
        new("pl-tool-select", "Playlist: select and move clips", string.Empty, InText: false, View: "playlist"),
        new("pl-tool-cut", "Playlist: cut clips", string.Empty, InText: false, View: "playlist"),
        new("pl-tool-erase", "Playlist: erase clips", string.Empty, InText: false, View: "playlist"),
        new("pl-tool-mute", "Playlist: mute with a click", string.Empty, InText: false, View: "playlist"),
        new("rack-duplicate", "Channel rack: duplicate the pattern of the chosen channel", string.Empty, InText: false, View: "rack"),
        new("rack-deselect", "Channel rack: deselect", string.Empty, InText: false, View: "rack"),
        new("rack-clone", "Channel rack: duplicate the chosen row", "Alt+C", InText: false, View: "rack"),
        new("rack-hear", "Channel rack: play the sound of the chosen row", "Ctrl+Enter", InText: false, View: "rack"),
        new("rack-up", "Channel rack: move the chosen row up", "Alt+Up", InText: false, View: "rack"),
        new("rack-down", "Channel rack: move the chosen row down", "Alt+Down", InText: false, View: "rack"),
        new("rack-cut", "Channel rack: cut the steps of the chosen row", "Ctrl+X", InText: false, View: "rack"),
        new("rack-copy", "Channel rack: copy the steps of the chosen row", "Ctrl+C", InText: false, View: "rack"),
        new("rack-paste", "Channel rack: paste steps in the chosen row", "Ctrl+V", InText: false, View: "rack"),
        new("rack-left", "Channel rack: move the steps one to the left", "Ctrl+Shift+Left", InText: false, View: "rack"),
        new("rack-right", "Channel rack: move the steps one to the right", "Ctrl+Shift+Right", InText: false, View: "rack"),
    ];

    /// <summary>The key profile that is on now (set by the window from the settings); the default is Visual Studio.</summary>
    public static string ActiveProfile { get; set; } = ProfileVisualStudio;

    /// <summary>The Visual Studio profile (the table above is this profile).</summary>
    public const string ProfileVisualStudio = "visual-studio";

    /// <summary>The Nectar profile. The id is the one people have in their settings since before the profile had this name, so it stays.</summary>
    public const string ProfileFlStudio = "fl-studio";

    /// <summary>Gets the profiles with the name people read.</summary>
    public static IReadOnlyList<(string Id, string Title)> Profiles { get; } =
    [
        (ProfileVisualStudio, "Visual Studio (F5 builds and plays, F10 and F11 step)"),
        (ProfileFlStudio, "Nectar"),
    ];

    // the keys of the Nectar profile where they differ from the table above; every other command keeps the keys of the table. Ctrl+B duplicates and Ctrl+D deselects in the view
    // that has the focus; Space plays, so Build and play has Ctrl+Shift+Enter (Ctrl+Shift+B is
    // Build alone, as in the other profile; it also goes on with a waiting Debug build). No new key is an F-key with Alt: Alt+F4 is next to it. spec-tests/workflow/commands.json has the shared ones.
    private static readonly Dictionary<string, string> NectarKeys = new(StringComparer.Ordinal)
    {
        ["build-play"] = "Ctrl+Shift+Enter",
        ["build-play-alt"] = string.Empty,
        ["build"] = string.Empty,
        ["debug-build"] = "Ctrl+Shift+F5",
        ["debug-breakpoint"] = "Ctrl+F9",
        ["debug-step-over"] = "Ctrl+F10",
        ["debug-step-into"] = "Ctrl+F11",
        ["view-playlist"] = "F5",
        ["view-rack"] = "F6",
        ["view-roll"] = "F7",
        ["view-toolbox"] = "F8",
        ["new-pattern"] = "F4",
        ["view-properties"] = "Shift+F8",
        ["view-mixer"] = "F9",
        ["settings"] = "F10",
        ["pattern-song"] = "L",
        ["play-mode"] = "Shift+L",
        ["record"] = "R",
        ["metronome"] = "Ctrl+M",
        ["count-in"] = "Ctrl+P",
        ["file-switcher"] = "Ctrl+O",
        ["typing-keyboard"] = "Ctrl+T",
        ["file-switcher-alt"] = string.Empty,
        ["save-new-version"] = "Ctrl+N",
        ["new-song"] = string.Empty,
        ["close-windows"] = "F12",
        ["go-definition"] = "Ctrl+F12",
        ["export-audio"] = string.Empty,
        ["export-wav"] = "Ctrl+R",
        ["export-mp3"] = "Ctrl+Shift+R",
        ["board-duplicate"] = "Ctrl+B",
        ["board-deselect"] = "Ctrl+D",
        ["roll-duplicate"] = "Ctrl+B",
        ["roll-deselect"] = "Ctrl+D",
        ["roll-flam"] = "Alt+F",
        ["arr-copy"] = "Ctrl+B",
        ["arr-deselect"] = "Ctrl+D",
        ["pl-tool-draw"] = "P",
        ["pl-tool-select"] = "E",
        ["pl-tool-cut"] = "C",
        ["pl-tool-erase"] = "D",
        ["pl-tool-mute"] = "T",
        ["pl-duplicate"] = "Ctrl+B",
        ["pl-deselect"] = "Ctrl+D",
        ["rack-duplicate"] = "Ctrl+B",
        ["rack-deselect"] = "Ctrl+D",
    };

    /// <summary>Gives the name of a profile that is known, else the default one.</summary>
    /// <param name="profile">The text from the settings.</param>
    /// <returns>The profile id.</returns>
    public static string KnownProfile(string? profile) => Profiles.Any(p => p.Id == profile) ? profile! : ProfileVisualStudio;

    /// <summary>Gives the keys a command has in a profile when the person changed nothing.</summary>
    /// <param name="profile">The profile (null: the active one).</param>
    /// <param name="id">The command.</param>
    /// <returns>The keys text, or empty.</returns>
    public static string DefaultFor(string? profile, string id) =>
        KnownProfile(profile ?? ActiveProfile) == ProfileFlStudio && NectarKeys.TryGetValue(id, out string? keys) ? keys : Find(id)?.DefaultKeys ?? string.Empty;

    /// <summary>Gets or sets what gives the person's own keys to a text that names one (the window sets it from the settings).</summary>
    public static Func<IReadOnlyDictionary<string, string>?> OwnKeys { get; set; } = () => null;

    /// <summary>Gives the keys of a command now for in a sentence, or null when it has none. Every text for a person that names a key asks here.</summary>
    /// <param name="id">The command.</param>
    /// <returns>The keys ("F5"), or null.</returns>
    public static string? Now(string id) => KeysOf(OwnKeys(), id) is { Length: > 0 } keys ? keys : null;

    /// <summary>Gives the keys of a command now behind a text: " (F5)", or nothing when it has none.</summary>
    /// <param name="id">The command.</param>
    /// <returns>The text.</returns>
    public static string Hint(string id) => Now(id) is { } keys ? " (" + keys + ")" : string.Empty;

    /// <summary>Gives the key that plays the song, as the texts of the transport name it: the one that builds and plays, or Space in the Nectar profile.</summary>
    /// <param name="own">The person's keys.</param>
    /// <param name="profile">The profile (null: the active one).</param>
    /// <returns>The key.</returns>
    public static PlayKey PlayKeyOf(IReadOnlyDictionary<string, string>? own, string? profile = null)
    {
        bool builds = KnownProfile(profile ?? ActiveProfile) != ProfileFlStudio;
        string keys = KeysOf(own, builds ? "build-play" : "play-pause", profile);
        return new PlayKey(keys.Length > 0 ? keys : null, builds);
    }

    /// <summary>The tip of File, New song: when it has no key and saving a new version has one (Ctrl+N in the Nectar keys), the tip says so, because that key makes a new song elsewhere.</summary>
    /// <param name="newSong">The keys of New song, or empty.</param>
    /// <param name="saveNewVersion">The keys of Save a new version, or empty.</param>
    /// <returns>The tip, or null for none.</returns>
    public static string? NewSongTip(string newSong, string saveNewVersion) => newSong is { Length: > 0 } || saveNewVersion is not { Length: > 0 } ? null
        : $"Starts a new song. {saveNewVersion} saves a new version of the song that is open.";

    /// <summary>The F5 rule: while a Debug build waits the key goes on with it, otherwise it builds and plays.</summary>
    /// <param name="debugging">Whether a Debug build waits or runs.</param>
    /// <returns>"debug-continue" or "build-play".</returns>
    public static string BuildPlayOrContinue(bool debugging) => debugging ? "debug-continue" : "build-play";

    /// <summary>Finds a command by its id.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The command, or null.</returns>
    public static StudioCommand? Find(string id) => Commands.FirstOrDefault(c => c.Id == id);

    /// <summary>Gives the keys a command has now: the person's own when set (an empty text means "no keys"), else the default.</summary>
    /// <param name="own">The person's keys by command id.</param>
    /// <param name="id">The command.</param>
    /// <returns>The keys text, or empty.</returns>
    public static string KeysOf(IReadOnlyDictionary<string, string>? own, string id, string? profile = null) =>
        own is not null && own.TryGetValue(id, out string? keys) ? keys : DefaultFor(profile, id);

    /// <summary>Finds the command a key starts, given the person's keys.</summary>
    /// <param name="own">The person's keys.</param>
    /// <param name="chord">The key that was pressed.</param>
    /// <returns>The command, or null.</returns>
    public static StudioCommand? CommandFor(IReadOnlyDictionary<string, string>? own, KeyChord chord, string? profile = null) =>
        Commands.FirstOrDefault(c => c.View is null && TryParse(KeysOf(own, c.Id, profile), out KeyChord k) && k == chord);

    /// <summary>Finds the command of one view a key starts (the view asks when it has the focus).</summary>
    /// <param name="own">The person's keys.</param>
    /// <param name="view">The view ("roll").</param>
    /// <param name="chord">The key that was pressed.</param>
    /// <returns>The command, or null.</returns>
    public static StudioCommand? ViewCommandFor(IReadOnlyDictionary<string, string>? own, string view, KeyChord chord) =>
        Commands.FirstOrDefault(c => c.View == view && TryParse(KeysOf(own, c.Id), out KeyChord k) && k == chord);

    /// <summary>Lists the commands that share keys with another, as pairs (each pair once).</summary>
    /// <param name="own">The person's keys.</param>
    /// <returns>The pairs.</returns>
    public static IReadOnlyList<(StudioCommand First, StudioCommand Second, string Keys)> Conflicts(IReadOnlyDictionary<string, string>? own, string? profile = null)
    {
        List<(StudioCommand, StudioCommand, string)> found = [];
        List<(StudioCommand Command, KeyChord Chord)> bound = [];
        foreach (StudioCommand command in Commands)
        {
            if (!TryParse(KeysOf(own, command.Id, profile), out KeyChord chord)) continue;
            // keys of two different views do not clash (each view runs its own when it has the focus); a key of the window clashes with every view
            foreach ((StudioCommand other, KeyChord otherChord) in bound)
            {
                if (otherChord == chord && (Scope(other) is null || Scope(command) is null || Scope(other) == Scope(command))) found.Add((other, command, chord.ToString()));
            }
            bound.Add((command, chord));
        }

        return found;
    }

    // where the keys of a command work: one view (the roll), the board, the code editor, or the whole window (null); keys of two different places may be the same
    private static string? Scope(StudioCommand c) => c.View ?? (c.BoardOnly ? "board" : c.EditorOnly ? "editor" : null);

    /// <summary>Reads a key text ("Ctrl+Shift+S", "F5", "Ctrl+,", "Esc", "Space", "Ctrl+1"). Modifiers in any order and case; exactly one key that is not a modifier.</summary>
    /// <param name="text">The text.</param>
    /// <param name="chord">The chord.</param>
    /// <returns>True when it reads.</returns>
    public static bool TryParse(string? text, out KeyChord chord)
    {
        chord = default;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 40) return false;
        string trimmed = text.Trim();
        // "Ctrl++" names the plus key: split on '+' but keep a trailing "+" as the key
        List<string> parts = [.. trimmed.Split('+')];
        if (trimmed.EndsWith("++", StringComparison.Ordinal)) { parts.RemoveRange(parts.Count - 2, 2); parts.Add("+"); }
        ModifierKeys modifiers = ModifierKeys.None;
        Key? key = null;
        foreach (string raw in parts)
        {
            string part = raw.Trim();
            ModifierKeys? modifier = part.ToUpperInvariant() switch
            {
                "CTRL" or "CONTROL" => ModifierKeys.Control,
                "SHIFT" => ModifierKeys.Shift,
                "ALT" => ModifierKeys.Alt,
                "WIN" or "WINDOWS" => ModifierKeys.Windows,
                _ => null,
            };
            if (modifier is { } m)
            {
                if (key is not null || modifiers.HasFlag(m)) return false;   // a modifier after the key, or twice
                modifiers |= m;
                continue;
            }

            if (key is not null || ReadKey(part) is not { } k) return false;
            key = k;
        }

        if (key is not { } found || IsModifierKey(found)) return false;
        chord = new KeyChord(found, modifiers);
        return true;
    }

    /// <summary>Makes the chord of a key press (the system key of an Alt combination is read as the key), or null for a modifier on its own.</summary>
    /// <param name="key">The key of the event.</param>
    /// <param name="systemKey">The system key of the event.</param>
    /// <param name="modifiers">The modifiers that are down.</param>
    /// <returns>The chord, or null.</returns>
    public static KeyChord? FromPress(Key key, Key systemKey, ModifierKeys modifiers)
    {
        Key real = key == Key.System ? systemKey : key;
        return IsModifierKey(real) || real == Key.None ? null : new KeyChord(real, modifiers);
    }

    /// <summary>Gives the name of a key as people read it.</summary>
    /// <param name="key">The key.</param>
    /// <returns>The name.</returns>
    public static string KeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        Key.OemComma => ",",
        Key.OemPeriod => ".",
        Key.OemPlus => "+",
        Key.OemMinus => "-",
        Key.Escape => "Esc",
        Key.Delete => "Del",
        Key.Return => "Enter",
        Key.Next => "PageDown",
        Key.Prior => "PageUp",
        _ => key.ToString(),
    };

    private static Key? ReadKey(string part)
    {
        if (part.Length == 1 && part[0] is >= '0' and <= '9') return Key.D0 + (part[0] - '0');
        switch (part.ToUpperInvariant())
        {
            case ",": return Key.OemComma;
            case ".": return Key.OemPeriod;
            case "+": return Key.OemPlus;
            case "-": return Key.OemMinus;
            case "ESC": return Key.Escape;
            case "DEL": return Key.Delete;
            case "ENTER": return Key.Return;
            case "PAGEDOWN": return Key.Next;
            case "PAGEUP": return Key.Prior;
        }

        // a name of the Key enum ("F5", "A", "Space", "Home"); a number is not a name
        return part.Length > 0 && !char.IsDigit(part[0]) && Enum.TryParse(part, ignoreCase: true, out Key key) && Enum.IsDefined(key) && key != Key.None ? key : null;
    }

    private static bool IsModifierKey(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.System;
}
