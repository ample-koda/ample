using Ample.Audio.IO;

namespace Ample.Serendipity;

/// <summary>The editor settings the person can change.</summary>
public sealed class EditorSettings
{
    /// <summary>The smallest and largest font size.</summary>
    public const double MinFontSize = 8, MaxFontSize = 40;

    /// <summary>Gets or sets the font size of the editors (points).</summary>
    public double FontSize { get; set; } = 13;

    /// <summary>Gets or sets whether long lines wrap.</summary>
    public bool WordWrap { get; set; }

    /// <summary>The smallest and largest number of spaces of one indentation step.</summary>
    public const int MinIndent = 1, MaxIndent = 8;

    /// <summary>Gets or sets how many spaces one indentation step (and a tab) is wide.</summary>
    public int IndentSize { get; set; } = 2;

    /// <summary>Gets or sets whether pressing Tab writes spaces instead of a tab character.</summary>
    public bool TabsToSpaces { get; set; } = true;

    /// <summary>The seconds after which the hover of a value grows into its details, by default (the web and Remix use the same key, hoverDetailsDelay).</summary>
    public const double DefaultHoverDetailsDelay = 0.6, MaxHoverDetailsDelay = 5;

    /// <summary>Gets or sets the seconds after which the hover of a value grows into its details (0: at once).</summary>
    public double HoverDetailsDelay { get; set; } = DefaultHoverDetailsDelay;

    /// <summary>Gets or sets whether a hint follows every note of a notes line (A2 · 1 beat · v100); the text does not change.</summary>
    public bool NoteHints { get; set; } = true;

    /// <summary>Gets or sets whether a notes line wider than the editor is folded to its summary until it is unfolded.</summary>
    public bool FoldWideNotes { get; set; } = true;

    /// <summary>The most notes the ask limit can be set to.</summary>
    public const int MaxExpandAskAbove = 100_000;

    /// <summary>Gets or sets how many notes Expand notes writes without asking first.</summary>
    public int ExpandAskAbove { get; set; } = Ample.Language.NoteLines.AskAbove;

    /// <summary>Holds the values inside their limits (a value from a file may be anything).</summary>
    public void Normalize()
    {
        FontSize = double.IsFinite(FontSize) ? Math.Clamp(FontSize, MinFontSize, MaxFontSize) : 13;
        ExpandAskAbove = Math.Clamp(ExpandAskAbove, 0, MaxExpandAskAbove);
        IndentSize = Math.Clamp(IndentSize, MinIndent, MaxIndent);
        HoverDetailsDelay = double.IsFinite(HoverDetailsDelay) ? Math.Clamp(HoverDetailsDelay, 0, MaxHoverDetailsDelay) : DefaultHoverDetailsDelay;
    }
}

/// <summary>The appearance settings the person can change.</summary>
public sealed class AppearanceSettings
{
    /// <summary>Gets or sets the colour theme (<see cref="StudioTheme.Neon"/>, <see cref="StudioTheme.Dark"/> or <see cref="StudioTheme.Metal"/>); it applies at the next start.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("Look")]
    public string Theme { get; set; } = StudioTheme.Metal;

    /// <summary>
    /// Gets or sets the theme as a Studio from before AMPLE Metal wrote it; null after it is read. That Studio always wrote its default, AMPLE Neon, so a file cannot say whether a
    /// person chose it: Neon becomes the default of now, once, and AMPLE Dark, which was chosen, stays.
    /// </summary>
    [System.Text.Json.Serialization.JsonPropertyName("Theme")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? OldTheme { get; set; }

    /// <summary>Gets or sets whether the window of a plugin of another maker sits in a frame drawn by the Studio (false: the plugin's own window with a Windows title bar).</summary>
    public bool PluginWindowsInStudio { get; set; } = true;

    /// <summary>Gets or sets whether the tabs of the open files show an icon for the kind of file.</summary>
    public bool TabIcons { get; set; } = true;

    /// <summary>The lowest a zoom limit of the board can be set to (1 %).</summary>
    public const int MinBoardZoomPercent = 1;

    /// <summary>The highest a zoom limit of the board can be set to (200 %).</summary>
    public const int MaxBoardZoomPercent = 200;

    /// <summary>Gets or sets how far the board zooms out, in percent (20 by default: a smaller board draws many more cards, which costs time).</summary>
    public int BoardZoomOutPercent { get; set; } = 20;

    /// <summary>Gets or sets how far the board zooms in, in percent.</summary>
    public int BoardZoomInPercent { get; set; } = 200;

    /// <summary>The zoom limits of the board as factors, within 1 % to 200 % and the smallest never above the largest.</summary>
    /// <returns>The limits.</returns>
    public (double Min, double Max) BoardZoomLimits()
    {
        int low = Math.Clamp(BoardZoomOutPercent, MinBoardZoomPercent, MaxBoardZoomPercent), high = Math.Clamp(BoardZoomInPercent, MinBoardZoomPercent, MaxBoardZoomPercent);
        return (Math.Min(low, high) / 100.0, Math.Max(low, high) / 100.0);
    }

    /// <summary>Gets or sets whether the board shows its minimap (lower right, above the zoom bar; the Map button switches it too).</summary>
    public bool BoardMiniMap { get; set; } = true;

    /// <summary>Gets or sets whether the blocks on the board show the waveform of their sound after a build.</summary>
    public bool BlockWaveforms { get; set; } = true;

    /// <summary>Gets or sets whether the clips in the arrangement show the waveform of their sound after a build.</summary>
    public bool ClipWaveforms { get; set; } = true;

    /// <summary>Gets or sets whether a song shows the Playlist view as a tab (plan L1); off hides the tab and the view works nothing out.</summary>
    public bool PlaylistTab { get; set; } = true;

    /// <summary>Gets or sets whether the play lights are on: while the song plays, the blocks that sound glow on the board (the Lights button).</summary>
    public bool PlayLights { get; set; } = true;

    /// <summary>Gets or sets whether the player strip with the waveform of the whole song is shown under the transport bar.</summary>
    public bool PlayerWaveform { get; set; }

    /// <summary>Gets or sets whether the player strip shows the sound of the block that is selected on the board (and the whole song when none is).</summary>
    public bool PlayerFollowsSelection { get; set; } = true;

    /// <summary>Gets or sets whether Play, Stop and Rec of the transport bar show their names (off: every button of the bar is an icon).</summary>
    public bool ShowLabels { get; set; }

    private string floatingHeader = FloatingHeaders.Compact;

    /// <summary>Gets or sets the header of a song in a window of its own (<see cref="FloatingHeaders"/>), one choice for all of them.</summary>
    public string FloatingHeader
    {
        get => floatingHeader;
        set => floatingHeader = FloatingHeaders.Known(value);
    }

    private string? positionFormat, positionFromOld;

    /// <summary>Gets or sets how the position display of the transport counts: <see cref="PositionFormats.Time"/> (0:12.345, the default),
    /// <see cref="PositionFormats.Bars"/> (7:1) or <see cref="PositionFormats.Steps"/> (7:1:3).</summary>
    public string PositionFormat
    {
        get => PositionFormats.Known(positionFormat ?? positionFromOld);
        set => positionFormat = PositionFormats.Known(value);
    }

    /// <summary>Reads the switch of before (true: bar:beat) from an old settings file; never written. A written format wins.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? PositionInBars
    {
        get => null;
        set => positionFromOld = value == true ? PositionFormats.Bars : null;
    }
}

/// <summary>The mouse and keyboard control settings the person can change.</summary>
public sealed class ControlSettings
{
    /// <summary>The name of the control scheme of the Studio.</summary>
    public const string StudioScheme = "studio";

    /// <summary>The name of the control scheme of the web Studio.</summary>
    public const string WebScheme = "web";

    /// <summary>The name of the control scheme of Nectar: click to draw, right-click to delete.</summary>
    public const string NectarScheme = "nectar";

    /// <summary>Gets or sets the scheme of the mouse in the editors: <see cref="StudioScheme"/>, <see cref="WebScheme"/> or <see cref="NectarScheme"/>.</summary>
    public string BoardScheme { get; set; } = StudioScheme;

    /// <summary>Gets whether the web scheme is chosen.</summary>
    public bool IsWeb => string.Equals(BoardScheme, WebScheme, StringComparison.Ordinal);

    /// <summary>Gets whether the Nectar scheme is chosen.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsNectar => string.Equals(BoardScheme, NectarScheme, StringComparison.Ordinal);

    /// <summary>Gets or sets how far a quantize in the piano roll moves a note towards the grid, in percent (10 to 100).</summary>
    public double QuantizeStrength { get; set; } = 100;

    /// <summary>Holds the values to known ones (a value from a file may be anything).</summary>
    public void Normalize()
    {
        BoardScheme = BoardScheme is WebScheme or NectarScheme ? BoardScheme : StudioScheme;
        QuantizeStrength = double.IsFinite(QuantizeStrength) ? Math.Clamp(QuantizeStrength, 10, 100) : 100;
    }
}

/// <summary>The playback settings the person can change.</summary>
public sealed class PlaybackSettings
{
    /// <summary>Gets or sets whether Live (rebuild while the song plays) is on; the Live button and this setting are one.</summary>
    public bool LiveRebuild { get; set; } = true;

