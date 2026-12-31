namespace Ample.Serendipity;

/// <summary>Where a setting is listed and how it is found: its id, its category and other words people search for.</summary>
/// <param name="Id">The id; it never changes and is never used again for something else.</param>
/// <param name="Category">The category.</param>
/// <param name="Words">Other words for it.</param>
public sealed record SettingPlace(string Id, string Category, string Words = "");

/// <summary>The categories, and the place of every setting by its title. A setting without a row here does not start (<see cref="Placed"/>).</summary>
public static partial class SettingsCatalog
{
    /// <summary>The categories, in the order of the window.</summary>
    public const string General = "General and workflow", Look = "Appearance and layout", Audio = "Audio and playback", Midi = "MIDI and controllers", Editors = "Editors",
        Input = "Keyboard and mouse", Assistant = "Assistant and Koda", Storage = "Storage and history", Advanced = "Advanced";

    /// <summary>The two long lists of keys: a page of their own, not part of All.</summary>
    public const string Shortcuts = "Shortcuts", TrackerKeyList = "Shortcuts of the tracker";

    /// <summary>The setting with an id. A title and a category are words that change; the id never does.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The setting.</returns>
    public static SettingItem Of(string id) => Items.Single(i => i.Id == id);

    // a class of its own: it is there before the settings are made, in whatever order the files of this class are read
    private static class Table
    {
        internal static readonly string[] Order = [General, Look, Audio, Midi, Editors, Input, Shortcuts, TrackerKeyList, Assistant, Storage, Advanced];

