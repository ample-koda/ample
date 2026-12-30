namespace Ample.Serendipity;

/// <summary>The words of one behaviour in the settings.</summary>
/// <param name="Key">The behaviour (<see cref="Workflow.Behaviours"/>).</param>
/// <param name="Title">What it is about.</param>
/// <param name="Values">The values with the name people read.</param>
/// <param name="WebOnly">Whether only the web Studio has it, so this Studio does not offer it.</param>
public sealed record BehaviourText(string Key, string Title, IReadOnlyList<(string Value, string Label)> Values, bool WebOnly = false);

/// <summary>
/// The words of the behaviours and of the two workflows, the same as in the web Studio (web/lib/workflow-texts.mjs); spec-tests/workflow/texts.json holds both.
/// A behaviour without a row here is not offered as a setting.
/// </summary>
public static class WorkflowTexts
{
    /// <summary>What stands under the question of the first start.</summary>
    public const string Note = "This changes the layout, the keys and the mouse. Your song stays the same. You can switch later in the settings.";

    /// <summary>What stands under the same choice in the settings.</summary>
    public const string SettingsNote =
        "This changes the layout, the keys, the mouse and the settings below. Your song stays the same, and so does everything you changed yourself.";

    /// <summary>Gets the words of every behaviour, in the order the settings show them.</summary>
    public static IReadOnlyList<BehaviourText> Behaviours { get; } =
    [
        new("keys.profile", "Key set", [("ample", "AMPLE"), ("nectar", "Nectar")]),
        new("mouse.scheme", "Mouse in the editors",
            [("ample", "AMPLE: drag to select or to move the view"), ("nectar", "Nectar: click to draw, right-click to delete")]),
        new("layout", "Layout of a song", [("ample", "One view at a time"), ("nectar", "All parts in one view")]),
        new("block.open", "A double click on a block", [("source", "Shows its lines in the source"), ("editor", "Opens its editor")]),
        new("song.new", "New song",
            [("form", "Asks for a name and a template first"), ("at-once", "Opens at once and asks for a name when you save")]),
        new("song.template", "A new song starts from", [("loop", "Basic loop"), ("beat", "Beat")]),
        new("rack.open", "Channel rack in a song without a beat", [("ask", "Asks before it makes one"), ("make", "Makes one")]),
        new("clip.place", "A copy of a clip", [("continue", "Plays the notes that come next"), ("repeat", "Plays the same notes again")]),
        new("sound.connect", "Connect new sounds to the mixer",
            [("on", "Every new sound"), ("files", "Only sound files you drop on the board (web)"), ("off", "Nothing")]),
        new("sound.play", "Play on click",
            [("on", "On"), ("off", "Off"), ("window", "Open the preview window")]),
        new("mixer.mute-right", "Right click on M in the mixer",
            [("menu", "Opens the menu of the channel"), ("solo", "Plays only that channel")]),
        new("playlist.view", "The Playlist opens with", [("lines", "A line for each sound"), ("tracks", "Free tracks")]),
        new("transport.modes", "Choices beside Play", [("engines", "Build, Fuse and Pulse"), ("pattern-song", "Pattern and song")]),
        new("transport.start", "Play starts with",
            [("last", "The mode that was used last"), ("build", "Build"), ("fuse", "Fuse"), ("pulse", "Pulse")]),
        new("notes.names", "Name of middle C", [("c4", "C4"), ("c5", "C5")]),
        new("panels.swipe", "Swipe for panels", [("on", "On"), ("off", "Off")], WebOnly: true),
        new("keys.typing", "Play notes with the computer keyboard", [("off", "Off"), ("on", "On")], WebOnly: true),
        new("take.connect", "Keep writes a take", [("auto", "With its sound"), ("ask", "After a question"), ("off", "As a clip only")]),
        new("typing.layout", "Computer keyboard as a piano", [("one-row", "One row of keys"), ("two-rows", "Two rows of keys, two octaves")]),
        new("roll.ghosts", "Notes of the other clips in the piano roll", [("off", "Hidden"), ("on", "Shown in grey")]),
        new("roll.scale", "Notes of the scale in the piano roll", [("off", "Not marked"), ("on", "Marked")]),
        new("roll.letters", "S and K in the piano roll without chosen notes", [("all", "Change every note of the clip"), ("selection", "Change nothing; choose notes first")], WebOnly: true),
        new("roll.gestures", "Drawing and wiping in the piano roll",
            [("plain", "Click to draw one step, right-click to delete a note"), ("full", "Click to draw the last length, drag with the right button to delete")]),
        new("knob.wheel", "The mouse wheel turns a knob", [("focus", "After a click on it"), ("hover", "When the pointer is on it")]),
        new("remix.start", "Remix opens with", [("code", "The code"), ("rack", "The channel rack")], WebOnly: true),
    ];

    /// <summary>Gives the line that says what a workflow is.</summary>
    /// <param name="workflow">The workflow.</param>
    /// <returns>The line.</returns>
    public static string Line(string workflow) => Workflow.Known(workflow) == Workflow.Nectar
        ? "Make music with a channel rack, a playlist and a mixer."
        : "Make music with blocks and code.";

    /// <summary>Gives the title of a workflow.</summary>
    /// <param name="workflow">The workflow.</param>
    /// <returns>AMPLE or Nectar.</returns>
    public static string Title(string workflow) => Workflow.Known(workflow) == Workflow.Nectar ? "Nectar" : "AMPLE";
}