    /// <summary>Gets or sets whether Loop is on; the Loop button and this setting are one.</summary>
    public bool LoopSong { get; set; }

    /// <summary>Gets or sets the id of the audio output device (empty: the default device of Windows).</summary>
    public string OutputDeviceId { get; set; } = AudioDevices.Default;

    /// <summary>Gets or sets the id of the headphone device of Perform (PF15; empty: no headphone cue). Never the master's device (<see cref="Playback.CueOutput.WhyNot"/>).</summary>
    public string CueDeviceId { get; set; } = string.Empty;

    /// <summary>Gets or sets the listening volume (0 to 2, 1 is the level of the song): how loud the Studio plays. The song and its master are not changed.</summary>
    public double ListenVolume { get; set; } = 1;

    /// <summary>Gets or sets the volume of the keys, the pads and Play take in dB, -36 to 12 (<see cref="MidiLive.StudioLevel.Keys"/>).</summary>
    public double KeysVolumeDb { get; set; }

    /// <summary>Gets or sets the buffers of the output while live playing is active (<see cref="Playback.LiveLatencyChoices"/>).</summary>
    public string LiveLatency { get; set; } = Playback.LiveLatencyChoices.Small;

    /// <summary>Gets or sets which effects of the song are heard while a block is played live (<see cref="MidiLive.LiveEffectChoices"/>).</summary>
    public string LiveEffects { get; set; } = MidiLive.LiveEffectChoices.Fast;

    /// <summary>Gets or sets the smallest buffer of live playing in milliseconds (<see cref="Playback.LiveLatencyChoices.Sizes"/>); 0 is the smallest the device takes.</summary>
    public int LiveBufferMs { get; set; }

    /// <summary>Gets or sets how far ahead a plugin on the keys runs (<see cref="MidiLive.PluginDelayChoices"/>).</summary>
    public string PluginDelay { get; set; } = MidiLive.PluginDelayChoices.Normal;

    /// <summary>The most a person can ask for in <see cref="SparePlugins"/>, and what it is when nothing is said.</summary>
    public const int MaxSparePlugins = 32, DefaultSparePlugins = 4;

    /// <summary>Gets or sets how many plugins of a song are started a second time when it plays in Quick or Dynamic, for the first edit; 0: none.</summary>
    public int SparePlugins { get; set; } = DefaultSparePlugins;

    /// <summary>Gets or sets how the keys play a plugin in a new project (<see cref="Ample.Storage.Projects.ProjectPluginKeys"/>); each project keeps its own choice.</summary>
    public string NewProjectPluginKeys { get; set; } = Ample.Storage.Projects.ProjectPluginKeys.Shared;

    /// <summary>Gets or sets whether the notice about a plugin that the keys and the song share was shown.</summary>
    public bool PluginShareTold { get; set; }

    /// <summary>Gets or sets the last round trip that was measured with a cable, or null.</summary>
    public Playback.LoopbackNote? LastLoopback { get; set; }

    /// <summary>Gets or sets what pressure on a key does while it is played live (a name of <see cref="Ample.Audio.Live.LivePressure"/>).</summary>
    public string KeysPressure { get; set; } = nameof(Ample.Audio.Live.LivePressure.Sound);

    /// <summary>Gets or sets what pressure on a pad does while it is played live.</summary>
    public string PadsPressure { get; set; } = nameof(Ample.Audio.Live.LivePressure.Volume);

    /// <summary>Reads a pressure choice; an unknown text is the default.</summary>
    /// <param name="text">The text.</param>
    /// <param name="fallback">The default.</param>
    /// <returns>The choice.</returns>
    public static Ample.Audio.Live.LivePressure PressureOf(string? text, Ample.Audio.Live.LivePressure fallback)
    {
        bool known = Enum.TryParse(text, ignoreCase: false, out Ample.Audio.Live.LivePressure mode) && Enum.IsDefined(mode);
        return known ? mode : fallback;
    }

    /// <summary>Gets or sets how many background builds of Pulse run at once; 0 is automatic (a quarter of the cores).</summary>
    public int BackgroundBuildThreads { get; set; }

    /// <summary>Gets or sets what a live part does when the PC cannot keep up with it (<see cref="SlowChoices"/>; stutter by default, owner 2026-12-17).</summary>
    public string WhenTooSlow { get; set; } = SlowChoices.Stutter;

    /// <summary>The default of <see cref="StartBufferMs"/>: one second (owner, 2026-12-17).</summary>
    public const int DefaultStartBufferMs = 1000;

    /// <summary>The most milliseconds the start buffer may be.</summary>
    public const int MaxStartBufferMs = 5000;

    /// <summary>
    /// Gets or sets how far ahead every heavy branch of a live Pulse tree renders, in milliseconds: Pulse starts after Play or a jump once that much is ready,
    /// and keeps that much in reserve while it plays, so a heavy song does not stutter. 200 is the old ring.
    /// </summary>
    public int StartBufferMs { get; set; } = DefaultStartBufferMs;

    /// <summary>Gives the depth of a background ring of the live tree for a start buffer (at least the old 200 ms ring).</summary>
    /// <param name="startBufferMs">The setting.</param>
    /// <returns>Milliseconds.</returns>
    public static int RingMs(int startBufferMs) => Math.Clamp(startBufferMs, 200, MaxStartBufferMs);

    /// <summary>The default for the memory the engine keeps for its scratch arrays between blocks, in MB.</summary>
    public const int DefaultBuildMemoryMb = 512;

    /// <summary>
    /// Gets or sets how many MB of scratch arrays the engine keeps for the next block (the "pool"); 0 turns the pool off.
    /// A build that needs more still runs and says so in the Build Log.
    /// </summary>
    public int BackgroundBuildMemoryMb { get; set; } = DefaultBuildMemoryMb;

    /// <summary>The most background build threads the setting allows (the cores of the machine).</summary>
    public static int MaxBackgroundThreads => Math.Max(1, Environment.ProcessorCount);

    /// <summary>Gives the number of background build threads to use: the setting, or a quarter of the cores when it is automatic.</summary>
    /// <returns>At least 1, at most the cores.</returns>
    public int EffectiveBackgroundThreads() => BackgroundBuildThreads <= 0 ? Math.Max(1, Environment.ProcessorCount / 4) : Math.Clamp(BackgroundBuildThreads, 1, MaxBackgroundThreads);

    /// <summary>
    /// Gets or sets which mode the Studio starts in: <c>last</c> (the one that was used last), <c>build</c>, <c>fuse</c> or <c>pulse</c>; empty while the person did not choose, then the
    /// workflow says it (<c>transport.start</c>).
    /// </summary>
    public string StartMode { get; set; } = string.Empty;

    /// <summary>Gets or sets the mode the person chose last (<c>build</c>, <c>fuse</c>, <c>pulse</c>), empty before the first choice. A demo or a picture never writes it.</summary>
    public string LastMode { get; set; } = string.Empty;

    /// <summary>The softest and the loudest click of the metronome, in dB.</summary>
    public const double MinClickDb = -40, MaxClickDb = 0;

    private double clickDb = -12;

    /// <summary>Gets or sets how loud the click of the metronome is, in dB; held inside its limits, whoever writes it.</summary>
    public double ClickDb
    {
        get => clickDb;
        set => clickDb = double.IsFinite(value) ? Math.Clamp(value, MinClickDb, MaxClickDb) : -12;
    }

    /// <summary>Holds the volume inside its limits (a value from a file may be anything).</summary>
    public void Normalize()
    {
        StartMode = PlayModeChoice.Known(StartMode, PlayModeChoice.Last);
        LastMode = PlayModeChoice.Known(LastMode);
        ListenVolume = double.IsFinite(ListenVolume) ? Math.Clamp(ListenVolume, 0, Playback.ListeningVolume.Most) : 1;
        KeysVolumeDb = double.IsFinite(KeysVolumeDb) ? Math.Clamp(KeysVolumeDb, MidiLive.StudioLevel.Keys.Lowest, MidiLive.StudioLevel.Keys.Highest) : 0;
        BackgroundBuildThreads = Math.Clamp(BackgroundBuildThreads, 0, MaxBackgroundThreads);
        WhenTooSlow = SlowChoices.Known(WhenTooSlow);
        LiveLatency = Playback.LiveLatencyChoices.Known(LiveLatency);
        LiveEffects = MidiLive.LiveEffectChoices.Known(LiveEffects);
        LiveBufferMs = Playback.LiveLatencyChoices.KnownSize(LiveBufferMs);
        PluginDelay = MidiLive.PluginDelayChoices.Known(PluginDelay);
        NewProjectPluginKeys = Ample.Storage.Projects.ProjectPluginKeys.Known(NewProjectPluginKeys);
        if (LastLoopback?.IsValid == false) LastLoopback = null;
        KeysPressure = PressureOf(KeysPressure, Ample.Audio.Live.LivePressure.Sound).ToString();
        PadsPressure = PressureOf(PadsPressure, Ample.Audio.Live.LivePressure.Volume).ToString();
        StartBufferMs = Math.Clamp(StartBufferMs, 0, MaxStartBufferMs);
        SparePlugins = Math.Clamp(SparePlugins, 0, MaxSparePlugins);
        BackgroundBuildMemoryMb = Math.Clamp(BackgroundBuildMemoryMb, 0, 16_384);
    }
}

/// <summary>How much AMPLE Redux keeps (plan/native-studio-redux.md, R-05).</summary>
public sealed class ReduxSettings
{
    /// <summary>The shortest pause after typing that ends a group, in seconds.</summary>
    public const double MinTypingPause = 0.5;