        internal static readonly Dictionary<string, SettingPlace> Places = new(StringComparer.Ordinal)
        {
            ["Workflow"] = new("workflow", General, "nectar style way of working"),
            ["Projects may choose the workflow"] = new("workflow.projects-choose", General),
            ["Font size"] = new("editor.font-size", Editors, "text zoom letter"),
            ["Word wrap"] = new("editor.word-wrap", Editors, "line break"),
            ["Note hints"] = new("editor.note-hints", Editors),
            ["Fold wide notes lines"] = new("editor.fold-wide-notes", Editors, "collapse"),
            ["Expand notes: ask above"] = new("editor.expand-ask-above", Editors),
            ["Indentation size"] = new("editor.indentation-size", Editors, "tab indent"),
            ["Tab key writes spaces"] = new("editor.tab-writes-spaces", Editors, "indent"),
            ["Hover details after"] = new("editor.hover-delay", Editors, "tooltip delay"),
            ["Theme"] = new("look.theme", Look, "dark light colors colours skin"),
            ["Plugin windows in the Studio frame"] = new("look.plugin-windows", Look, "vst clap"),
            ["Icons in tabs"] = new("look.tab-icons", Look),
            ["User folder in paths"] = new("look.user-folder", Look, "account name privacy home ~ recent projects"),
            ["Own text for the user folder"] = new("look.user-folder-text", Look, "account name privacy home"),
            ["Header of song windows"] = new("look.floating-header", Look, "float title bar"),
            ["Always reopen the last project"] = new("start.reopen-last", General, "startup project chooser last song tabs"),
            ["Splash at start"] = new("start.splash", Look, "startup logo koda screen"),
            ["New songs open in"] = new("start.new-song-view", General, "startup"),
            ["Preview tab on a single click"] = new("look.preview-tab", Look),
            ["Mouse in the editors"] = new("input.mouse", Input, "drag scroll"),
            ["Quantize strength"] = new("roll.quantize-strength", Editors, "grid timing"),
            ["Output device"] = new("audio.output-device", Audio, "sound card speakers headphones soundcard"),
            ["Headphone cue device"] = new("audio.cue-device", Audio, "sound card dj"),
            ["Live buffers"] = new("audio.live-buffers", Audio, "latency delay"),
            ["Live buffer size"] = new("audio.live-buffer-size", Audio, "latency delay"),
            ["Effects while playing"] = new("audio.live-effects", Audio),
            ["Plugin delay on the keys"] = new("audio.plugin-delay", Audio, "latency vst clap keyboard"),
            ["Plugins on the keys, new projects"] = new("midi.plugins-on-keys", Midi, "vst clap keyboard"),
            ["Key pressure"] = new("midi.key-pressure", Midi, "aftertouch"),
            ["Pad pressure"] = new("midi.pad-pressure", Midi, "aftertouch"),
            ["Start in"] = new("audio.start-mode", Audio, "build fuse pulse play mode"),
            ["Click level (dB)"] = new("audio.click-level", Audio, "metronome volume"),
            ["Background build threads"] = new("build.threads", Advanced, "cpu cores processor"),
            ["Pulse start buffer (ms)"] = new("audio.start-buffer", Audio, "latency stutter"),
            ["Background build memory (MB)"] = new("build.memory", Advanced, "ram"),
            ["Board zoom out to (%)"] = new("board.zoom-out", Look),
            ["Board zoom in to (%)"] = new("board.zoom-in", Look),
            ["Minimap on the board"] = new("board.minimap", Look, "map"),
            ["Waveforms on blocks"] = new("board.waveforms", Look),
            ["Play lights"] = new("board.play-lights", Look),
            ["Waveforms on clips"] = new("look.clip-waveforms", Look),
            ["Playlist tab"] = new("look.playlist-tab", Look),
            ["Waveform in the player"] = new("look.player-waveform", Look),
            ["Player shows the selected block"] = new("look.player-follows-block", Look),
            ["Show labels"] = new("look.labels", Look, "button names text"),
            ["Position format"] = new("look.position-format", Look, "time bars"),
            ["When the PC is too slow"] = new("audio.too-slow", Audio, "cpu overload stutter crackle"),
            ["Live rebuild"] = new("audio.live-rebuild", Audio),
            ["Maximum look-ahead (ms)"] = new("fuse.look-ahead", Audio, "latency delay"),
            ["Maximum look-ahead of a song (ms)"] = new("fuse.song-look-ahead", Audio, "latency delay"),
            ["LIVE and TAKE badges"] = new("fuse.badges", Audio),
            ["Write the Fuse log"] = new("fuse.log", Advanced, "diagnostics"),
            ["Approximations"] = new("fuse.approximations", Audio),
            ["Blocks that are never approximated"] = new("fuse.exact-blocks", Audio),
            ["Assistant asks"] = new("assistant.mode", Assistant, "permission approval"),
            ["Show Koda"] = new("assistant.koda", Assistant, "pet helper"),
            ["Changes"] = new("assistant.changes", Assistant, "live"),
            ["Model"] = new("assistant.model", Assistant, "codex"),
            ["Reasoning effort"] = new("assistant.effort", Assistant, "thinking"),
            ["Codex sign-in"] = new("assistant.codex-sign-in", Assistant, "login account"),
            ["More than one Codex task"] = new("assistant.sessions", Assistant, "parallel"),
            ["Tools of my own Codex"] = new("assistant.codex-own-tools", Assistant, "mcp"),
            ["Which assistant"] = new("assistant.provider", Assistant, "claude codex ai"),
            ["Claude's model"] = new("assistant.claude-model", Assistant),
            ["Claude's mode"] = new("assistant.claude-mode", Assistant, "permission"),
            ["Claude without a sandbox"] = new("assistant.claude-accepted", Assistant, "permission security"),
            ["Claude uses your Chrome"] = new("assistant.claude-browser", Assistant, "permission web"),
            ["Writing outside its copy"] = new("assistant.outside", Assistant, "permission files"),
            ["Koda's sign-in"] = new("assistant.koda-sign-in", Assistant, "login account"),
            ["What Redux keeps"] = new("redux.level", Storage, "history undo"),
            ["Pause that ends typing"] = new("redux.typing-pause", Storage, "history undo autosave"),
            ["Loop"] = new("audio.loop", Audio, "repeat"),
            ["Tracker keys"] = new("tracker.scheme", Editors, "openmpt keyboard"),
            ["Hear typed notes"] = new("tracker.hear", Editors),
            ["Keep the timing of played notes"] = new("tracker.keep-timing", Editors, "record"),
            ["Record note-off"] = new("tracker.record-off", Editors),
            ["Go on in the next pattern"] = new("tracker.wrap-orders", Editors),
            ["Channels of a chord"] = new("tracker.chord-channels", Editors),
            ["Pattern text size"] = new("tracker.font-size", Editors),
            ["Key profile"] = new("input.key-profile", Input, "hotkey keyboard shortcut"),
            ["Reset all keys"] = new("input.reset-keys", Input, "hotkey keyboard shortcut default"),
            ["Snap of the piano roll"] = new("roll.snap", Editors, "grid"),
            ["Plugin support"] = new("plugins.support", Advanced, "vst clap"),
            ["Plugin folders"] = new("plugins.folders", Advanced, "vst clap scan"),
            ["Plugins started twice"] = new("plugins.spares", Advanced, "vst clap memory spare copy latency"),
        };
    }

    /// <summary>Whether a category has a page of its own and is left out of All.</summary>
    /// <param name="category">The category.</param>
    /// <returns>True for the lists of keys.</returns>
    public static bool IsKeyList(string category) => category is Shortcuts or TrackerKeyList;

    /// <summary>Finds a setting by its id.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The setting, or null.</returns>
    public static SettingItem? Find(string id) => Items.FirstOrDefault(i => i.Id == id);

    // gives a setting its place: a list of keys and a behaviour of the workflow by their own id, the others by the table
    private static SettingItem Placed(SettingItem item)
    {
        SettingPlace place = item.CommandId is { } command ? new("keys." + command, Shortcuts, "hotkey key")
            : item.TrackerKey is { } row ? new("tracker-keys." + row, TrackerKeyList, "hotkey shortcut")
            : item.Category == WorkflowCategory && item.Behaviour is { } key ? new("workflow." + key, General)
            : Table.Places.GetValueOrDefault(item.Title) ?? throw new InvalidOperationException("The setting " + item.Title + " has no row in SettingsCatalog.Table.cs.");
        return item with { Id = place.Id, Category = place.Category, Words = place.Words };
    }
}
