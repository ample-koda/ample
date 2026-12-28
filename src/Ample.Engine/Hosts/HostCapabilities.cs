using Ample.Language;

namespace Ample.Engine.Hosts;

/// <summary>The programs that run AMPLE songs. Each one reads <see cref="HostCapabilities"/> to know what it offers.</summary>
public enum AmpleHost
{
    /// <summary>The native Studio (src/Ample.Serendipity): build, export, recording, MIDI devices.</summary>
    Studio,

    /// <summary>Pulse, the live engine inside the native Studio (FuseChainHost and the segment modes).</summary>
    Pulse,

    /// <summary>The server (src/Ample.Server) and the web Studio it serves.</summary>
    Server,

    /// <summary>Remix: the server's policy for untrusted projects (src/Ample.Server/Lite/LitePolicy.cs).</summary>
    Lite,

    /// <summary>The command line (src/Ample.Cli).</summary>
    Cli,

    /// <summary>The experimental Android app (mobile/): its build path, Pulse and Jam.</summary>
    Android,
}

/// <summary>How a host handles a capability.</summary>
public enum HostSupport
{
    /// <summary>The host does it as the native Studio does.</summary>
    Full,

    /// <summary>The host refuses a song that needs it, with <see cref="HostEntry.Reason"/>, before anything is built (or, in a scope, before that mode plays).</summary>
    Refused,

    /// <summary>The host does not run it live but plays the block's built take.</summary>
    PlaysTake,

    /// <summary>The host has no such feature; there is nothing to refuse because nothing offers it.</summary>
    Absent,
}

/// <summary>What one host does with one capability.</summary>
/// <param name="Support">How the host handles it.</param>
/// <param name="Reason">The text a refusal or a missing feature shows; empty for <see cref="HostSupport.Full"/>.</param>
/// <param name="Where">A repository path of the code that backs this entry (a drift test checks that it exists).</param>
public sealed record HostEntry(HostSupport Support, string Reason, string Where)
{
    /// <summary>Gets a limit of the entry that is not a refusal (where or when it works); empty when there is none.</summary>
    public string Note { get; init; } = string.Empty;
}

/// <summary>One capability that differs between hosts.</summary>
/// <param name="Id">A short stable id (<c>imports</c>, <c>plugin-blocks</c>).</param>
/// <param name="Title">What it is, as a label.</param>
/// <param name="Hosts">Per host what it does; a host that is not listed has no use for it.</param>
/// <param name="Uses">
/// Whether a block of a song needs this capability; null for a feature that is not tied to a block, or one the host's own planner checks
/// (the Jam entries: JamTree refuses a live branch with the reason of the matrix).
/// </param>
public sealed record HostCapability(string Id, string Title, IReadOnlyDictionary<AmpleHost, HostEntry> Hosts, Func<BlockNode, SpecData, bool>? Uses)
{
    /// <summary>Gets the play mode the capability is about (<see cref="HostCapabilities.PulseQuick"/>, <see cref="HostCapabilities.Jam"/>);
    /// null for every play and build.</summary>
    public string? Scope { get; init; }

    /// <summary>Gets the block types the capability is about, when it is a plain list of types.</summary>
    public IReadOnlySet<string>? Types { get; init; }

    /// <summary>The entry of a host, or null when the host has no use for it.</summary>
    /// <param name="host">The host.</param>
    /// <returns>The entry.</returns>
    public HostEntry? For(AmpleHost host) => Hosts.TryGetValue(host, out HostEntry? entry) ? entry : null;

    /// <summary>The reason a host gives, or an empty text when the host has no entry.</summary>
    /// <param name="host">The host.</param>
    /// <returns>The reason.</returns>
    public string ReasonFor(AmpleHost host) => For(host)?.Reason ?? string.Empty;
}

/// <summary>A block of a song that a host refuses.</summary>
/// <param name="Capability">The capability id.</param>
/// <param name="Block">The block name.</param>
/// <param name="Type">The block type.</param>
/// <param name="Reason">The reason from the matrix.</param>
public sealed record HostRefusal(string Capability, string Block, string Type, string Reason);

/// <summary>
/// The capability matrix (issue 2598): what each host supports and what it does instead. One table for every host, so that a host that gains or loses
/// a capability changes this file and its drift tests, never only its own code. Song checks go through <see cref="Refusals"/>.
/// </summary>
public static class HostCapabilities
{
    /// <summary>The scope of the entries about Pulse quick (a song plays from its first segment, approximately).</summary>
    public const string PulseQuick = "pulse-quick";