    /// <summary>The longest pause after typing that ends a group, in seconds.</summary>
    public const double MaxTypingPause = 30;

    /// <summary>Gets or sets the level: Moments, Steps (the default) or Everything.</summary>
    public string Level { get; set; } = nameof(ReduxLevel.Steps);

    /// <summary>Gets or sets the pause after typing that ends a typing group and writes the recovery draft, in seconds.</summary>
    public double TypingPauseSeconds { get; set; } = 2;

    /// <summary>Gets the level as a value (an unknown text is Steps).</summary>
    public ReduxLevel ParsedLevel => Enum.TryParse(Level, ignoreCase: false, out ReduxLevel level) && Enum.IsDefined(level) ? level : ReduxLevel.Steps;

    /// <summary>Holds the values to known ones (a value from a file may be anything).</summary>
    public void Normalize()
    {
        Level = ParsedLevel.ToString();
        TypingPauseSeconds = double.IsFinite(TypingPauseSeconds) ? Math.Clamp(TypingPauseSeconds, MinTypingPause, MaxTypingPause) : 2;
    }
}

/// <summary>The person's own shortcut keys, by command id (plan task L). A command that is not listed has its default keys; an empty text means no keys.</summary>
public sealed class ShortcutSettings
{
    /// <summary>Gets or sets the key profile ("visual-studio" or "fl-studio"); the person's own keys win over it.</summary>
    public string Profile { get; set; } = KeyMap.ProfileVisualStudio;

    /// <summary>Gets or sets the keys by command id.</summary>
    public Dictionary<string, string> Keys { get; set; } = [];

    /// <summary>Sets the keys of a command, unless another command of the same place has them already.</summary>
    /// <param name="id">The command.</param>
    /// <param name="keys">The keys text; empty for no keys.</param>
    /// <param name="profile">The profile that holds now, or null for that of the person (a project can prefer another one).</param>
    /// <returns>The command that has the keys already (nothing was changed), or null when the keys were set.</returns>
    public StudioCommand? TrySet(string id, string keys, string? profile = null)
    {
        string holding = KeyMap.KnownProfile(profile ?? Profile);
        Dictionary<string, string> before = new(Keys, StringComparer.Ordinal);
        Keys[id] = keys;
        Normalize();
        if (KeyMap.TryParse(KeyMap.KeysOf(Keys, id, holding), out KeyChord chord))
        {
            foreach ((StudioCommand first, StudioCommand second, string text) in KeyMap.Conflicts(Keys, holding))
            {
                if ((first.Id == id || second.Id == id) && text == chord.ToString())
                {
                    Keys = before;
                    return first.Id == id ? second : first;
                }
            }
        }

        if (Keys.TryGetValue(id, out string? set) && set == KeyMap.DefaultFor(holding, id)) Keys.Remove(id);   // the keys of the profile need no line

        return null;
    }

    /// <summary>Gives back the keys of the profile for every command.</summary>
    public void ResetAll() => Keys = [];

    /// <summary>Keeps only known commands with keys that read (or an empty text), written the one way the map writes them.</summary>
    public void Normalize()
    {
        Profile = KeyMap.KnownProfile(Profile);
        Dictionary<string, string> clean = [];
        foreach ((string id, string keys) in Keys ?? [])
        {
            if (id is null || KeyMap.Find(id) is not { } command) continue;
            if (string.IsNullOrWhiteSpace(keys)) clean[command.Id] = string.Empty;
            else if (KeyMap.TryParse(keys, out KeyChord chord)) clean[command.Id] = chord.ToString();
        }

        // what every profile has needs no line; what only one profile has stays the person's own, so it is still there after another profile was tried
        foreach (string id in clean.Where(p => KeyMap.Profiles.All(k => p.Value == KeyMap.DefaultFor(k.Id, p.Key))).Select(p => p.Key).ToList()) clean.Remove(id);
        Keys = clean;
    }
}

/// <summary>What kind of control a setting needs.</summary>
public enum SettingKind
{
    /// <summary>On or off.</summary>
    Toggle,

    /// <summary>A number between two limits.</summary>
    Number,

    /// <summary>One of a list of choices (the list is read when the window opens).</summary>
    Choice,

    /// <summary>The keys of a command: pressed to set, Backspace for none, Reset for the default.</summary>
    Shortcut,

    /// <summary>A line of text (taken when the field loses the focus or on Enter).</summary>
    Text,

    /// <summary>A button: pressing it calls Set (with true).</summary>
    Action,

    /// <summary>The scan folders of the plugins: ticks for the folders this computer offers and the chosen ones, and a folder picker. The window reads and writes the machine file itself.</summary>
    Folders,
}

/// <summary>One setting of the settings window: where it is listed, how it reads and how it is read and written.</summary>
/// <param name="Category">The category in the list on the left.</param>
/// <param name="Title">The short name.</param>
/// <param name="Description">One sentence about what it does.</param>
/// <param name="Kind">The kind of control.</param>
/// <param name="Min">The lowest number (numbers only).</param>
/// <param name="Max">The highest number (numbers only).</param>
/// <param name="Get">Reads the value (a bool or a double).</param>
/// <param name="Set">Writes the value (a bool or a double); the settings hold it inside their limits.</param>
public sealed record SettingItem(string Category, string Title, string Description, SettingKind Kind, double Min, double Max, Func<StudioSettings, object> Get, Action<StudioSettings, object> Set)
{
    /// <summary>Gets what writes the value. A number is held between <see cref="Min"/> and <see cref="Max"/> here, for every setting, and one that is no number changes nothing.</summary>
    public Action<StudioSettings, object> Set { get; init; } = Kind != SettingKind.Number ? Set : (settings, value) =>
    {
        double number = Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
        if (!double.IsNaN(number)) Set(settings, Math.Clamp(number, Min, Max));
    };

    /// <summary>Gets the choices of a <see cref="SettingKind.Choice"/> setting (value and label), read when the window opens; null for the other kinds.</summary>
    public Func<IReadOnlyList<(string Value, string Label)>>? Choices { get; init; }

    /// <summary>Gets why the last <see cref="Set"/> of a <see cref="SettingKind.Choice"/> setting was not kept, or null; null when the setting has nothing to say.</summary>
    public Func<string?>? Problem { get; init; }

    /// <summary>Gets the id of the setting: it never changes, whatever the title and the category become.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Gets other words the search finds the setting by.</summary>
    public string Words { get; init; } = string.Empty;

    /// <summary>Gets the tracker command whose keys this <see cref="SettingKind.Text"/> setting holds; null for the other settings.</summary>
    public string? TrackerKey { get; init; }

    /// <summary>Gets the behaviour of the workflow this <see cref="SettingKind.Choice"/> sets; null when no workflow has it.</summary>
    public string? Behaviour { get; init; }

    /// <summary>Gets what is asked before a <see cref="SettingKind.Action"/> runs; null runs it at once.</summary>
    public string? Confirm { get; init; }

    /// <summary>Gets the command of a <see cref="SettingKind.Shortcut"/> setting; null for the other kinds.</summary>
    public string? CommandId { get; init; }

    /// <summary>Gets what says why a <see cref="SettingKind.Text"/> value cannot be taken (null when it can); null when every text is good.</summary>
    public Func<StudioSettings, string, string?>? Refuse { get; init; }
}

/// <summary>The settings of the assistant (plan/native-studio-assistant.md R2). Every value from a file is held to a known one.</summary>
public sealed class AssistantSettings
{
    /// <summary>The assistant asks before each command (Codex policy "untrusted").</summary>
    public const string ModeManual = "manual";

    /// <summary>The assistant asks only when something goes beyond its copy (Codex policy "on-request").</summary>
    public const string ModeAuto = "auto";

    /// <summary>The Codex of this user (its sign-in and configuration).</summary>
    public const string IdentityUser = "user";

    /// <summary>A sign-in of AMPLE's own, in a Codex home of its own: nothing of the user's Codex is read or changed.</summary>
    public const string IdentityOwn = "own";

    /// <summary>The assistant asks before it writes outside its copy.</summary>
    public const string OutsideAsk = "ask";

    /// <summary>The assistant never writes outside its copy.</summary>
    public const string OutsideNever = "never";

    /// <summary>One Codex account does one task at a time; the next one waits.</summary>
    public const string SessionsWait = "wait";

    /// <summary>Tasks on one Codex account run at the same time, each in a session and a copy of its own.</summary>
    public const string SessionsTogether = "together";

    /// <summary>Koda uses the sign-in of the assistant.</summary>
    public const string KodaSame = "same";

    /// <summary>The most models that are kept from the last time Codex listed them.</summary>
    public const int MaxKnownModels = 40;

    /// <summary>Gets or sets how much the assistant asks: <see cref="ModeManual"/> or <see cref="ModeAuto"/>.</summary>
    public string Mode { get; set; } = ModeAuto;

