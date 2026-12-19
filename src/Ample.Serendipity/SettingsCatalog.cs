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
    /// <summary>Gets or sets the colour theme (<see cref="StudioTheme.Neon"/> or <see cref="StudioTheme.Dark"/>); it applies at the next start.</summary>
    public string Theme { get; set; } = StudioTheme.Neon;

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

    /// <summary>Gets or sets the scheme of the mouse on the boards: <see cref="StudioScheme"/> or <see cref="WebScheme"/>.</summary>
    public string BoardScheme { get; set; } = StudioScheme;

    /// <summary>Gets whether the web scheme is chosen.</summary>
    public bool IsWeb => string.Equals(BoardScheme, WebScheme, StringComparison.Ordinal);

    /// <summary>Gets or sets how far a quantize in the piano roll moves a note towards the grid, in percent (10 to 100).</summary>
    public double QuantizeStrength { get; set; } = 100;

    /// <summary>Holds the values to known ones (a value from a file may be anything).</summary>
    public void Normalize()
    {
        BoardScheme = string.Equals(BoardScheme, WebScheme, StringComparison.Ordinal) ? WebScheme : StudioScheme;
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

    /// <summary>Gets or sets the listening volume (0 to 1): how loud the Studio plays, whatever the song's own levels are. The song and its master are not changed.</summary>
    public double ListenVolume { get; set; } = 1;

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

    /// <summary>Holds the volume inside its limits (a value from a file may be anything).</summary>
    public void Normalize()
    {
        ListenVolume = double.IsFinite(ListenVolume) ? Math.Clamp(ListenVolume, 0, 1) : 1;
        BackgroundBuildThreads = Math.Clamp(BackgroundBuildThreads, 0, MaxBackgroundThreads);
        WhenTooSlow = SlowChoices.Known(WhenTooSlow);
        StartBufferMs = Math.Clamp(StartBufferMs, 0, MaxStartBufferMs);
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
    /// <returns>The command that has the keys already (nothing was changed), or null when the keys were set.</returns>
    public StudioCommand? TrySet(string id, string keys)
    {
        Dictionary<string, string> before = new(Keys, StringComparer.Ordinal);
        Keys[id] = keys;
        Normalize();
        if (KeyMap.TryParse(KeyMap.KeysOf(Keys, id, Profile), out KeyChord chord))
        {
            foreach ((StudioCommand first, StudioCommand second, string text) in KeyMap.Conflicts(Keys, Profile))
            {
                if ((first.Id == id || second.Id == id) && text == chord.ToString())
                {
                    Keys = before;
                    return first.Id == id ? second : first;
                }
            }
        }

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

        foreach (string id in clean.Where(p => p.Value == KeyMap.DefaultFor(Profile, p.Key)).Select(p => p.Key).ToList()) clean.Remove(id);   // the default needs no line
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
    /// <summary>Gets the choices of a <see cref="SettingKind.Choice"/> setting (value and label), read when the window opens; null for the other kinds.</summary>
    public Func<IReadOnlyList<(string Value, string Label)>>? Choices { get; init; }

    /// <summary>Gets the command of a <see cref="SettingKind.Shortcut"/> setting; null for the other kinds.</summary>
    public string? CommandId { get; init; }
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
        Effort = Effort is "low" or "medium" or "high" ? Effort : string.Empty;
        Risk = KodaRisk.Normalize(Risk);
        if (!LiveAcknowledged) Risk = KodaRisk.Safe;   // a file cannot skip the acknowledgement
        KodaX = double.IsFinite(KodaX) ? Math.Clamp(KodaX, -20000, 0) : 0;
        KodaY = double.IsFinite(KodaY) ? Math.Clamp(KodaY, -20000, 0) : 0;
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
            "The colours of the Studio: AMPLE Neon (an 80s neon night, the default) or AMPLE Dark (the dark colours of Visual Studio). A change applies at the next start.",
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
        new("Appearance & layout", "Reopen the last song on start",
            "Open the project that was open when the Studio closed, with its tabs, the active one and where you were in each.", SettingKind.Toggle, 0, 0,
            s => s.Documents.ReopenLast, (s, v) => s.Documents.ReopenLast = (bool)v),
        new("Appearance & layout", "New songs open in",
            "The view a new song opens in: the block board or the code. A song that already exists opens as you left it.",
            SettingKind.Choice, 0, 0,
            s => s.Documents.NewSongView, (s, v) => { s.Documents.NewSongView = (string)v; s.Documents.Normalize(); })
        {
            Choices = () =>
            [
                (DocumentSettings.BlocksView, "Blocks"),
                (DocumentSettings.CodeView, "Code"),
            ],
        },
        new("Appearance & layout", "Preview tab on a single click",
            "A single click on a file in the Solution Explorer shows it in a preview tab (in italics) that the next click replaces; "
            + "a double click or an edit keeps it open.", SettingKind.Toggle, 0, 0,
            s => s.Documents.PreviewTab, (s, v) => s.Documents.PreviewTab = (bool)v),
        new("Controls", "Mouse in the editors",
            "How the mouse works on the block board, the arrangement and the piano roll: the Studio scheme (a drag on an empty spot selects, the middle or right button "
            + "moves the view) or the web scheme (a drag on an empty spot moves the view, Shift and drag selects). The wheel works the same in both; "
            + "in the piano roll the right button deletes a note, so there the middle button moves the view.",
            SettingKind.Choice, 0, 0,
            s => s.Controls.BoardScheme, (s, v) => { s.Controls.BoardScheme = (string)v; s.Controls.Normalize(); })
        {
            Choices = () =>
            [
                (ControlSettings.StudioScheme, "Studio: drag selects, middle or right button moves the view"),
                (ControlSettings.WebScheme, "Web: drag moves the view, Shift and drag selects"),
            ],
        },
        new("Controls", "Quantize strength",
            "How far Quantize (Ctrl+Q) in the piano roll moves a note towards the grid, in percent: 100 puts it on the grid, 50 half way.",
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
            Choices = () => [(string.Empty, "None (no headphone cue)"), .. AudioDevices.List().Select(d => (d.Id, d.Name))],
        },
        new("Audio & playback", "Background build threads",
            "How many blocks Pulse builds in the background at the same time (0: automatic, a quarter of the cores). "
            + "More threads finish sooner but make the window and the sound compete for the machine. A change applies at the next start.",
            SettingKind.Number, 0, 64,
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
            "The most look-ahead a live chain may have (presets 20, 50, 100, 250, 500, 1000, 2000, 4000; any value). "
            + "Over it, the blocks nearest the source play from their take until the rest fits. 0: no look-ahead live.",
            SettingKind.Number, FuseSettings.MinLatencyMs, FuseSettings.MaxLatencyMsLimit,
            s => s.Fuse.MaxLatencyMs, (s, v) => { s.Fuse.MaxLatencyMs = Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); s.Fuse.Normalize(); }),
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
                if (!s.Assistant.ClaudeAccepted) s.Assistant.ClaudeManualAccepted = false;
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
            "Ask: the assistant asks when it needs to, and only your answer allows it. Never: it is refused without a question. Take permissions back with View > Assistant permissions.",
            SettingKind.Choice, 0, 0,
            s => s.Assistant.WriteOutside, (s, v) => { s.Assistant.WriteOutside = (string)v; s.Assistant.Normalize(); })
        {
            Choices = () => [(AssistantSettings.OutsideAsk, "Ask me"), (AssistantSettings.OutsideNever, "Never")],
        },
        new("Assistant", "Koda's sign-in",
            "Koda can use a Codex account of its own, apart from the assistant. Sign it in with View > Sign Koda in. A change applies to the next question.",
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
        new("Shortcuts", "Key profile", "Which keys the Studio starts with. Your own keys below win over the profile.", SettingKind.Choice, 0, 0,
            s => s.Shortcuts.Profile, (s, v) => { s.Shortcuts.Profile = (string)v; s.Shortcuts.Normalize(); })
        {
            Choices = () => [.. KeyMap.Profiles.Select(p => (p.Id, p.Title))],
        },
        new("Shortcuts", "Reset all keys", "Gives every command the keys of the chosen profile again.", SettingKind.Action, 0, 0,
            _ => string.Empty, (s, _) => s.Shortcuts.ResetAll()),
        .. KeyMap.Commands.Select(command => new SettingItem(
            "Shortcuts", command.Title, "The keys of the chosen profile, or your own. Press the keys; Backspace for none.", SettingKind.Shortcut, 0, 0,
            s => KeyMap.KeysOf(s.Shortcuts.Keys, command.Id, s.Shortcuts.Profile),
            (s, v) => { s.Shortcuts.TrySet(command.Id, (string)v); })
        {
            CommandId = command.Id,
        }),
    ]);

    // a category is listed once, in the order it first appears, with its settings together
    // (a build without Perform does not list its settings)
    private static List<SettingItem> ByCategory(IEnumerable<SettingItem> given)
    {
        List<SettingItem> items = [.. given];
        AddPluginItems(items);
        return [.. items.Where(i => Experimental.Perform || !Experimental.PerformSettingTitles.Contains(i.Title)).GroupBy(i => i.Category).SelectMany(g => g)];
    }

    /// <summary>Gets the categories in order, each once.</summary>
    public static IReadOnlyList<string> Categories { get; } = [.. Items.Select(i => i.Category).Distinct()];

    /// <summary>Finds the settings that match a search: every word has to be in the category, the title or the description (any letter case).</summary>
    /// <param name="query">The words typed; empty gives every setting.</param>
    /// <returns>The matching settings in catalog order.</returns>
    public static IReadOnlyList<SettingItem> Search(string? query)
    {
        string[] words = (query ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return [.. Items.Where(i => words.All(w => i.Category.Contains(w, StringComparison.OrdinalIgnoreCase)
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