    /// <summary>The scope of the entries about every Pulse mode (exact, dynamic and quick: the segment planner has no twin for them).</summary>
    public const string Pulse = "pulse";

    /// <summary>The scope of the entries about Jam (the live tree on Android, Pulse's live chains in the Studio).</summary>
    public const string Jam = "jam";

    // the file where Android refuses (SongPlayer.MakeAloneAsync), and the file where its Jam refuses a branch
    private const string Player = "mobile/Ample.Mobile.Core/SongPlayer.cs";
    private const string JamTree = "mobile/Ample.Studio.Shared/JamTree.cs";
    private const string Lite = "src/Ample.Server/Lite/LitePolicy.cs";

    /// <summary>The block types that play an audio file named by their <c>file</c> parameter.</summary>
    public static IReadOnlySet<string> AudioFileBlockTypes { get; } =
        new HashSet<string>(StringComparer.Ordinal) { "import-audio", "sampler", "convolution", "ambience" };

    /// <summary>The audio file extensions that are decoded with ffmpeg (<c>AudioFile.ReadWav</c> reads only WAV itself).</summary>
    public static IReadOnlySet<string> CompressedAudio { get; } =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".mp3", ".ogg", ".flac", ".m4a", ".aac", ".aif", ".aiff", ".opus", ".wma" };

    /// <summary>Gets every capability, in a fixed order.</summary>
    public static IReadOnlyList<HostCapability> All { get; } = Make();

    /// <summary>A capability by id.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The capability.</returns>
    /// <exception cref="KeyNotFoundException">No capability has this id.</exception>
    public static HostCapability Get(string id) => All.FirstOrDefault(c => c.Id == id) ?? throw new KeyNotFoundException("No host capability " + id);

    /// <summary>
    /// The blocks of a song that a host refuses, with the reason from the matrix. Disabled and skipped blocks are not counted. Only the entries of
    /// <paramref name="scope"/> count: null for every play and build, <see cref="Pulse"/> for every Pulse mode, <see cref="PulseQuick"/> for what that
    /// mode refuses on top (with the <see cref="Pulse"/> entries).
    /// </summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="host">The host.</param>
    /// <param name="scope">The play mode, or null.</param>
    /// <returns>The refusals, in block order; empty when the host plays the song.</returns>
    public static IReadOnlyList<HostRefusal> Refusals(AmpleDocument doc, SpecData spec, AmpleHost host, string? scope = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        List<HostRefusal> found = [];
        foreach (BlockNode block in doc.Blocks)
        {
            if (block.Skipped || block.Flags.Contains("disabled")) continue;
            foreach (HostCapability capability in All)
            {
                bool inScope = capability.Scope == scope || (scope == PulseQuick && capability.Scope == Pulse);
                if (!inScope || capability.Uses is null || capability.For(host) is not { Support: HostSupport.Refused } entry) continue;
                if (capability.Uses(block, spec)) found.Add(new HostRefusal(capability.Id, block.Name, block.Type, entry.Reason));
            }
        }

        return found;
    }

    /// <summary>Whether a host refuses a block of this type with no parameters (a check per template, as a policy that knows only the type makes it).</summary>
    /// <param name="type">The block type.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="host">The host.</param>
    /// <param name="where">Only the entries backed by this file; null for all.</param>
    /// <returns>The capability that refuses it, or null.</returns>
    public static HostCapability? RefusesType(string type, SpecData spec, AmpleHost host, string? where = null)
    {
        BlockNode block = new() { Type = type, Name = type };
        return All.FirstOrDefault(c => c.Scope is null && c.Uses is not null && c.For(host) is { Support: HostSupport.Refused } entry
            && (where is null || entry.Where == where) && c.Uses(block, spec));
    }

    /// <summary>The line a host shows for its refusals: each reason once, with the blocks it is about.</summary>
    /// <param name="refusals">The refusals.</param>
    /// <returns>The line; empty when there are none.</returns>
    public static string RefusalText(IReadOnlyList<HostRefusal> refusals)
    {
        ArgumentNullException.ThrowIfNull(refusals);
        return string.Join("; ", refusals.GroupBy(r => r.Reason).Select(g => $"{g.Key} ({string.Join(", ", g.Select(r => r.Block).Distinct())})"));
    }

    /// <summary>Whether a block's template names a plugin (<see cref="TemplateSpec.Plugin"/>).</summary>
    /// <param name="block">The block.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>True when it does.</returns>
    public static bool NeedsPlugin(BlockNode block, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(spec);
        return spec.Templates.TryGetValue(block.Type, out TemplateSpec? template) && template.Plugin is not null;
    }

    /// <summary>Whether a block plays an audio file that is not WAV (its <c>file</c> parameter names a compressed format). Pack files are WAV.</summary>
    /// <param name="block">The block.</param>
    /// <param name="spec">The language data (unused; the signature of <see cref="HostCapability.Uses"/>).</param>
    /// <returns>True when it does.</returns>
    public static bool ReadsCompressedAudio(BlockNode block, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!AudioFileBlockTypes.Contains(block.Type)) return false;
        string? file = block.Parameters.FirstOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"');
        if (string.IsNullOrEmpty(file) || file.StartsWith("pack:", StringComparison.Ordinal)) return false;
        return CompressedAudio.Contains(Path.GetExtension(file));
    }

    private static HostEntry Full(string where) => new(HostSupport.Full, string.Empty, where);

    private static HostEntry Refused(string reason, string where) => new(HostSupport.Refused, reason, where);

    private static HostEntry Absent(string reason, string where) => new(HostSupport.Absent, reason, where);

    private static HostEntry Take(string where) => new(HostSupport.PlaysTake, "Plays the take", where);

    // a capability about a plain list of block types
    private static HostCapability Typed(
        string id, string title, string[] types, Dictionary<AmpleHost, HostEntry> hosts, string? scope = null, bool check = true, Func<BlockNode, bool>? uses = null)
    {
        HashSet<string> set = new(types, StringComparer.Ordinal);
        Func<BlockNode, SpecData, bool>? test = check ? (block, _) => set.Contains(block.Type) && (uses is null || uses(block)) : null;
        return new HostCapability(id, title, hosts, test) { Types = set, Scope = scope };
    }

    // whether the streaming twins have no live form for the block with its written values (StreamingEffects.Create, as the planner asks)
    private static bool HasNoTwin(BlockNode block) =>
        Ample.Audio.Streaming.StreamingEffects.Create(block.Type, name => block.Parameters.FirstOrDefault(p => p.Name == name)?.Value ?? string.Empty, 44100, 2) is null;

    private static List<HostCapability> Make() =>
    [
        // import-amplet (#2602, Pulse #2653): the song it plays is built on its own, which the Android app does not do
        new("imports", "Imported songs (import-amplet)", new Dictionary<AmpleHost, HostEntry>
        {
            [AmpleHost.Studio] = Full("src/Ample.Engine/Engine/BuildEngine.cs"),
            [AmpleHost.Pulse] = Full("src/Ample.Serendipity/Playback/FuseChain.cs"),
            [AmpleHost.Server] = Full("src/Ample.Engine/Engine/BuildEngine.cs"),
            [AmpleHost.Cli] = Full("src/Ample.Engine/Engine/BuildEngine.cs"),
            [AmpleHost.Android] = Refused("No imports on Android", Player),
        }, (block, _) => block.Type == "import-amplet"),

        // the blocks whose template names a plugin. Pulse plays their take (FuseReasons.Of; PlaybackCapabilities gives them no live strategy);
        // Remix refuses them by policy. Before this table the Android build skipped them (AMP5251) and the song played without them
        new("plugin-blocks", "Blocks that need a plugin", new Dictionary<AmpleHost, HostEntry>
        {
            [AmpleHost.Studio] = Full("src/Ample.Plugins/PluginRenderer.cs"),
            [AmpleHost.Pulse] = Take("src/Ample.Serendipity/Playback/FuseReasons.cs"),
            [AmpleHost.Server] = Full("src/Ample.Plugins/PluginRenderer.cs"),
            [AmpleHost.Lite] = Refused("No plugins on Remix", Lite),
            [AmpleHost.Cli] = Full("src/Ample.Plugins/PluginRenderer.cs"),
            [AmpleHost.Android] = Refused("No plugins on Android", Player),
        }, NeedsPlugin),

        // an installed instrument plugin (PluginInstrumentRenderer routes it to the host of the program); Remix refuses it by policy
        Typed("plugin-instruments", "Installed instrument plugins", ["plugin-instrument"], new Dictionary<AmpleHost, HostEntry>
        {
            [AmpleHost.Studio] = Full("src/Ample.Audio/Engine/PluginInstrumentRenderer.cs"),
            [AmpleHost.Pulse] = Take("src/Ample.Serendipity/Playback/PlaybackCapabilities.cs"),
            [AmpleHost.Server] = Full("src/Ample.Audio/Engine/PluginInstrumentRenderer.cs"),
            [AmpleHost.Lite] = Refused("No plugin instruments on Remix", "src/Ample.Server/Lite/LitePolicy.Plugins.cs"),
            [AmpleHost.Cli] = Full("src/Ample.Audio/Engine/PluginInstrumentRenderer.cs"),
            [AmpleHost.Android] = Refused("No plugins on Android", Player),
        }),

        // the text blocks that drive the AI voices: built in everywhere, and refused by Remix's policy with the AI blocks
        Typed("ai-text-blocks", "Lyrics and mood scenes", ["lyrics", "mood-scene"], new Dictionary<AmpleHost, HostEntry>
        {
            [AmpleHost.Studio] = Full("src/Ample.Audio/Engine/Renderers.cs"),
            [AmpleHost.Pulse] = Full("src/Ample.Serendipity/Playback/PlaybackCapabilities.cs"),
            [AmpleHost.Server] = Full("src/Ample.Audio/Engine/Renderers.cs"),
            [AmpleHost.Lite] = Refused("No AI blocks on Remix", Lite),
            [AmpleHost.Cli] = Full("src/Ample.Audio/Engine/Renderers.cs"),
            [AmpleHost.Android] = Full("src/Ample.Audio/Engine/Renderers.cs"),
        }),

        // AudioFile.ReadWav decodes everything but WAV with ffmpeg, which Android does not have (plan/android/PLAN.md 7.1)
        new("compressed-audio", "Audio files other than WAV (ffmpeg)", new Dictionary<AmpleHost, HostEntry>
        {
            [AmpleHost.Studio] = Full("src/Ample.Audio/Engine/AudioFile.cs"),
            [AmpleHost.Pulse] = Full("src/Ample.Audio/Engine/AudioFile.cs"),
            [AmpleHost.Server] = Full("src/Ample.Audio/Engine/AudioFile.cs"),
            [AmpleHost.Cli] = Full("src/Ample.Audio/Engine/AudioFile.cs"),
            [AmpleHost.Android] = Refused("No ffmpeg on Android: WAV files only", Player),
        }, ReadsCompressedAudio),

        new("mp3-export", "Export as mp3 or flac", new Dictionary<AmpleHost, HostEntry>
        {
            [AmpleHost.Studio] = Full("src/Ample.Serendipity/ExportEncoders.cs"),
            [AmpleHost.Server] = Full("src/Ample.Server/ProjectExports.cs"),
            [AmpleHost.Cli] = Full("src/Ample.Cli/BuildCommands.cs"),
            [AmpleHost.Android] = Absent("No mp3 export on Android", "plan/android/PLAN.md"),
        }, null),

        // the web Studio records in the browser (getUserMedia) and uploads the take as a WAV; browsers allow the microphone only on a
        // secure page, so a server reached over plain http from another machine has no recording
        new("recording", "Audio recording", new Dictionary<AmpleHost, HostEntry>
        {
            [AmpleHost.Studio] = Full("src/Ample.Serendipity/Playback/AudioRecorder.cs"),
            [AmpleHost.Server] = Full("web/app/recorder.js") with { Note = "In the browser, on localhost or HTTPS only" },
            [AmpleHost.Cli] = Absent("No recording on the command line", "src/Ample.Cli/Program.cs"),
            [AmpleHost.Android] = Absent("No recording on Android", "plan/android/PLAN.md"),
        }, null),

        new("midi-devices", "MIDI devices", new Dictionary<AmpleHost, HostEntry>
        {
            [AmpleHost.Studio] = Full("src/Ample.Serendipity/MidiLive/WindowsMidiInput.cs"),
            [AmpleHost.Cli] = Absent("No MIDI devices on the command line", "src/Ample.Cli/Program.cs"),
            [AmpleHost.Android] = Absent("No MIDI devices on Android", "plan/android/PLAN.md"),
        }, null),

        new("soundfonts", "SoundFonts (SF2) and the General MIDI pack", new Dictionary<AmpleHost, HostEntry>
        {
            [AmpleHost.Studio] = Full("src/Ample.Audio/Instruments/Sf2Reader.cs"),
            [AmpleHost.Pulse] = Full("src/Ample.Audio/Instruments/Sf2Reader.cs"),
            [AmpleHost.Server] = Full("src/Ample.Server/SoundFontSubsets.cs"),
            [AmpleHost.Cli] = Full("src/Ample.Cli/MidiCommands.cs"),
            [AmpleHost.Android] = Full("mobile/Ample.Mobile.Core/GmPack.cs"),
        }, null),

        // Flite is a C# port (src/Ample.Speech/Flite): no native library, so it runs on every host
        new("speech", "Speech (Flite)", new Dictionary<AmpleHost, HostEntry>
        {
            [AmpleHost.Studio] = Full("src/Ample.Audio/Engine/SpeechRenderer.cs"),
            [AmpleHost.Server] = Full("src/Ample.Audio/Engine/SpeechRenderer.cs"),
            [AmpleHost.Cli] = Full("src/Ample.Audio/Engine/SpeechRenderer.cs"),
            [AmpleHost.Android] = Full("mobile/Ample.Mobile.Core/voice-demo.amplet"),
        }, null),

        // live and equal to the build in Jam and in Pulse exact, also per lane (TrackerPlaysTests in mobile); a module with plugins plays its take
        Typed("tracker", "Tracker modules, live", ["tracker"], new Dictionary<AmpleHost, HostEntry>
        {
            [AmpleHost.Studio] = Full("src/Ample.Audio/Streaming/StreamingInstruments.cs"),
            [AmpleHost.Pulse] = Full("src/Ample.Audio/Streaming/StreamingInstruments.cs"),
            [AmpleHost.Server] = Full("src/Ample.Engine/Engine/BuildEngine.cs"),
            [AmpleHost.Cli] = Full("src/Ample.Engine/Engine/BuildEngine.cs"),
            [AmpleHost.Android] = Full("src/Ample.Audio/Streaming/StreamingInstruments.cs"),
        }),

        new("clear-build", "Clear the takes of a song", new Dictionary<AmpleHost, HostEntry>
        {
            [AmpleHost.Studio] = Full("src/Ample.Serendipity/StudioSession.SongCache.cs"),
            [AmpleHost.Android] = Full("mobile/Ample.Mobile.Core/SongPlayer.Clear.cs"),
        }, null),

        // voices with no live twin: Pulse quick starts from approximations, so on Android they would be silent; the song is built instead
        Typed("quick-voices", "Voices in Pulse quick", ["miauw", "speech", "choir", "voice-clone"], new Dictionary<AmpleHost, HostEntry>
        {
            [AmpleHost.Pulse] = Take("src/Ample.Serendipity/Playback/PlaybackCapabilities.cs"),
            [AmpleHost.Android] = Refused("No voices in Pulse quick", Player),
        }, PulseQuick),

        // the segment planner (src/Ample.Engine/Segments) has no twin for these (no twin for normalize): on Android Pulse exact and dynamic
        // fail on them, and the song is built. Only a block the twins refuse counts: a normalize with enabled off passes its input on live.
        // Pulse quick refuses them too (its approximation was not the song). Desktop Pulse not checked
        Typed("pulse-measured", "Normalize and denoise in Pulse", ["normalize", "denoise"], new Dictionary<AmpleHost, HostEntry>
        {
            [AmpleHost.Android] = Refused("No normalize or denoise in Pulse", Player),
        }, Pulse, uses: HasNoTwin),

        // what JamTree does not put together (FuseChainHost does): Android's Jam refuses the song and Pulse dynamic plays it
        Typed("jam-keys", "Key inputs (sidechain) live", [], new Dictionary<AmpleHost, HostEntry>
        {
            [AmpleHost.Pulse] = Full("src/Ample.Serendipity/Playback/FuseChain.cs"),
            [AmpleHost.Android] = Refused("No key inputs in Jam", JamTree),
        }, Jam, check: false),
        Typed("jam-sends", "Sends live", ["send"], new Dictionary<AmpleHost, HostEntry>
        {
            [AmpleHost.Pulse] = Full("src/Ample.Serendipity/FuseChainHost.cs"),
            [AmpleHost.Android] = Refused("No sends in Jam", JamTree),
        }, Jam, check: false),
        Typed("jam-measured", "Effects measured on a take, live", ["normalize", "denoise", "vocoder", "convolution"], new Dictionary<AmpleHost, HostEntry>
        {
            [AmpleHost.Pulse] = Full("src/Ample.Serendipity/FuseChainHost.cs"),
            [AmpleHost.Android] = Refused("No measured effects in Jam", JamTree),
        }, Jam, check: false),
        Typed("jam-twins", "Blocks without a live form", [], new Dictionary<AmpleHost, HostEntry>
        {
            [AmpleHost.Pulse] = Take("src/Ample.Serendipity/Playback/FuseChain.cs"),
            [AmpleHost.Android] = Refused("No live form in Jam", JamTree),
        }, Jam, check: false),
    ];
}