    /// <summary>Gets or sets the model, or empty for the one Codex chooses.</summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>Gets or sets the reasoning effort ("low", "medium", "high"), or empty for the model's own.</summary>
    public string Effort { get; set; } = string.Empty;

    /// <summary>Gets or sets whose Codex sign-in is used: <see cref="IdentityUser"/> or <see cref="IdentityOwn"/>.</summary>
    public string Identity { get; set; } = IdentityUser;

    /// <summary>Gets or sets whether Koda signs in apart from the assistant (R3): <see cref="KodaSame"/> or <see cref="IdentityOwn"/>.</summary>
    public string KodaIdentity { get; set; } = KodaSame;

    /// <summary>Gets or sets which assistant is used: "codex" (default) or "claude" (R4).</summary>
    public string Provider { get; set; } = "codex";

    /// <summary>Gets or sets Claude's model: "sonnet", "opus" or "haiku".</summary>
    public string ClaudeModel { get; set; } = "sonnet";

    /// <summary>Gets or sets whether Claude runs in manual mode, where the Studio answers each question (haiku always does).</summary>
    public bool ClaudeManual { get; set; }

    /// <summary>Gets or sets whether the person accepted that Claude has no real sandbox (finding 72).</summary>
    public bool ClaudeAccepted { get; set; }

    /// <summary>Gets or sets whether the person accepted that in manual mode the Studio approves for them.</summary>
    public bool ClaudeManualAccepted { get; set; }

    /// <summary>Gets or sets whether Claude may use the person's own Chrome (finding 73).</summary>
    public bool ClaudeBrowser { get; set; }

    /// <summary>Gets or sets whether the assistant may ask to write outside its copy ("ask") or is refused at once ("never") (R2).</summary>
    public string WriteOutside { get; set; } = OutsideAsk;

    /// <summary>Gets or sets what the person allowed for good, per project (R2).</summary>
    public List<AssistantGrant> Grants { get; set; } = [];

    /// <summary>Gets or sets whether tasks on one Codex account wait for each other: <see cref="SessionsWait"/> or <see cref="SessionsTogether"/>.</summary>
    public string Sessions { get; set; } = SessionsTogether;

    /// <summary>Gets or sets whether Koda, the small helper, is shown. Off until the person turns it on; Koda only speaks when asked.</summary>
    public bool KodaOn { get; set; }

    /// <summary>Gets or sets whether Koda is muted (R3: a tape over the mouth).</summary>
    public bool KodaMuted { get; set; }

    /// <summary>Gets or sets whether Koda waits at the edge of the window (R3).</summary>
    public bool KodaAtEdge { get; set; }

    /// <summary>Gets or sets where the person put Koda: the offset from the corner spot (left and up are negative).</summary>
    public double KodaX { get; set; }

    /// <summary>Gets or sets the vertical offset of Koda from the corner spot.</summary>
    public double KodaY { get; set; }

    /// <summary>Gets or sets the width the person gave Koda's bubble (0: the usual width).</summary>
    public double KodaBubbleWidth { get; set; }

    /// <summary>Gets or sets the height the person gave the answer in Koda's bubble (0: as high as the window lets it be).</summary>
    public double KodaBubbleHeight { get; set; }

    /// <summary>Gets or sets the width of the list of conversations in the Assistant panel.</summary>
    public double ListWidth { get; set; } = AssistantPanel.UsualListWidth;

    /// <summary>Gets or sets draft, live or bare metal (<see cref="KodaRisk"/>): remembered until it is switched back, as the web remembers it.</summary>
    public string Risk { get; set; } = KodaRisk.Safe;

    /// <summary>Gets or sets whether the person acknowledged once what live and bare metal mean (asked before the first use).</summary>
    public bool LiveAcknowledged { get; set; }

    /// <summary>Gets or sets the models Codex offered the last time (for the list of choices when the window opens).</summary>
    public List<string> KnownModels { get; set; } = [];

    /// <summary>Holds the values to known ones (a value from a file may be anything).</summary>
    public void Normalize()
    {
        Mode = string.Equals(Mode, ModeManual, StringComparison.Ordinal) ? ModeManual : ModeAuto;
        Identity = string.Equals(Identity, IdentityOwn, StringComparison.Ordinal) ? IdentityOwn : IdentityUser;
        KodaIdentity = string.Equals(KodaIdentity, IdentityOwn, StringComparison.Ordinal) ? IdentityOwn : KodaSame;
        ClaudeModel = ClaudeModel is "opus" or "haiku" ? ClaudeModel : "sonnet";
        Provider = Provider == "claude" && ClaudeAccepted ? "claude" : "codex";   // never Claude without the acceptance
        WriteOutside = string.Equals(WriteOutside, OutsideNever, StringComparison.Ordinal) ? OutsideNever : OutsideAsk;
        Grants = [.. (Grants ?? []).Where(g => g is not null && System.IO.Path.IsPathFullyQualified(g.Project ?? string.Empty) && AssistantGrants.MayBeGranted(g.Folder)).Take(AssistantGrants.MaxGrants)];
        Sessions = string.Equals(Sessions, SessionsWait, StringComparison.Ordinal) ? SessionsWait : SessionsTogether;
        Effort = Effort is "low" or "medium" or "high" ? Effort : string.Empty;
        Risk = KodaRisk.Normalize(Risk);
        if (!LiveAcknowledged) Risk = KodaRisk.Safe;   // a file cannot skip the acknowledgement
        KodaX = double.IsFinite(KodaX) ? Math.Clamp(KodaX, -20000, 0) : 0;
        KodaY = double.IsFinite(KodaY) ? Math.Clamp(KodaY, -20000, 0) : 0;
        KodaBubbleWidth = double.IsFinite(KodaBubbleWidth) && KodaBubbleWidth > 0 ? KodaBubblePlace.Width(KodaBubbleWidth) : 0;
        KodaBubbleHeight = KodaBubblePlace.Height(KodaBubbleHeight);
        ListWidth = double.IsFinite(ListWidth) ? Math.Clamp(ListWidth, 180, 600) : AssistantPanel.UsualListWidth;
        KnownModels ??= [];
        KnownModels = [.. KnownModels.Where(IsModelName).Distinct(StringComparer.Ordinal).Take(MaxKnownModels)];
        Model = IsModelName(Model) ? Model : string.Empty;
    }

    /// <summary>A model name is short text of letters, digits and a few signs (it goes to Codex as an argument, never into a command line).</summary>
    public static bool IsModelName(string? name) =>
        !string.IsNullOrEmpty(name) && name.Length <= 80 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or ':' or '/');
}

/// <summary>The list of settings and the search over it.</summary>
public static partial class SettingsCatalog
{
    private static IReadOnlyList<(string Value, string Label)> PressureChoices() =>
    [
        (nameof(Ample.Audio.Live.LivePressure.Sound), "The sound's own (vibrato)"),
        (nameof(Ample.Audio.Live.LivePressure.Volume), "Volume"),
        (nameof(Ample.Audio.Live.LivePressure.Filter), "Filter"),
        (nameof(Ample.Audio.Live.LivePressure.Pitch), "Pitch"),
        (nameof(Ample.Audio.Live.LivePressure.Roll), "Roll"),
    ];

    /// <summary>Adds the settings of the plugin system (the category Plugins), when this build has one.</summary>
    /// <param name="items">The settings so far.</param>
    static partial void AddPluginItems(List<SettingItem> items);

    private static void AskManual(AssistantSettings chosen)
    {
        bool uses = chosen.Provider == "claude" && (chosen.ClaudeManual || chosen.ClaudeModel == "haiku");
        if (uses && !chosen.ClaudeManualAccepted) chosen.ClaudeManualAccepted = AssistantSettingsLists.AcknowledgeClaude?.Invoke(true) == true;
    }

    /// <summary>Gets every setting, in the order the window shows them.</summary>
    public static IReadOnlyList<SettingItem> Items { get; } = ByCategory(
    [
        .. WorkflowItems(),
        new("Editor", "Font size", "The size of the text in the source editors, in points.", SettingKind.Number, EditorSettings.MinFontSize, EditorSettings.MaxFontSize,
            s => s.Editor.FontSize, (s, v) => { s.Editor.FontSize = Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); s.Editor.Normalize(); }),
        new("Editor", "Word wrap", "Wrap long lines instead of scrolling sideways.", SettingKind.Toggle, 0, 0,
            s => s.Editor.WordWrap, (s, v) => s.Editor.WordWrap = (bool)v),
        new("Editor", "Note hints", "A hint after every note of a notes line: pitch, length and velocity (A2 · 1 beat · v100). The text does not change.",
            SettingKind.Toggle, 0, 0,
            s => s.Editor.NoteHints, (s, v) => s.Editor.NoteHints = (bool)v),
        new("Editor", "Fold wide notes lines", "A notes line wider than the editor shows its summary (4 notes · G2–A2 · bars 1–2) until it is unfolded.",
            SettingKind.Toggle, 0, 0,
            s => s.Editor.FoldWideNotes, (s, v) => s.Editor.FoldWideNotes = (bool)v),
        new("Editor", "Expand notes: ask above", "Expand notes asks first when a line has more notes than this.",
            SettingKind.Number, 0, EditorSettings.MaxExpandAskAbove,
            s => (double)s.Editor.ExpandAskAbove,
            (s, v) => { s.Editor.ExpandAskAbove = (int)Math.Round(Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture)); s.Editor.Normalize(); }),
        new("Appearance & layout", "Theme",
            "The colours of the Studio: AMPLE Metal (metal plates, turned knobs and a colour for each group, the default), AMPLE Neon (an 80s neon night) or AMPLE Dark (the dark colours of Visual Studio). A change applies at the next start.",
            SettingKind.Choice, 0, 0,
            s => s.Appearance.Theme, (s, v) => s.Appearance.Theme = StudioTheme.Known((string)v))
        {
            Choices = () => StudioTheme.Choices,
        },
        new("Appearance & layout", "Plugin windows in the Studio frame",
            "The window of a plugin of another maker sits in a frame with the Studio title bar. Off: the plugin makes its own window with a Windows title bar; "
            + "use this when a plugin does not draw or take the keyboard in the frame.", SettingKind.Toggle, 0, 0,
            s => s.Appearance.PluginWindowsInStudio, (s, v) => s.Appearance.PluginWindowsInStudio = (bool)v),
        new("Appearance & layout", "Icons in tabs", "Show a small icon for the kind of file (song, component, MIDI, audio) in the tab of an open file.", SettingKind.Toggle, 0, 0,
            s => s.Appearance.TabIcons, (s, v) => s.Appearance.TabIcons = (bool)v),
        new("Appearance & layout", "User folder in paths",
            "How the Studio shows your user folder, whose name is that of your Windows account: ~, a text of your own, or the full path. Only what is shown changes; files and "
            + "copied paths keep the full path.", SettingKind.Choice, 0, 0,
            s => s.UserFolder.Show, (s, v) => { s.UserFolder.Show = (string)v; s.UserFolder.Normalize(); })
        {
            Choices = () => UserFolderSettings.Choices,
        },
        new("Appearance & layout", "Own text for the user folder", "What stands for your user folder when \"User folder in paths\" is Own text, for example Home.", SettingKind.Text, 0, 0,
            s => s.UserFolder.Text, (s, v) => { if (UserFolderSettings.Problem((string)v) is null) s.UserFolder.Text = ((string)v).Trim(); })
        {
            Refuse = (_, text) => UserFolderSettings.Problem(text),
        },
        new("Appearance & layout", "Header of song windows",
            "The header of a song in a window of its own (Float in the menu of its tab): one low row, that row with the menus, or the whole bar of the main window.",
            SettingKind.Choice, 0, 0, s => s.Appearance.FloatingHeader, (s, v) => s.Appearance.FloatingHeader = (string)v)
        {
            Choices = () => FloatingHeaders.Choices,
        },
        new("Appearance & layout", "Always reopen the last project",
            "Open the project that was open when the Studio closed, with its tabs and where you were in each. Off: choose a project at start.", SettingKind.Toggle, 0, 0,
            s => s.Documents.ReopenLast, (s, v) => s.Documents.ReopenLast = (bool)v),
        new("Appearance & layout", "Splash at start", "The word AMPLE while the Studio starts, and the steps of the project that loads.", SettingKind.Toggle, 0, 0,
            s => s.Start.Splash, (s, v) => s.Start.Splash = (bool)v),
        new("Appearance & layout", "New songs open in",
            "The view a new song opens in. In the Nectar layout, the board opens the lanes. A song you worked on before opens the way you left it.",
            SettingKind.Choice, 0, 0,
            s => s.Documents.NewSongView, (s, v) => { s.Documents.NewSongView = (string)v; s.Documents.Normalize(); })
        {
            Choices = () =>
            [
                (DocumentSettings.BlocksView, "Blocks"),
                (DocumentSettings.CodeView, "Code"),
                (DocumentSettings.PlaylistView, "Playlist"),
            ],
        },
        new("Appearance & layout", "Preview tab on a single click",
            "A single click on a file in the Project panel shows it in a preview tab (in italics) that the next click replaces; "
            + "a double click or an edit keeps it open.", SettingKind.Toggle, 0, 0,
            s => s.Documents.PreviewTab, (s, v) => s.Documents.PreviewTab = (bool)v),
        new("Controls", "Mouse in the editors",
            "How the mouse works on the block board, the arrangement and the piano roll: the Studio scheme (a drag on an empty spot selects, the middle or right button "
            + "moves the view) or the web scheme (a drag on an empty spot moves the view, Shift and drag selects). The wheel works the same in both; "
            + "in the piano roll the right button deletes a note, so there the middle button moves the view. In the Nectar scheme you click to draw and "
            + "right-click to delete. Hold Ctrl and drag to select.",
            SettingKind.Choice, 0, 0,
            s => WorkflowRules.Scheme(s.Controls.BoardScheme, WorkflowRules.Holding(s, WorkflowRules.Mouse)), (s, v) => WorkflowRules.TakeScheme(s, (string)v))
        {
            Choices = () =>
            [
                (ControlSettings.StudioScheme, "Studio: drag selects, middle or right button moves the view"),
                (ControlSettings.WebScheme, "Web: drag moves the view, Shift and drag selects"),
                (ControlSettings.NectarScheme, "Nectar: click to draw, right-click to delete"),
            ],
            Behaviour = WorkflowRules.Mouse,
        },
        new("Controls", "Quantize strength",
            "How far Quantize in the piano roll moves a note towards the grid, in percent: 100 puts it on the grid, 50 half way.",
            SettingKind.Number, 10, 100,
            s => s.Controls.QuantizeStrength, (s, v) => { s.Controls.QuantizeStrength = Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); s.Controls.Normalize(); }),
        new("Editor", "Indentation size", "How many spaces wide one indentation step and a tab are.", SettingKind.Number, EditorSettings.MinIndent, EditorSettings.MaxIndent,
            s => (double)s.Editor.IndentSize, (s, v) => { s.Editor.IndentSize = (int)Math.Round(Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture)); s.Editor.Normalize(); }),
        new("Editor", "Tab key writes spaces", "Pressing Tab writes spaces instead of a tab character.", SettingKind.Toggle, 0, 0,
            s => s.Editor.TabsToSpaces, (s, v) => s.Editor.TabsToSpaces = (bool)v),
        new("Editor", "Hover details after", "Seconds before the hover of a value shows its details with Play and Loop. 0: at once.", SettingKind.Number, 0,
            EditorSettings.MaxHoverDetailsDelay,
            s => s.Editor.HoverDetailsDelay, (s, v) => { s.Editor.HoverDetailsDelay = Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); s.Editor.Normalize(); }),
        new("Audio & playback", "Output device",
            "The device the song and the note preview play on. A change applies at the next play; a device that is gone falls back to the default.",
            SettingKind.Choice, 0, 0,
            s => s.Playback.OutputDeviceId, (s, v) => s.Playback.OutputDeviceId = (string)v)
        {
            Choices = () => [(AudioDevices.Default, "Default device of Windows"), .. AudioDevices.List().Select(d => (d.Id, d.Name))],
        },
        new("Audio & playback", "Headphone cue device",
            "The device Perform plays the headphone cue on (the CUE button of a deck): you hear the next song before the audience does. "
            + "It must be another device than the output device; the same device is refused, so the cue never reaches the speakers.",
            SettingKind.Choice, 0, 0,
            s => s.Playback.CueDeviceId, (s, v) => s.Playback.CueDeviceId = (string)v)
        {
            Choices = () => [(string.Empty, "Off (no headphone cue)"), .. AudioDevices.List().Select(d => (d.Id, d.Name))],
        },
        new("Audio & playback", "Live buffers",
            "The buffers of the output while you play live. Exclusive: other programs have no sound on this device. "
            + "Dropouts make them bigger until you go back in Audio Setup or play live again.",
            SettingKind.Choice, 0, 0,
            s => s.Playback.LiveLatency, (s, v) => s.Playback.LiveLatency = Playback.LiveLatencyChoices.Known((string)v))
        {
            Choices = () => Playback.LiveLatencyChoices.Labels,
        },
        new("Audio & playback", "Live buffer size",
            "The smallest buffer live playing asks for, with small buffers and in exclusive mode. The device can take a bigger one.",
            SettingKind.Choice, 0, 0,
            s => s.Playback.LiveBufferMs.ToString(System.Globalization.CultureInfo.InvariantCulture),
            (s, v) => s.Playback.LiveBufferMs = Playback.LiveLatencyChoices.KnownSize(int.TryParse((string)v, System.Globalization.CultureInfo.InvariantCulture, out int ms) ? ms : 0))
        {
            Choices = () => [.. Playback.LiveLatencyChoices.Sizes.Select(ms => (ms.ToString(System.Globalization.CultureInfo.InvariantCulture), ms == 0 ? "Smallest" : $"{ms} ms"))],
        },
        new("Audio & playback", "Effects while playing",
            "The effects of the song after the chosen block while you play it. Fast effects add at most 1 ms each. The song and an export keep every effect.",
            SettingKind.Choice, 0, 0,
            s => s.Playback.LiveEffects, (s, v) => s.Playback.LiveEffects = MidiLive.LiveEffectChoices.Known((string)v))
        {
            Choices = () => MidiLive.LiveEffectChoices.Labels,
        },
        new("Audio & playback", "Plugin delay on the keys",
            "Short: less delay between a key and the sound of a plugin, more risk of gaps. A plugin that also plays in the song has the delay of the song while that plays. "
            + "Safe plugin mode of a project keeps its long buffer.",
            SettingKind.Choice, 0, 0,
            s => s.Playback.PluginDelay, (s, v) => s.Playback.PluginDelay = MidiLive.PluginDelayChoices.Known((string)v))
        {
            Choices = () => MidiLive.PluginDelayChoices.Labels,
        },
        new("MIDI", "Plugins on the keys, new projects",
            "Shared with the song: one plugin plays the song and the keys. Own copy: the keys do not cut notes of a plugin that plays one note at a time; the plugin is loaded twice. "
            + "Project settings has the choice of the open project.",
            SettingKind.Choice, 0, 0,
            s => s.Playback.NewProjectPluginKeys, (s, v) => s.Playback.NewProjectPluginKeys = Ample.Storage.Projects.ProjectPluginKeys.Known((string)v))
        {
            Choices = () => MidiLive.PluginKeysChoice.Labels,
        },
        new("Audio & playback", "Key pressure",
            "What aftertouch of the keys does while you play live.",
            SettingKind.Choice, 0, 0,
            s => s.Playback.KeysPressure,
            (s, v) => s.Playback.KeysPressure = PlaybackSettings.PressureOf((string)v, Ample.Audio.Live.LivePressure.Sound).ToString())
        {
            Choices = PressureChoices,
        },
        new("Audio & playback", "Pad pressure",
            "What pressure on a pad does while you play live. Roll: the note repeats in sixteenths of the tempo.",
            SettingKind.Choice, 0, 0,
            s => s.Playback.PadsPressure,
            (s, v) => s.Playback.PadsPressure = PlaybackSettings.PressureOf((string)v, Ample.Audio.Live.LivePressure.Volume).ToString())
        {
            Choices = PressureChoices,
        },
        new("Audio & playback", "Start in",
            "The play mode when the Studio starts. Pulse plays without a build. Build makes the song first and sounds like the export.",
            SettingKind.Choice, 0, 0,
            s => s.Playback.StartMode, (s, v) => s.Playback.StartMode = PlayModeChoice.Known((string)v, PlayModeChoice.Last))
        {
            Choices = () => [(string.Empty, "As the workflow says"), (PlayModeChoice.Last, "The mode I used last"), ("build", "Build"), ("fuse", "Fuse"), ("pulse", "Pulse")],
        },
        new("Audio & playback", "Click level (dB)",
            "How loud the metronome clicks. The clicks are not exported. They are in a recording of the computer's output.",
            SettingKind.Number, PlaybackSettings.MinClickDb, PlaybackSettings.MaxClickDb,
            s => s.Playback.ClickDb,
            (s, v) => s.Playback.ClickDb = Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture)),
        new("Audio & playback", "Background build threads",
            "How many blocks Pulse builds in the background at the same time (0: automatic, a quarter of the cores). "
            + "More threads finish sooner but make the window and the sound compete for the machine. A change applies at the next start.",
            SettingKind.Number, 0, PlaybackSettings.MaxBackgroundThreads,
            s => (double)s.Playback.BackgroundBuildThreads,
            (s, v) =>
            {
                s.Playback.BackgroundBuildThreads = (int)Math.Round(Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture));
                s.Playback.Normalize();
            }),
        new("Audio & playback", "Pulse start buffer (ms)",
            "How far ahead Pulse renders every heavy part of the song before it plays, after Play or a jump, and keeps in reserve while it plays. "
            + "More plays later after a jump but does not stutter on a heavy song. 200 to 5000; 1000 by default. Applies from the next Play or jump.",
            SettingKind.Number, 200, PlaybackSettings.MaxStartBufferMs,
            s => (double)s.Playback.StartBufferMs,
            (s, v) =>
            {
                s.Playback.StartBufferMs = (int)Math.Round(Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture));
                s.Playback.Normalize();
            }),
        new("Audio & playback", "Background build memory (MB)",
            "How many MB of scratch arrays the engine keeps for the next block while it builds (the buffers of a limiter, a reverb, a delay, a filter), so the collector has less to clean up. "
            + "0 turns this off. A build that needs more still runs, and the Build Log says by how much. A change applies at the next start.",
            SettingKind.Number, 0, 16_384,
            s => (double)s.Playback.BackgroundBuildMemoryMb,
            (s, v) =>
            {
                s.Playback.BackgroundBuildMemoryMb = (int)Math.Round(Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture));
                s.Playback.Normalize();
            }),
        new("Appearance & layout", "Board zoom out to (%)",
            "How far the board of blocks zooms out (the wheel, the minus button and Fit). Lower shows more of a big song at once but draws many more cards, which can make the "
            + "Studio slower. 1 to 200; 20 by default.",
            SettingKind.Number, AppearanceSettings.MinBoardZoomPercent, AppearanceSettings.MaxBoardZoomPercent,
            s => (double)s.Appearance.BoardZoomOutPercent,
            (s, v) => s.Appearance.BoardZoomOutPercent = (int)Math.Round(Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture))),
        new("Appearance & layout", "Board zoom in to (%)", "How far the board of blocks zooms in (the wheel and the plus button). 1 to 200; 200 by default.",
            SettingKind.Number, AppearanceSettings.MinBoardZoomPercent, AppearanceSettings.MaxBoardZoomPercent,
            s => (double)s.Appearance.BoardZoomInPercent,
            (s, v) => s.Appearance.BoardZoomInPercent = (int)Math.Round(Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture))),
        new("Appearance & layout", "Minimap on the board", "Show the small map of all blocks at the lower right of the board, above the zoom bar (the Map button there switches it too).",
            SettingKind.Toggle, 0, 0, s => s.Appearance.BoardMiniMap, (s, v) => s.Appearance.BoardMiniMap = (bool)v),
        new("Appearance & layout", "Waveforms on blocks", "Show the waveform of the sound of a block on its card after a build.", SettingKind.Toggle, 0, 0,
            s => s.Appearance.BlockWaveforms, (s, v) => s.Appearance.BlockWaveforms = (bool)v),
        new("Appearance & layout", "Play lights", "While the song plays, the blocks that sound glow on the board and the lines between them carry the signal (Lights in the zoom bar).",
            SettingKind.Toggle, 0, 0, s => s.Appearance.PlayLights, (s, v) => s.Appearance.PlayLights = (bool)v),
        new("Appearance & layout", "Waveforms on clips", "Show the waveform of the sound of a block on its clips in the arrangement after a build.", SettingKind.Toggle, 0, 0,
            s => s.Appearance.ClipWaveforms, (s, v) => s.Appearance.ClipWaveforms = (bool)v),
        new("Appearance & layout", "Playlist tab", "Show the Playlist view of a song (lines, clips, chains and routing) as a tab next to the Mixer.", SettingKind.Toggle, 0, 0,
            s => s.Appearance.PlaylistTab, (s, v) => s.Appearance.PlaylistTab = (bool)v),
        new("Appearance & layout", "Waveform in the player", "Show the waveform of the whole song under the transport bar: scrub through it, or choose a region to loop.", SettingKind.Toggle, 0, 0,
            s => s.Appearance.PlayerWaveform, (s, v) => s.Appearance.PlayerWaveform = (bool)v),
        new("Appearance & layout", "Player shows the selected block",
            "When a block is selected on the board, the player strip shows the sound of that block (scrubbing still moves the song); with nothing selected it shows the whole song.",
            SettingKind.Toggle, 0, 0,
            s => s.Appearance.PlayerFollowsSelection, (s, v) => s.Appearance.PlayerFollowsSelection = (bool)v),
        new("Appearance & layout", "Show labels", "Play, Stop and Rec of the transport bar show their names; off, every button of the bar is an icon.", SettingKind.Toggle, 0, 0,
            s => s.Appearance.ShowLabels, (s, v) => s.Appearance.ShowLabels = (bool)v),
        new("Appearance & layout", "Position format", "How the position display counts: time (0:12.345), bar:beat (7:1) or bar:beat:step (7:1:3). A click on the display goes to the next.",
            SettingKind.Choice, 0, 0, s => s.Appearance.PositionFormat, (s, v) => s.Appearance.PositionFormat = (string)v)
        {
            Choices = () => PositionFormats.Choices,
        },
        new("Audio & playback", "When the PC is too slow",
            "What a live part does when the PC cannot keep up with it: stutter (a short gap, then in time again) or play its take from there on.",
            SettingKind.Choice, 0, 0, s => s.Playback.WhenTooSlow, (s, v) => s.Playback.WhenTooSlow = SlowChoices.Known((string)v))
        {
            Choices = () => SlowChoices.Choices,
        },
        new("Audio & playback", "Live rebuild", "Build the song again while it plays, after every change (the Live button).", SettingKind.Toggle, 0, 0,
            s => s.Playback.LiveRebuild, (s, v) => s.Playback.LiveRebuild = (bool)v),
        new("Fuse", "Maximum look-ahead (ms)",
            "The most look-ahead a live chain may have for clips you start by hand (presets 20, 50, 100, 250, 500, 1000, 2000, 4000; any value). "
            + "Over it, the blocks nearest the source play from their take until the rest fits. 0: no look-ahead live.",
            SettingKind.Number, FuseSettings.MinLatencyMs, FuseSettings.MaxLatencyMsLimit,
            s => s.Fuse.MaxLatencyMs, (s, v) => { s.Fuse.MaxLatencyMs = Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); s.Fuse.Normalize(); }),
        new("Fuse", "Maximum look-ahead of a song (ms)",
            "The same limit for a song that plays, apart from the one above. A longer look-ahead keeps more blocks live; a knob before such a block is heard that much later.",
            SettingKind.Number, FuseSettings.MinLatencyMs, FuseSettings.MaxLatencyMsLimit,
            s => s.Fuse.SongLatencyMs, (s, v) => { s.Fuse.SongLatencyMs = Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); s.Fuse.Normalize(); }),
        new("Fuse", "LIVE and TAKE badges", "Show on the block board which blocks run live and which play from their take.", SettingKind.Toggle, 0, 0,
            s => s.Fuse.ShowBadges, (s, v) => s.Fuse.ShowBadges = (bool)v),
        new("Fuse", "Write the Fuse log", "Write what Fuse does (look-ahead, live blocks, why a block plays from its take) as a run in the Build log.", SettingKind.Toggle, 0, 0,
            s => s.Fuse.WriteLog, (s, v) => s.Fuse.WriteLog = (bool)v),
        new("Fuse", "Approximations",
            "Let a block run live as an approximation where an exact twin is too costly (close to the build, not equal to it; shown as APPROX). "
            + "Off: such a block plays from its take.",
            SettingKind.Toggle, 0, 0,
            s => s.Fuse.Approximations, (s, v) => s.Fuse.Approximations = (bool)v),
        new("Fuse", "Blocks that are never approximated",
            "The names of the blocks (in every song, separated by commas) that never run as an approximation: they play from their take instead.",
            SettingKind.Text, 0, 0,
            s => FuseSettings.JoinBlocks(s.Fuse.ExactBlocks), (s, v) => s.Fuse.ExactBlocks = FuseSettings.SplitBlocks((string)v)),
        new("Assistant", "Assistant asks",
            "How much the assistant asks before it acts in its copy of the project: Auto asks only when something goes beyond the copy, Manual asks before every command.",
            SettingKind.Choice, 0, 0,
            s => s.Assistant.Mode, (s, v) => { s.Assistant.Mode = (string)v; s.Assistant.Normalize(); })
        {
            Choices = () => [(AssistantSettings.ModeAuto, "Auto: ask only when it goes beyond its copy"), (AssistantSettings.ModeManual, "Manual: ask before every command")],
        },
        new("Assistant", "Show Koda",
            "Koda is a small helper in the corner of the window that answers a short question about the block or the text you are looking at. Koda only speaks when asked; "
            + "in draft Koda never changes a file.",
            SettingKind.Toggle, 0, 0,
            s => s.Assistant.KodaOn, (s, v) => s.Assistant.KodaOn = (bool)v),
        new("Assistant", "Changes",
            "Draft: the assistant makes a proposal and you decide (Koda only answers). Live: Codex works without asking inside its copy and the change is taken over "
            + "at once, one Undo takes it back. Bare metal: live, and quick and rough. Live and bare metal are acknowledged once before the first use.",
            SettingKind.Choice, 0, 0,
            s => s.Assistant.Risk, (s, v) => KodaRisk.Choose(s.Assistant, (string)v, AssistantSettingsLists.AcknowledgeLive))
        {
            Choices = () => [(KodaRisk.Safe, "Draft: a proposal, you decide"), (KodaRisk.Unsafe, "Live: changed at once (Undo brings it back)"),
                (KodaRisk.Bare, "Bare metal: live, quick and rough")],
        },
        new("Assistant", "Model", "The model Codex uses for a new request. The list is what Codex offered the last time it was asked.",
            SettingKind.Choice, 0, 0,
            s => s.Assistant.Model, (s, v) => { s.Assistant.Model = (string)v; s.Assistant.Normalize(); })
        {
            Choices = () => [(string.Empty, "Codex chooses"), .. AssistantSettingsLists.Models()],
        },
        new("Assistant", "Reasoning effort", "How much the model thinks before it answers: more is slower and costs more of your Codex limit.",
            SettingKind.Choice, 0, 0,
            s => s.Assistant.Effort, (s, v) => { s.Assistant.Effort = (string)v; s.Assistant.Normalize(); })
        {
            Choices = () => [(string.Empty, "The model's own"), ("low", "Low"), ("medium", "Medium"), ("high", "High")],
        },
        new("Assistant", "Codex sign-in",
            "Whose Codex account the assistant uses. An own sign-in lives in a Codex home of AMPLE and leaves your own Codex alone. A change applies to the next request.",
            SettingKind.Choice, 0, 0,
            s => s.Assistant.Identity, (s, v) => { s.Assistant.Identity = (string)v; s.Assistant.Normalize(); })
        {
            Choices = () => [(AssistantSettings.IdentityUser, "The Codex of this user"), (AssistantSettings.IdentityOwn, "A sign-in of AMPLE's own")],
        },
        new("Assistant", "More than one Codex task",
            "At the same time: every task is a session of its own, so Koda can answer while the assistant works; now and then Codex may ask you to sign in again. "
            + "Wait: one Codex account does one task at a time (the assistant, Koda, another project, the web server when it waits too). "
            + "Your songs are safe both ways: a file that changed meanwhile is never overwritten.",
            SettingKind.Choice, 0, 0,
            s => s.Assistant.Sessions, (s, v) => { s.Assistant.Sessions = (string)v; s.Assistant.Normalize(); })
        {
            Choices = () => [(AssistantSettings.SessionsTogether, "At the same time, separate sessions"), (AssistantSettings.SessionsWait, "Wait for each other")],
        },
        new(ProjectDefaults.Category, "Tools of my own Codex",
            ProjectDefaults.OwnToolsNote,
            SettingKind.Choice, 0, 0,
            _ => ProjectDefaults.Get(SystemUserSettings.CodexOwnTools), (_, v) => ProjectDefaults.Set(SystemUserSettings.CodexOwnTools, (string)v))
        {
            Choices = () => [(SystemUserSettings.Off, "Off (recommended)"), (SystemUserSettings.On, "On")],
            Problem = () => ProjectDefaults.Problem,
        },
        new("Assistant", "Which assistant",
            "Codex runs in a sandbox. Claude (your own Claude Code program) has no real sandbox and is only used after you accept that.",
            SettingKind.Choice, 0, 0,
            s => s.Assistant.Provider, (s, v) =>
            {
                if ((string)v == "claude" && !s.Assistant.ClaudeAccepted) s.Assistant.ClaudeAccepted = AssistantSettingsLists.AcknowledgeClaude?.Invoke(false) == true;
                s.Assistant.Provider = (string)v;
                s.Assistant.Normalize();
                AskManual(s.Assistant);
            })
        {
            Choices = () => [("codex", "Codex"), ("claude", "Claude")],
        },
        new("Assistant", "Claude's model",
            "Haiku has no auto mode: it runs in manual mode, where the Studio approves for you. The reasoning effort below applies too (low when empty).",
            SettingKind.Choice, 0, 0,
            s => s.Assistant.ClaudeModel, (s, v) => { s.Assistant.ClaudeModel = (string)v; s.Assistant.Normalize(); AskManual(s.Assistant); })
        {
            Choices = () => [("sonnet", "Sonnet"), ("opus", "Opus"), ("haiku", "Haiku (manual mode)")],
        },
        new("Assistant", "Claude's mode",
            "Auto: Claude decides what is safe. Manual: it asks for every step and the Studio approves what stays inside the copy, without showing it to you.",
            SettingKind.Choice, 0, 0,
            s => s.Assistant.ClaudeManual ? "manual" : "auto", (s, v) => { s.Assistant.ClaudeManual = (string)v == "manual"; AskManual(s.Assistant); })
        {
            Choices = () => [("auto", "Auto"), ("manual", "Manual, approved by the Studio")],
        },
        new("Assistant", "Claude without a sandbox",
            "Whether you accepted the risk. Take it back here: Claude then no longer starts.",
            SettingKind.Choice, 0, 0,
            s => s.Assistant.ClaudeAccepted ? "yes" : "no", (s, v) =>
            {
                s.Assistant.ClaudeAccepted = (string)v == "yes" && (s.Assistant.ClaudeAccepted || AssistantSettingsLists.AcknowledgeClaude?.Invoke(false) == true);
                if (!s.Assistant.ClaudeAccepted) s.Assistant.ClaudeManualAccepted = s.Assistant.ClaudeBrowser = false;   // what was allowed on top of it goes too
                s.Assistant.Normalize();
            })
        {
            Choices = () => [("no", "Not accepted"), ("yes", "I accept the risk")],
        },
        new("Assistant", "Claude uses your Chrome",
            "Claude can read and click in your own Chrome through the Claude in Chrome extension, with your sign-ins. Auto mode only. Other assistants can only ask to open a page.",
            SettingKind.Choice, 0, 0,
            s => s.Assistant.ClaudeBrowser ? "yes" : "no",
            (s, v) => s.Assistant.ClaudeBrowser = (string)v == "yes" && (s.Assistant.ClaudeBrowser || AssistantSettingsLists.AcknowledgeBrowser?.Invoke() == true))
        {
            Choices = () => [("no", "No"), ("yes", "Yes, I accept that")],
        },
        new("Assistant", "Writing outside its copy",
            "Ask: the assistant asks when it needs to, and only your answer allows it. Never: it is refused without a question. Take permissions back with Assistance > Assistant permissions.",
            SettingKind.Choice, 0, 0,
            s => s.Assistant.WriteOutside, (s, v) => { s.Assistant.WriteOutside = (string)v; s.Assistant.Normalize(); })
        {
            Choices = () => [(AssistantSettings.OutsideAsk, "Ask me"), (AssistantSettings.OutsideNever, "Never")],
        },
        new("Assistant", "Koda's sign-in",
            "Koda can use a Codex account of its own, apart from the assistant. Sign it in with Assistance > Koda > Sign in. A change applies to the next question.",
            SettingKind.Choice, 0, 0,
            s => s.Assistant.KodaIdentity, (s, v) => { s.Assistant.KodaIdentity = (string)v; s.Assistant.Normalize(); })
        {
            Choices = () => [(AssistantSettings.KodaSame, "The same as the assistant"), (AssistantSettings.IdentityOwn, "A sign-in of Koda's own")],
        },
        new("AMPLE Redux", "What Redux keeps",
            "How much of your work the black box of the project remembers. Lowering it only keeps less from now on; nothing that was kept is deleted.",
            SettingKind.Choice, 0, 0,
            s => s.Redux.Level, (s, v) => { s.Redux.Level = (string)v; s.Redux.Normalize(); })
        {
            Choices = () =>
            [
                (nameof(ReduxLevel.Moments), "Moments: saves, builds, big pastes, replace all, closing with changes, drafts"),
                (nameof(ReduxLevel.Steps), "Steps: the moments and every undoable step (recommended)"),
                (nameof(ReduxLevel.Everything), "Everything: also every undo and redo and every preview"),
            ],
        },
        new("AMPLE Redux", "Pause that ends typing",
            "Seconds without a change after which what you typed becomes one step, and the recovery draft of the file is written.",
            SettingKind.Number, ReduxSettings.MinTypingPause, ReduxSettings.MaxTypingPause,
            s => s.Redux.TypingPauseSeconds, (s, v) => { s.Redux.TypingPauseSeconds = Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); s.Redux.Normalize(); }),
        new("Audio & playback", "Loop", "Play the song again from the start when it ends (the Loop button).", SettingKind.Toggle, 0, 0,
            s => s.Playback.LoopSong, (s, v) => s.Playback.LoopSong = (bool)v),
        new("Tracker", "Tracker keys", "Whose keys the pattern grid has: AMPLE's own, or those of OpenMPT, FastTracker 2 or Impulse Tracker. Your own keys below win.", SettingKind.Choice, 0, 0,
            s => s.Tracker.Scheme, (s, v) => { s.Tracker.Scheme = (string)v; s.Tracker.Normalize(); })
        {
            Choices = () => [("ample", "AMPLE"), ("openmpt", "OpenMPT"), ("ft2", "FastTracker 2"), ("it", "Impulse Tracker")],
        },
        new("Tracker", "Hear typed notes", "A note that is typed in a pattern sounds.", SettingKind.Toggle, 0, 0, s => s.Tracker.Hear, (s, v) => s.Tracker.Hear = (bool)v),
        new("Tracker", "Keep the timing of played notes", "A note that is played along keeps the ticks it came late, as a note delay. Off: it stands on the row.", SettingKind.Toggle, 0, 0,
            s => s.Tracker.KeepTiming, (s, v) => s.Tracker.KeepTiming = (bool)v),
        new("Tracker", "Record note-off", "Letting go of a key that is played along writes the end of the note too. Off: a note goes on until the next one.", SettingKind.Toggle, 0, 0,
            s => s.Tracker.RecordOff, (s, v) => s.Tracker.RecordOff = (bool)v),
        new("Tracker", "Go on in the next pattern", "At the end of a pattern the cursor goes to the next one in the order list. Off: it goes to the first row.", SettingKind.Toggle, 0, 0,
            s => s.Tracker.WrapOrders, (s, v) => s.Tracker.WrapOrders = (bool)v),
        new("Tracker", "Channels of a chord", "Over how many channels the keys that are held together are spread.", SettingKind.Number, 1, 32,
            s => (double)s.Tracker.ChordChannels,
            (s, v) => { s.Tracker.ChordChannels = (int)Math.Round(Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture)); s.Tracker.Normalize(); }),
        new("Tracker", "Pattern text size", "The size of the text in the pattern grid.", SettingKind.Number, 9, 24,
            s => s.Tracker.FontSize, (s, v) => { s.Tracker.FontSize = Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); s.Tracker.Normalize(); }),
        .. Tracker.TrackerKeys.Rows.Select(row => new SettingItem(
            "Tracker", "Tracker: " + row.Title, "Keys such as Ctrl+Up or F7, with a space between two; empty for none.", SettingKind.Text, 0, 0,
            s => Tracker.TrackerKeys.KeysOf(row, s.Tracker.Scheme, s.Tracker.Keys), (s, v) => s.Tracker.TrySet(row.Id, (string)v))
        {
            TrackerKey = row.Id,
            Refuse = (s, text) => new Tracker.TrackerEditorSettings { Scheme = s.Tracker.Scheme, Keys = new(s.Tracker.Keys) }.TrySet(row.Id, text),
        }),
        new("Shortcuts", "Key profile", "Which keys the Studio starts with. Your own keys below win over the profile.", SettingKind.Choice, 0, 0,
            s => WorkflowRules.ProfileNow(s),
            (s, v) => WorkflowRules.Set(s, WorkflowRules.Keys, (string)v == KeyMap.ProfileFlStudio ? Workflow.Nectar : Workflow.Ample, StudioBehaviour.Current))
        {
            Choices = () => [.. KeyMap.Profiles.Select(p => (p.Id, p.Title))],
            Behaviour = WorkflowRules.Keys,
        },
        new("Shortcuts", "Reset all keys", "Gives every command the keys of the chosen profile again.", SettingKind.Action, 0, 0,
            _ => string.Empty, (s, _) => s.Shortcuts.ResetAll())
        {
            Confirm = "Every key you chose yourself goes. This cannot be undone.",
        },
        .. KeyMap.Commands.Select(command => new SettingItem(
            "Shortcuts", command.Title, "The keys of the chosen profile, or your own. Press the keys; Backspace for none.", SettingKind.Shortcut, 0, 0,
            s => KeyMap.KeysOf(s.Shortcuts.Keys, command.Id, WorkflowRules.ProfileNow(s)),
            (s, v) => { s.Shortcuts.TrySet(command.Id, (string)v, WorkflowRules.ProfileNow(s)); })
        {
            CommandId = command.Id,
        }),
    ]);

    // the settings of a category together, in the order of the categories
    // (a build without Perform does not list its settings)
    private static List<SettingItem> ByCategory(IEnumerable<SettingItem> given)
    {
        List<SettingItem> items = [.. given];
        AddPluginItems(items);
        AddRollItems(items);
        return [.. items.Where(i => Experimental.Perform || !Experimental.PerformSettingTitles.Contains(i.Title)).Select(Placed).OrderBy(i => Array.IndexOf(Table.Order, i.Category))];
    }

    /// <summary>Gets the categories in order, each once.</summary>
    public static IReadOnlyList<string> Categories { get; } = [.. Items.Select(i => i.Category).Distinct()];

    /// <summary>Finds the settings that match a search: every word has to be in the category, the title, the description or the other words (any letter case).</summary>
    /// <param name="query">The words typed; empty gives every setting.</param>
    /// <returns>The matching settings in catalog order.</returns>
    public static IReadOnlyList<SettingItem> Search(string? query)
    {
        string[] words = (query ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return [.. Items.Where(i => words.All(w => i.Category.Contains(w, StringComparison.OrdinalIgnoreCase) || i.Words.Contains(w, StringComparison.OrdinalIgnoreCase)
            || i.Title.Contains(w, StringComparison.OrdinalIgnoreCase) || i.Description.Contains(w, StringComparison.OrdinalIgnoreCase)))];
    }
}

/// <summary>The lists the Assistant settings need when the window opens.</summary>
public static class AssistantSettingsLists
{
    /// <summary>The models Codex offered the last time, set by the window when it has them.</summary>
    public static IReadOnlyList<string> Known { get; set; } = [];

    /// <summary>The known models as choices (value and label the same).</summary>
    public static IReadOnlyList<(string Value, string Label)> Models() => [.. Known.Select(m => (m, m))];

    /// <summary>Asks the person to accept Claude's risk: false the missing sandbox, true the approving by the Studio. Without it nothing is accepted.</summary>
    public static Func<bool, bool>? AcknowledgeClaude { get; set; }

    /// <summary>Asks the person before Claude may use their browser.</summary>
    public static Func<bool>? AcknowledgeBrowser { get; set; }

    /// <summary>Asks the person once what live and bare metal mean (set by the window; without it live is refused and draft stays).</summary>
    public static Func<string, bool>? AcknowledgeLive { get; set; }
}
