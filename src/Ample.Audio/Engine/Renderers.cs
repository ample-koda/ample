using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Ample.Audio.Midi;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>Where the sound of an input starts in the range that is rendered, when the input is the sound as it was made and not padded to the range: the mixer adds only the frames that overlap (issue 294).</summary>
/// <param name="OffsetSamples">The sample of the range where the first sample of the input is (negative when the input started before the range).</param>
public sealed record InputPlacement(long OffsetSamples);

/// <summary>What a renderer is asked to make.</summary>
/// <param name="Block">The block.</param>
/// <param name="Template">Its template.</param>
/// <param name="SampleRate">Sample rate.</param>
/// <param name="SamplesPerBar">Samples in one bar.</param>
/// <param name="FirstBar">First bar rendered (1-based).</param>
/// <param name="BarCount">Number of bars rendered.</param>
/// <param name="ActiveBars">The absolute bars in which the block sounds.</param>
/// <param name="Inputs">Content of each connected input by input name.</param>
/// <param name="Seed">The seed of the block.</param>
/// <param name="ProjectRoot">The project folder (where sample folders are).</param>
/// <param name="Report">Called by a renderer that wants to show how far it is (null when nobody listens).</param>
/// <param name="Settings">The settings of this song for the renderer's plugin (name to text as written in the song), or null.</param>
public sealed record RenderRequest(BlockNode Block, TemplateSpec Template, int SampleRate, int SamplesPerBar, int FirstBar, int BarCount, IReadOnlySet<int> ActiveBars, IReadOnlyDictionary<string, byte[]> Inputs, ulong Seed, string ProjectRoot, Action<ProgressReport>? Report = null, IReadOnlyDictionary<string, string>? Settings = null)
{
    private readonly int samplesPerBar = SamplesPerBar;
    private readonly double beatsPerBar = 4.0;

    /// <summary>Gets the samples in one bar. In a song with later tempos or meters there is no such number: a block that asks for it is refused (AMP5820).</summary>
    public int SamplesPerBar
    {
        get => samplesPerBar > 0 || Span is null ? samplesPerBar : throw RenderClock.Refused(Block);
        init => samplesPerBar = value;
    }

    /// <summary>Gets the bars of the block on the clock of a song with later tempos or meters, or null in a song with one tempo and one meter.</summary>
    public SongSpan? Span { get; init; }

    /// <summary>
    /// Gets the frames of the song before bar 1 of the block: where its take lies on the clock of the song. 0 for a block that starts with the song and for a request that does not know
    /// (a live block played by hand). A free phase counts from the song with it (<see cref="FreePhase"/>).
    /// </summary>
    public long SongOrigin { get; init; }

    /// <summary>The frame of the song a free phase counts from at the start of the take: its place in the song, or with <c>free-phase ample-legacy-v0.3.2</c> the start of the block.</summary>
    /// <param name="own">The frame the count started at before ample 4 (the start of the take, from the first bar the request has).</param>
    /// <returns>The frame.</returns>
    public long FreeStart(long own) => FreePhase.Word.IsLegacy(Block) ? own : own + SongOrigin;

    /// <summary>Whether the free LFOs that follow the tempo count on the clock of the song (<see cref="RenderClock.OnClock"/>).</summary>
    public bool FreeOnSong => SongOrigin != 0 && !FreePhase.Word.IsLegacy(Block);

    /// <summary>The first frame of a bar of the block, whatever form the request has.</summary>
    /// <param name="bar">From <see cref="FirstBar"/> in a song with one tempo; from 1 on the clock of a song with more.</param>
    /// <returns>The frame in the take.</returns>
    public long BarStart(int bar) => Span is { } span ? span.Clock.BarStart(bar) : (long)(bar - FirstBar) * SamplesPerBar;

    /// <summary>The length of a bar of the block in quarter notes, whatever form the request has.</summary>
    /// <param name="bar">The bar.</param>
    /// <returns>4 in 4/4.</returns>
    public double BeatsOf(int bar) => Span is { } span ? span.Clock.BeatsInBar(bar) : BeatsPerBar;

    /// <summary>
    /// A frame of the song on a clock that never changes its tempo: what a phase that follows the song counts on. In a song with one tempo it is the frame itself; with
    /// more it is the frame at which the same number of quarter notes has passed at the tempo of <see cref="SamplesPerBar"/> and <see cref="BeatsPerBar"/>.
    /// </summary>
    /// <param name="frame">The frame from the start of the block.</param>
    /// <returns>The frame, with a fraction in a song with more tempos.</returns>
    public double Steady(long frame) => Span is { } span ? span.Clock.QuartersAt(frame) * SamplesPerBar / BeatsPerBar : frame;

    /// <summary>Gets the samples of the first bar of the block: what a length written in bars or beats (a crossfade, an offset) is counted in.</summary>
    public int BaseBar => Span is { } span ? span.Clock.BarFrames(1) : SamplesPerBar;

    /// <summary>Gets the tempo the block starts in: what a note value that keeps one length (a sample fitted to a bar) is counted with.</summary>
    public double BaseTempo => Span is { } span ? span.Clock.TempoAt(0) : SampleRate * 60.0 * BeatsPerBar / SamplesPerBar;

    /// <summary>Gets the quarter notes of the first bar of the block.</summary>
    public double BaseBeats => Span is { } span ? span.Clock.BeatsInBar(1) : BeatsPerBar;

    /// <summary>Gets the inputs that are not padded to the range but start somewhere in it (input name to place), or null when every input is as long as the range.</summary>
    public IReadOnlyDictionary<string, InputPlacement>? Placements { get; init; }

    /// <summary>Gets the length of a bar in quarter notes: 4 in 4/4 (the default), 3 in 3/4 or 6/8, 5 in 5/4. The beat positions of notes are in quarter notes.</summary>
    public double BeatsPerBar
    {
        get => beatsPerBar > 0 || Span is null ? beatsPerBar : throw RenderClock.Refused(Block);
        init => beatsPerBar = value;
    }

    /// <summary>Gets the AMPLE version the song is written for (<c>ample N</c>): a renderer whose reading changed plays the old one for an older song (owner, 2026-12-07).</summary>
    public int AmpleVersion { get; init; } = Ample.Language.AmpleVersions.Current;

    /// <summary>Gets the version whose take rule the block follows: <see cref="AmpleVersion"/>, or ample 3 when it says <c>takes ample-legacy-v0.3.0</c>.</summary>
    public int FloatRuleVersion => Ample.Language.AmpleVersions.FloatRuleVersion(Block, AmpleVersion);

    /// <summary>Gets a value indicating whether the song asks for float takes (<c>takes float</c>, <see cref="FloatTake.Makes(string, bool, FloatMode)"/>).</summary>
    public bool FloatTakes { get; init; }

    /// <summary>Gets what stops the render: a renderer that adds up notes sets it to its token, and what adds a note into the take looks at it.</summary>
    public CancellationToken Stop { get; init; }

    /// <summary>Gets how many threads the render may use for the notes of this block (the wish of the build); the take is the same for every number.</summary>
    public int Threads { get; init; } = 1;

    /// <summary>Gets a value indicating whether every block with a float path keeps float takes (ample 3 without <c>takes 16</c>).</summary>
    public bool FloatAll { get; init; }

    /// <summary>Gets the take mode of the song (<see cref="TakePrecision.ModeOf"/>).</summary>
    public FloatMode FloatMode => TakePrecision.BlockMode(TakePrecision.ModeOf(FloatTakes, FloatAll), Block.Parameters.FirstOrDefault(p => p.Name == "takes")?.Value);

    /// <summary>Gets the length of a bar in samples before it is rounded to whole samples (<see cref="SamplesPerBar"/>), or 0 when the caller does not give it.</summary>
    public double ExactSamplesPerBar { get; init; }
    /// <summary>Gets the length of a bar in quarter notes as a decimal, for the renderers that count in decimals.</summary>
    public decimal BeatsPerBarDecimal => (decimal)BeatsPerBar;
    /// <summary>Gets the AMPLE root passed to the server, when the request came through a server.</summary>
    public string? AmpleRoot { get; init; }
    /// <summary>Gets the folder of the song file, when the build knows it (only for the AMP5350 text, ProjectFileMessages).</summary>
    public string? SongFolder { get; init; }
    /// <summary>Gets whether an error may name folders of this machine (the CLI and the Studio; Lite and a server others reach leave it off).</summary>
    public bool ShowProjectPaths { get; init; }
    /// <summary>Bypasses remote renderer caches for this block and refreshes them after a successful render.</summary>
    public bool ForceRender { get; init; }
    /// <summary>Gets event automation attached by the MIDI block or generated MIDI module, when present.</summary>
    public IReadOnlyList<MidiPerformanceEvent>? PerformanceEvents { get; init; }
    /// <summary>Gets the module source PPQ for exact-tick notes, or zero when notes already use the song timeline.</summary>
    public int MidiPpq { get; init; }
    /// <summary>Gets the original module tempo map for mapping exact source ticks onto output samples.</summary>
    public IReadOnlyList<SmfTempo>? MidiTempoMap { get; init; }
    /// <summary>Gets which channel of stereo sample files a sample renderer plays: 0 the mono mix (default), 1 the left channel, 2 the right channel (A02: a stereo set is rendered once per channel).</summary>
    public int SampleChannel { get; init; }
    /// <summary>Gets an object that learns whether a sample set with stereo files was loaded.</summary>
    public StereoProbe? Probe { get; init; }
    /// <summary>Gets the drum-voice blocks of the song by name (a drums block or a drum-voice block can start from their voices), or null.</summary>
    public IReadOnlyDictionary<string, BlockNode>? Blocks { get; init; }

    /// <summary>Gets what plays a synth block at one note for a drum lane: (block name, MIDI note, frames) to the 16-bit samples, or null when the block is not there; set for drums blocks.</summary>
    public Func<string, int, int, short[]?>? SynthSound { get; init; }

    /// <summary>Gets the outputs that the song reads, or null for all of them: a renderer with many outputs (a tracker with lanes) makes no other. They are part of the plan.</summary>
    public IReadOnlySet<string>? WantedOutputs { get; init; }

    /// <summary>Gets which side a sampler 2.0 pan pass makes: 0 none, 1 the left output, 2 the right output.</summary>
    public int PanSide { get; init; }
}

/// <summary>Set by <see cref="SampleSet.Load(string, string?, string, int, int, bool, bool, ProjectFileWhere?, SfzKeyReading)"/> users when a stereo sample file was loaded during a render.</summary>
public sealed class StereoProbe
{
    /// <summary>Gets or sets a value indicating whether a stereo sample file was loaded.</summary>
    public bool Seen { get; set; }
}

/// <summary>A bounded MIDI channel event mapped onto the output sample timeline.</summary>
public sealed record MidiPerformanceEvent(int Sample, SmfEventKind Kind, int Channel, int Data1, int Data2);


/// <summary>A renderer that reads settings from the song (the settings line, keys written as <c>key.name</c>). Its settings are part of the plan, so changing one makes a new take.</summary>
public interface IConfigurableRenderer
{
    /// <summary>Gets the key before the dot in the settings line (the plugin id).</summary>
    string SettingsKey { get; }
}

/// <summary>The renderer that makes one block and the song settings it overrides (names without the plugin prefix).</summary>
/// <param name="Renderer">The renderer for this block.</param>
/// <param name="Overrides">Settings that win over the song's own for this block (for example the model a block asked for).</param>
public sealed record RoutedRenderer(IBlockRenderer Renderer, IReadOnlyDictionary<string, string> Overrides);

/// <summary>What a router may need to know about the build that asks it for a renderer.</summary>
public static class RouterContext
{
    /// <summary>Gets the folder of the project that is being built on this thread, set by the build just before it asks a router for a renderer.</summary>
    public static AsyncLocal<string?> ProjectRoot { get; } = new();
}

/// <summary>A renderer that chooses, per block, which renderer makes it (the <c>engine</c> parameter of the ACE blocks). The build asks before it makes the plan, so the choice is part of the plan identity.</summary>
public interface IBlockRouter
{
    /// <summary>Gets the renderer for a block.</summary>
    /// <param name="block">The block.</param>
    /// <param name="songSettings">The song's settings for this renderer's plugin (names without the prefix).</param>
    /// <exception cref="Ample.Core.Abstractions.AmpleException">AMP5383 when the engine of the block is not valid, AMP5380 when it asks for Faer without a connection.</exception>
    RoutedRenderer RendererFor(BlockNode block, IReadOnlyDictionary<string, string> songSettings);
}

/// <summary>How far a block is: the whole (0 to 1) and optionally one named sub-step with its own 0 to 1 (null means busy, but the renderer cannot say how far).</summary>
/// <param name="Fraction">The progress of the whole block from 0 to 1, or null to leave it as it was.</param>
/// <param name="Step">The name of a sub-step, or null.</param>
/// <param name="StepFraction">The progress of that sub-step from 0 to 1, or null when it is busy without a known end.</param>
public sealed record ProgressReport(double? Fraction, string? Step = null, double? StepFraction = null);

/// <summary>A rendered output.</summary>
/// <param name="Role">The output port name (for example <c>audio</c> or <c>notes</c>).</param>
/// <param name="Data">The content.</param>
public sealed record RenderOutput(string Role, byte[] Data)
{
    /// <summary>Gets the renderer's resolved recipe and provenance, retained with the take.</summary>
    public string? MetadataJson { get; init; }
}

/// <summary>
/// An optional extra of a renderer whose output has a length of its own (speech): it says how long an unplaced block lasts before anything is rendered,
/// so the build can give the block that many bars instead of the default of 8. The answer must come from the same plan that the render uses.
/// </summary>
public interface IBlockDurationPlanner
{
    /// <summary>
    /// Gets the duration of the block in samples at <paramref name="sampleRate"/>, or null when the block has no length of its own (the build then uses its
    /// ordinary rules). It must be pure and cheap: it runs before the build, for every unplaced block of this type. It may throw <see cref="AmpleException"/>
    /// for input it cannot plan; the build then also uses its ordinary rules and the render reports the problem.
    /// </summary>
    /// <param name="block">The unplaced block.</param>
    /// <param name="blockTemplate">The template of the block type.</param>
    /// <param name="sampleRate">The sample rate that the duration is counted at.</param>
    /// <param name="songVersion">The version of the song (<c>ample N</c>), for the maths of the block (<see cref="SampleMath.Of(BlockNode, int)"/>, #2519).</param>
    long? PlannedSamples(BlockNode block, TemplateSpec blockTemplate, int sampleRate, int songVersion);
}

/// <summary>Makes the outputs of one block type. Built-in renderers are pure and bit-reproducible; plugin renderers arrive in chunk 60.</summary>
public interface IBlockRenderer
{
    /// <summary>Gets the block type this renderer handles.</summary>
    string BlockType { get; }

    /// <summary>Gets the renderer id stored in plans.</summary>
    string Id { get; }

    /// <summary>Gets the renderer version stored in plans.</summary>
    string Version { get; }

    /// <summary>Gets the determinism claim: <c>exact</c> (same input, same bytes everywhere), <c>machine-exact</c> (same bytes on the same machine and toolprint) or <c>unverified</c>.</summary>
    string Determinism => "exact";

    /// <summary>Gets the toolprint (what produced the result: engine, plugin, model hashes, coarse hardware class) as JSON text; it becomes part of the plan.</summary>
    string ToolprintJson => JsonSerializer.Serialize(new { engine = "ample-builtin", dsp = "integer" });

    /// <summary>Renders the block.</summary>
    ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken);
}

/// <summary>The built-in deterministic renderers.</summary>
public static partial class BuiltInRenderers
{
    /// <summary>The frames the mixer and the bus add up at a time (plan D step 10): the scratch of a mix is this many frames, whatever the song's length.</summary>
    internal const int MixChunkFrames = 1 << 16;

    internal static IReadOnlyList<(int Bar, int Pitch, long Beat, long Length, int Velocity, int Channel, int Bank, int Program)> MapMidiTempoNotes(RenderRequest request, SmfFile file, IReadOnlyList<(long StartTick, long EndTick, int Pitch, int Velocity, int Channel, int Bank, int Program)> notes, int ppq, List<string> warnings, HashSet<(int Bar, int Pitch, int Channel)>? ties = null) => Midi.MapTempoNotes(request, file, notes, ppq, warnings, ties);
    internal static void ApplyMidiControllerGain(short[] samples, IReadOnlyList<(int Sample, int Controller, int Value)> events) => Midi.ApplyControllerGain(samples, events);

    /// <summary>Gets all built-in renderers, including SF2 General MIDI instruments.</summary>
    public static IReadOnlyList<IBlockRenderer> All { get; } =
    [
        new MidiClip(), new Midi(), new MidiRender(), new Drums(), new Bass(),
        new Piano(), new SampledInstruments.Guitar(), new SampledInstruments.Gm(), new MachineExactRenderer(new SampledInstruments.Gm()),
        new MachineExactRenderer(new MidiRender()), new Mixer("mixer"), new Mixer("bus"), new Master(),
        new Group(), new Lyrics(), new MoodScene(), new SplitterRenderer(), new SynthRenderer(), new DelayLlamaRenderer(), new MiauwRenderer(),
        new SpeechRenderer(), new ImportAudioRenderer(), new ImportAmpletRenderer(),
        new RegionMergeRenderer(),new OneShotSamplerRenderer(), new MdaPianoRenderer(), new MdaEPianoRenderer(), new MdaDX10Renderer(), new OplRenderer(),
        new MacroRenderer(), new ModalRenderer(), new PhysicalRenderer(), new SendRenderer(),
        new FadeRenderer(), new CrossfadeRenderer(), new SequencerRenderer(), new Tracker.TrackerRenderer(), new DrumVoiceRenderer(), .. MidiEffects.All, .. AudioEffects.All,
        .. ExtraEffects.All, .. ControlBlocks.All, .. TrimBlock.All, .. SilenceBlock.All, .. ClickBlock.All, .. Extended()];

    // the renderers this build adds (none in a build without them)
    private static List<IBlockRenderer> Extended()
    {
        List<IBlockRenderer> list = [];
        AddExtended(list);
        return list;
    }

    static partial void AddExtended(List<IBlockRenderer> list);

    /// <summary>Parses a chord name (<c>Am</c>, <c>F</c>, <c>C#m</c>, <c>Bb</c>) into a triad of MIDI notes around C3 (<see cref="ClipShorthand.Triad"/>).</summary>
    public static int[] Triad(string chord) => ClipShorthand.Triad(chord);

    // the message of AMP5508: the first entry of the compact form that is not a note on its own, or the whole value (AMP2012 is the editor's code)
    private static string BadNotes(string structured, int ppq, ClipBars meter)
    {
        const string Rule = "The notes of a midi-clip are bar:beat:length:pitch:velocity entries that each end inside their bar";
        if (structured.Contains('{', StringComparison.Ordinal) || structured.Contains('#', StringComparison.Ordinal)) return Rule + ".";
        string? bad = structured.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(entry => !StructuredMidiNotes.TryParse(entry, ppq, out _, meter));
        return bad is null ? Rule + "." : $"{Rule}: {bad} is not.";
    }

    private static ClipLoop? ClipLoopOf(RenderRequest r) =>
        ClipLoop.TryParse(r.Block.Parameters.FirstOrDefault(p => p.Name == "loop")?.Value, out ClipLoop? loop)
            ? loop
            : throw new AmpleException("AMP5507", "The loop of a midi-clip is off, on, a number of times or until a bar.");

    private static List<string> Chords(RenderRequest r) =>
        ClipShorthand.ChordList(r.Block.Parameters.FirstOrDefault(p => p.Name == "chords")?.Value is { Length: > 0 } own ? own
            : r.Template.Parameters.GetValueOrDefault("chords") is { Length: > 0 } fallback ? fallback : "C");

    /// <summary>The tones of one chord symbol (<see cref="ClipShorthand.ChordTones"/>).</summary>
    public static int[] ChordTones(string symbol) => ClipShorthand.ChordTones(symbol, false);

    /// <summary>The chords of a bar: one symbol, or several joined by <c>.</c> (<c>Am.F</c> is two chords of two beats) that share the bar evenly.</summary>
    private static IEnumerable<(int Bar, int[] Notes, double Beat, double Beats)> ChordBars(RenderRequest r, List<string> chords) => ClipPlaces.Of(r.Block) is { } places
        ? ClipPlaces.ChordBars(places, ClipLoopOf(r), chords.Count)
            .Where(b => b.Bar >= r.FirstBar && b.Bar < r.FirstBar + r.BarCount && r.ActiveBars.Contains(b.Bar))
            .SelectMany(b => ClipShorthand.ChordsOfBar(chords, b.Source, r.BeatsOf(b.Bar), ClipChords.IsLegacy(r.Block)).Select(c => (b.Bar, c.Notes, c.Beat, c.Beats)))
        : r.ActiveBars.Where(b => b >= r.FirstBar && b < r.FirstBar + r.BarCount)
            .Where(b => ClipLoopOf(r) is not { } loop || loop.Allows(b - r.FirstBar, chords.Count))
            .Order()
            .SelectMany(b => ClipShorthand.ChordsOfBar(chords, b, r.BeatsOf(b), ClipChords.IsLegacy(r.Block)).Select(c => (b, c.Notes, c.Beat, c.Beats)));

    private static int[] Notes(RenderRequest r, int bar)
    {
        if (!r.Inputs.TryGetValue("notes", out byte[]? data))
        {
            return [];
        }

        return [.. NotesByBar.Of(data, bar).Select(n => n.GetProperty("pitch").GetInt32())];
    }

    /// <summary>Parses a melody into notes per bar (<see cref="ClipShorthand.Melody"/>).</summary>
    public static IEnumerable<(int Bar, int Pitch, double Beat, double Beats)> Melody(string text, int firstBar, int barCount, double beatsPerBar = 4.0) =>
        ClipShorthand.Melody(text, firstBar, barCount, beatsPerBar);

    /// <summary>The velocity of a dynamic marker word in a melody (<see cref="ClipShorthand.DynamicMarkers"/>).</summary>
    public static IReadOnlyDictionary<string, int> DynamicMarkers => ClipShorthand.DynamicMarkers;

    /// <summary>A melody with velocities (<see cref="ClipShorthand.MelodyWithVelocity(string, int, int, double, bool, bool)"/>).</summary>
    public static IEnumerable<(int Bar, int Pitch, double Beat, double Beats, int Velocity)> MelodyWithVelocity(string text, int firstBar, int barCount, double beatsPerBar = 4.0) =>
        ClipShorthand.MelodyWithVelocity(text, firstBar, barCount, beatsPerBar);

    internal static IEnumerable<(int Pitch, double Beat, double Beats, int Velocity)> NoteEventsOf(RenderRequest r, int bar) => NoteEvents(r, bar);

    private static IEnumerable<(int Pitch, double Beat, double Beats, int Velocity)> NoteEvents(RenderRequest r, int bar) =>
        TiedNoteEvents(r, bar).Select(e => (e.Pitch, e.Beat, e.Beats, e.Velocity));

    /// <summary>The notes of a bar as <see cref="NoteEventsOf"/> gives them, with whether each piece is marked tie (it goes on with the piece before it) and its channel.</summary>
    internal static IEnumerable<(int Pitch, double Beat, double Beats, int Velocity, bool Tied, int Channel)> TiedNoteEvents(RenderRequest r, int bar)
    {
        if (!r.Inputs.TryGetValue("notes", out byte[]? data))
        {
            yield break;
        }

        foreach (JsonElement n in NotesByBar.Of(data, bar))
        {
            double beat = n.TryGetProperty("beat", out JsonElement be) ? be.GetDouble() : 0;
            double beats = n.TryGetProperty("beats", out JsonElement bs) ? bs.GetDouble() : 4;
            int velocity = n.TryGetProperty("velocity", out JsonElement ve) ? Math.Clamp(ve.GetInt32(), 1, 127) : 96;
            bool tied = n.TryGetProperty("tie", out JsonElement tie) && tie.ValueKind == JsonValueKind.True;
            int channel = n.TryGetProperty("channel", out JsonElement ch) && ch.TryGetInt32(out int c) ? c : 0;
            yield return (n.GetProperty("pitch").GetInt32(), beat, r.Span is null ? Math.Min(beats, 4 - beat) : beats, velocity, tied, channel);
        }
    }

    private static short[] Buffer(RenderRequest r) => new short[r.BarCount * r.SamplesPerBar];

    /// <summary>The <c>humanize</c> parameter (0 to 100) of a built-in instrument that has no sample set: the same deterministic feel as the sampled instruments (up to 6 ms early or late, up to 15 % louder or softer), drawn from the seed.</summary>
    private static SampledInstruments.Humanizer HumanizerOf(RenderRequest r)
    {
        string text = r.Block.Parameters.FirstOrDefault(p => p.Name == "humanize")?.Value.Trim().Trim('"') ?? string.Empty;
        return new SampledInstruments.Humanizer(r.Seed, Math.Clamp(Decibels.Hundredths(text, 0), 0, 10000), r.SampleRate);
    }

    /// <summary>Applies the <c>gain</c> parameter (dB) to the sound of a built-in instrument that has no sample set; 0 dB (or no parameter) leaves the samples as they are.</summary>
    /// <summary>The audio of the built-in hits in a float song (ample 3): the hits added without a clip, the gain in double, a float take.</summary>
    private static ValueTask<IReadOnlyList<RenderOutput>> FloatAudio(RenderRequest r, IReadOnlyList<ToneHit> hits, int gain) =>
        ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", InstrumentOut.Hits(r.BarCount * r.SamplesPerBar, hits, null, gain, r.SampleRate, r.Stop))]);

    private static short[] WithGain(RenderRequest r, short[] buf)
    {
        int gain = ToneGain(r);
        if (gain == 0) return buf;
        for (int i = 0; i < buf.Length; i++) buf[i] = FixedAudio.Clip((long)buf[i] * gain / 32768);
        return buf;
    }

    /// <summary>The <c>gain</c> of a built-in bass or piano as the factor the take is scaled by after the sum (32768 is 0 dB), or 0 when it is left as it is.</summary>
    /// <param name="r">The request.</param>
    /// <returns>The factor, or 0.</returns>
    internal static int ToneGain(RenderRequest r)
    {
        string text = r.Block.Parameters.FirstOrDefault(p => p.Name == "gain")?.Value.Trim().Trim('"') ?? string.Empty;
        int db = Math.Clamp(Decibels.Hundredths(text, 0), -2400, FixedAudio.WideMaxDb * 100);
        return db == 0 ? 0 : FixedAudio.GainFromCentiDb(db);
    }

    /// <summary>The hits of a built-in instrument that adds hits into its take (W18, W20: bass, piano, drums), in the take's order; null for another block.</summary>
    /// <param name="r">The request as the build makes it.</param>
    /// <returns>The hits, or null.</returns>
    internal static List<ToneHit>? ToneHitsOf(RenderRequest r) => r.Block.Type switch
    {
        "bass" => Bass.HitsOf(r),
        "piano" => Piano.HitsOf(r),
        "drums" => Drums.HitsOf(r),
        _ => null,
    };

    /// <summary>The voice a General MIDI drum note plays live (the built-in drums and a kit, W20, W21).</summary>
    /// <param name="pitch">The MIDI pitch.</param>
    /// <returns>The voice name.</returns>
    internal static string LiveDrumVoice(int pitch) => Drums.Voice(pitch);

    /// <summary>A live note of a built-in instrument (W18, W20), made off the audio thread.</summary>
    /// <param name="r">The request of the block.</param>
    /// <param name="pitch">The MIDI pitch.</param>
    /// <param name="velocity">1 to 127.</param>
    /// <param name="count">How many live notes were played before (a drum's own noise).</param>
    /// <returns>The hit.</returns>
    internal static ToneHit LiveToneHit(RenderRequest r, int pitch, int velocity, ulong count) => r.Block.Type switch
    {
        "bass" => Bass.Live(r.SampleRate, pitch, velocity),
        "piano" => Piano.Live(r.SampleRate, pitch, velocity),
        _ => Drums.Live(r, pitch, velocity, count),
    };

    /// <summary>
    /// The plans of a SoundFont take (W19): one for a gm block and a midi-render block that plays notes; one per bank, program and channel for the midi
    /// block and a midi-render block that plays a sequence (then the parts are summed and limited). Null for another block. Build renders the same plans.
    /// </summary>
    /// <param name="r">The request as the build makes it.</param>
    /// <returns>The plans, whether they are summed, whether the sum is soft-limited and whether it is stereo; or null.</returns>
    internal static (IReadOnlyList<SampledInstruments.Sf2Plan> Plans, bool Summed, bool SoftLimit, bool Stereo)? SoundFontPlansOf(RenderRequest r)
    {
        (IReadOnlyList<RenderRequest> Parts, bool SoftLimit)? parts = r.Block.Type switch
        {
            "midi" => Midi.AudioParts(r),
            "midi-render" => MidiRender.AudioParts(r),
            _ => null,
        };
        if (parts is { } summed)
        {
            SampledInstruments.Sf2Plan[] plans = [.. summed.Parts.Select(p => SampledInstruments.Gm.PlanOf(p, CancellationToken.None))];
            return (plans, true, summed.SoftLimit, !AsksMono(r.Block) && plans.Any(p => p.Stereo));
        }

        if (r.Block.Type is not ("gm" or "midi-render")) return null;
        SampledInstruments.Sf2Plan plan = SampledInstruments.Gm.PlanOf(r, CancellationToken.None);
        return ([plan], false, plan.SoftLimit, plan.Stereo);
    }

    /// <summary>Whether a MIDI player was asked for one channel (<c>channels mono</c>): then its parts are summed as one, as before they could be stereo.</summary>
    private static bool AsksMono(BlockNode block) => block.Parameters.FirstOrDefault(p => p.Name == "channels")?.Value.Trim().Trim('"') == "mono";

    /// <summary>Resolves the project-owned MIDI file named by a midi block, or null when no file is selected.</summary>
    public static string? MidiFile(string projectRoot, BlockNode block)
    {
        if (block.Type != "midi" || block.Parameters.FirstOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"') is not { Length: > 0 } value) return null;
        string path = EngineFiles.Resolve(projectRoot, value);
        return File.Exists(path) && new FileInfo(path).Length <= SmfLimits.Standard.MaxFileBytes ? path : null;
    }

    /// <summary>Reads one bounded MIDI asset without trusting its observed file size to remain fixed.</summary>
    public static byte[] ReadMidiFile(string path)
    {
        using FileStream input = File.OpenRead(path);
        if (input.Length > SmfLimits.Standard.MaxFileBytes) throw new AmpleException("AMP5501", "The MIDI file exceeds the supported size limit.");
        using MemoryStream output = new();
        byte[] buffer = new byte[81920];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (output.Length + read > SmfLimits.Standard.MaxFileBytes) throw new AmpleException("AMP5501", "The MIDI file exceeds the supported size limit.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private static ValueTask<IReadOnlyList<RenderOutput>> Audio(RenderRequest r, string role, short[] samples) => ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput(role, Wav.Encode(samples, r.SampleRate))]);

    private sealed class MidiClip : IBlockRenderer
    {
        public string BlockType => "midi-clip";

        public string Id => "builtin.midi-clip";

        public string Version => "4";

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
        {
            Parameter? ppqParameter = r.Block.Parameters.FirstOrDefault(p => p.Name == "ppq");
            int ppq = ppqParameter is not null && int.TryParse(ppqParameter.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedPpq) ? parsedPpq : StructuredMidiNotes.MicrobeatsPerBeat;
            using MemoryStream stream = new();
            using Utf8JsonWriter writer = new(stream);
            writer.WriteStartObject();
            writer.WriteNumber("ppq", ppq);
            writer.WriteStartArray("notes");
            Parameter? structuredParameter = r.Block.Parameters.FirstOrDefault(p => p.Name == "notes");
            string structured = structuredParameter?.Value.Trim().Trim('"') ?? string.Empty;
            bool hasStructuredNotes = structuredParameter is not null;
            string melody = r.Block.Parameters.FirstOrDefault(p => p.Name == "melody")?.Value.Trim().Trim('"') ?? string.Empty;
            ClipBars meter = r.Span is { } span ? span.Clock.ClipBars() : ClipBars.Of(r.BeatsPerBar);
            IReadOnlyList<ClipPlace>? places = ClipPlaces.Of(r.Block, unplaced: r.BarCount);   // placements restart, or hidden bars at the start (ClipWindow)
            if (hasStructuredNotes)
            {
                if (!StructuredMidiNotes.TryParse(structured, ppq, out IReadOnlyList<StructuredMidiNote> notes, meter))
                {
                    throw new AmpleException("AMP5508", BadNotes(structured, ppq, meter));
                }
                // the part of a bend that each piece of a tied note plays, of all notes of the clip: a range that starts in the middle of a note goes on where it is
                bool joins = TiedBends.Joins(r.Block, AmpleVersions.OfBlock(r.Block, r.AmpleVersion));
                IReadOnlyDictionary<StructuredMidiNote, (decimal From, decimal To)>? bends = joins ? TiedBends.Parts(notes, meter.Start) : null;
                bool onNote = joins && r.Span is null && r.BeatsPerBar != 4;   // outside 4/4 a bend says that it lies on its note; in 4/4 the notes are the bytes they were
                List<StructuredMidiNote> inClip = [.. notes.Where(n => n.Bar >= r.FirstBar && n.Bar < r.FirstBar + (places is null ? r.BarCount : ClipPlaces.Longest(places)))];
                IEnumerable<(StructuredMidiNote Note, int Copy, int Offset)> played = ClipLoopOf(r) is { } noteLoop
                    // the one rule, also used by the note pipeline
                    ? noteLoop.Apply(inClip, n => n.Bar - r.FirstBar, places is null ? r.BarCount : ClipPlaces.Longest(places), (n, copy, offset) => (n, copy, offset))
                    : inClip.Select(n => (n, 0, 0));
                if (places is not null)
                {
                    // the notes with their loop once for every placement; a cut note has its own pieces in each
                    IReadOnlyList<(StructuredMidiNote Note, int Copy, int Offset)> once = [.. played];
                    if (places[0].From > 0)
                    {
                        long At((StructuredMidiNote Note, int Copy, int Offset) n) => meter.Start(n.Note.Bar + n.Offset) + n.Note.BeatMicrobeats;
                        once = ClipWindow.WithoutHeld(once, meter.Start(places[0].From + 1),
                            n => (At(n), At(n) + n.Note.LengthMicrobeats, n.Note.TieId >= 0 ? (n.Note.TieId, n.Note.Pitch, n.Copy) : null));
                    }

                    played = ClipPlaces.Apply(places, once, n => n.Note.Bar + n.Offset - 1)
                        .Select(n => (n.Note.Note, (n.Place * StructuredMidiNotes.MaximumNotes) + n.Note.Copy, n.Note.Offset + n.Offset))
                        .Where(n => n.Item1.Bar + n.Item3 < r.FirstBar + r.BarCount);
                }

                List<(StructuredMidiNote Written, StructuredMidiNote Note, int Copy, int Offset)> pieces = [];
                foreach ((StructuredMidiNote written, int copy, int offset) in played)
                {
                    // a copy of the loop that falls in a shorter bar: a note past its end is left out, one over its end is cut there
                    StructuredMidiNote note = written;
                    if (!meter.Same && offset != 0 && note.BeatMicrobeats + (long)note.LengthMicrobeats > meter.Length(note.Bar + offset))
                    {
                        long room = meter.Length(note.Bar + offset) - note.BeatMicrobeats;
                        if (room <= 0) continue;
                        note = note with { LengthMicrobeats = (int)room, LengthTicks = Math.Max(1, room * note.TicksPerQuarter / StructuredMidiNotes.MicrobeatsPerBeat) };
                    }

                    pieces.Add((written, note, copy, offset));
                }

                // a note cut at a bar line has the same tie number in each piece; a piece that goes on with another one is not struck again
                bool[] goesOn = TiedNotes.GoOn([.. pieces.Select(p => TiedNotes.PieceOf(p.Note, p.Copy, meter.Start(p.Note.Bar + p.Offset)))], !TiedNotes.Word.IsNew(r.Block, r.AmpleVersion));
                for (int k = 0; k < pieces.Count; k++)
                {
                    (StructuredMidiNote written, StructuredMidiNote note, _, int offset) = pieces[k];
                    writer.WriteStartObject();
                    writer.WriteNumber("bar", note.Bar + offset);
                    writer.WriteNumber("pitch", note.Pitch);
                    WriteMicrobeats(writer, "beat", note.BeatMicrobeats);
                    WriteMicrobeats(writer, "beats", note.LengthMicrobeats);
                    writer.WriteNumber("velocity", note.Velocity);
                    writer.WriteNumber("tick", note.BeatTicks);
                    writer.WriteNumber("ticks", note.LengthTicks);
                    writer.WriteNumber("ppq", note.TicksPerQuarter);
                    if (note.Channel >= 0) { writer.WriteNumber("channel", note.Channel); writer.WriteNumber("bank", note.Bank); writer.WriteNumber("program", note.Program); }
                    if (goesOn[k]) writer.WriteBoolean("tie", true);
                    // Per-note extension values pass through only when set; the sampler renderers consume pan, fine, release, cut and slide.
                    if (note.Pan != 0) writer.WriteNumber("pan", note.Pan);
                    if (note.Fine != 0) writer.WriteNumber("fine", note.Fine);
                    if (note.Rel >= 0) writer.WriteNumber("rel", note.Rel);
                    if (note.Cut != 100) writer.WriteNumber("cut", note.Cut);
                    if (note.Slide != 0) writer.WriteBoolean("slide", true);
                    if (note.Port != 0) writer.WriteNumber("port", note.Port);
                    if (note.Bend != 0) writer.WriteNumber("bend", note.Bend);
                    if (note.Bend != 0 && onNote) writer.WriteBoolean(PitchBend.MeterKey, true);
                    if (bends is not null && bends.TryGetValue(written, out (decimal From, decimal To) part))
                    {
                        writer.WriteNumber(PitchBend.FromKey, part.From);
                        writer.WriteNumber(PitchBend.ToKey, part.To);
                    }

                    if (note.X != 0) writer.WriteNumber("x", note.X);
                    if (note.Y != 0) writer.WriteNumber("y", note.Y);
                    if (note.Pressure != 0) writer.WriteNumber("pressure", note.Pressure);
                    if (note.Timbre != 50) writer.WriteNumber("timbre", note.Timbre);
                    if (note.Gain != 0) writer.WriteNumber("gain", note.Gain);
                    if (note.Curves.Length > 0)
                    {
                        // the curves inside the note, per lane, as the text of the mark (the instruments read them with NoteCurves)
                        writer.WriteStartObject("curves");
                        foreach ((string key, string value) in NoteMarks.Pairs(note.Curves)) writer.WriteString(NoteCurves.Lanes.First(l => l.Key == key).Lane, value);
                        writer.WriteEndObject();
                    }

                    writer.WriteEndObject();
                }
            }
            else if (melody.Length > 0)
            {
                bool legacyLengths = ClipShorthand.IsLegacyLengths(r.Block.Parameters.FirstOrDefault(p => p.Name == "melody-lengths")?.Value);
                bool legacyBarLine = ClipShorthand.IsLegacyBarLine(r.Block, r.AmpleVersion), longNotes = LongNotes.Word.IsNew(r.Block, r.AmpleVersion);
                var looped = places is null
                    ? ClipShorthand.MelodyLooped(melody, r.FirstBar, r.BarCount, meter, ClipLoopOf(r), legacyLengths, longNotes, legacyBarLine)
                    : ClipPlaces.Melody(places, melody, meter, ClipLoopOf(r), legacyLengths, longNotes, legacyBarLine);
                IEnumerable<(int, int, double, double, int, int, bool)> pieces = LongNotes.Pieces(looped, meter, places is null ? r.FirstBar : 1)
                    .Where(n => n.Bar < r.FirstBar + r.BarCount);
                foreach ((int bar, int pitch, double beat, double beats, int velocity, int _, bool more) in pieces)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("bar", bar);
                    writer.WriteNumber("pitch", pitch);
                    writer.WriteNumber("beat", decimal.Parse(beat.ToString("0.###", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture));
                    writer.WriteNumber("beats", decimal.Parse(beats.ToString("0.###", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture));
                    writer.WriteNumber("velocity", velocity);
                    if (more) writer.WriteBoolean("tie", true);
                    writer.WriteEndObject();
                }
            }

            foreach ((int bar, int[] notes, double chordBeat, double chordBeats) in hasStructuredNotes || melody.Length > 0 ? [] : ChordBars(r, Chords(r)))
            {
                foreach (int pitch in notes)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("bar", bar);
                    writer.WriteNumber("pitch", pitch);
                    if (chordBeat > 0) writer.WriteNumber("beat", decimal.Parse(chordBeat.ToString("0.###", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture));
                    writer.WriteNumber("beats", decimal.Parse(chordBeats.ToString("0.###", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture));
                    writer.WriteNumber("velocity", 96);
                    writer.WriteEndObject();
                }
            }

            writer.WriteEndArray();
            // the pitch bend curve of the clip (percent of bend_range semitones) goes along with the notes; the block that plays them bends its sound (PitchBend)
            string bend = r.Block.Parameters.FirstOrDefault(p => p.Name == "bend")?.Value.Trim().Trim('"') ?? string.Empty;
            if (bend.Length > 0)
            {
                // the curves begin again with the notes; a random one bends nothing (PitchBend), so it is not written out as points that do
                // (the clock of a song with later tempos writes it out itself)
                writer.WriteString("bend", r.Span is null && RandomCurves.Is(ClipControlSyntax.Plain(bend)) ? bend : ClipCurves.Again(bend, "bend", places, r));
                string range = r.Block.Parameters.FirstOrDefault(p => p.Name == "bend_range")?.Value.Trim().Trim('"') ?? string.Empty;
                writer.WriteNumber("bend_range", int.TryParse(range.Split(' ')[0], NumberStyles.None, CultureInfo.InvariantCulture, out int semitones) ? Math.Clamp(semitones, 1, 48) : 2);
            }

            // the controllers of the clip (modwheel, volume, ..., cc) go along with the notes; the gm block plays them as control changes (ClipControls)
            List<(int Number, string Value, string Unit, string Written)> controls = [];
            foreach ((string name, int number, string unit) in ClipControls.Named)
            {
                string value = r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;
                if (value.Length == 0) continue;
                if ((ClipControlSyntax.Problem(name, value) ?? ClipLevels.CallProblem(r.Block, r.AmpleVersion, name)) is { } problem) throw new AmpleException("AMP5506", problem);
                controls.Add((number, ClipCurves.Again(value, unit, places, r), unit, value));
            }

            string ccText = r.Block.Parameters.FirstOrDefault(p => p.Name == "cc")?.Value.Trim().Trim('"') ?? string.Empty;
            if (ccText.Length > 0)
            {
                IReadOnlyList<(int Number, string Value)> entries = ClipControls.ParseCc(ccText) ?? throw new AmpleException("AMP5506", ClipControlSyntax.Problem("cc", ccText)!);
                if (ClipLevels.CallProblem(r.Block, r.AmpleVersion, "cc") is { } noCurve) throw new AmpleException("AMP5506", noCurve);
                foreach ((int number, string value) in entries) controls.Add((number, ClipCurves.Again(value, "raw", places, r), "raw", value));
            }

            if (controls.Count > 0)
            {
                // from ample 4 a level with decimals says so, and the blocks that play controllers read it as written (ClipLevels); nothing else changes in the notes
                bool exact = !ClipLevels.IsLegacy(r.Block, r.AmpleVersion), drawn = !ClipLevels.IsDrawnLegacy(r.Block, r.AmpleVersion);
                writer.WriteStartArray("controls");
                foreach ((int number, string value, string unit, string written) in controls)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("cc", number);
                    writer.WriteString("value", value);
                    writer.WriteString("unit", unit);
                    if (exact && unit == "db" && ClipLevels.HasDecimals(value)) writer.WriteBoolean("decimals", true);
                    if (drawn && ClipLevels.IsDrawnSound(unit, value)) writer.WriteBoolean("drawn", true);   // every instrument follows it (ClipLevelCurve)
                    // written out as points for every placement, a random level of the old reading still moves a gm and a midi-render only
                    if (!drawn && r.Span is null && value != written && ClipLevels.IsDrawnSound(unit, written)) writer.WriteBoolean("drawn", false);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
            writer.Flush();
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("notes", stream.ToArray())]);
        }

        internal static void WriteMicrobeats(Utf8JsonWriter writer, string property, long value) => writer.WriteNumber(property, value / (decimal)StructuredMidiNotes.MicrobeatsPerBeat);
    }

    private sealed class Midi : IBlockRenderer
    {
        public string BlockType => "midi";
        public string Id => "builtin.midi";
        public string Version => "10";   // 9: stereo parts stay stereo; 10: the note output is cut in bars of the song's meter from ample 3 on (MidiMeter)

        public async ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
        {
            (byte[] sourceBytes, SmfFile file, int[] tracks) = ReadSource(r);
            List<(int Bar, int Pitch, long Beat, long Length, int Velocity, int Channel, int Bank, int Program)> notes = [];
            List<(long StartTick, long EndTick, int Pitch, int Velocity, int Channel, int Bank, int Program)> sourceNotes = [];
            List<string> warnings = [];
            HashSet<(int Bar, int Pitch, int Channel)> sourceTies = [];
            if (file.TempoMap.Count > 1 || r.Span is not null || file.TempoMap[0].MicrosecondsPerQuarter != (long)(r.SamplesPerBar * 1_000_000.0 / (r.SampleRate * r.BeatsPerBar)))
                warnings.Add("the note output follows the song timeline; MIDI audio follows its source tempo map");
            if (OtherMeter(r, file))
                warnings.Add("the meter of the MIDI file differs from the meter of the song: the notes are placed by their time, so they do not fall on the bar lines "
                    + "of the song (write meter on the composition line)");
            int ppq = file.TicksPerQuarter;
            if (ppq <= 0) throw new AmpleException("AMP5501", "The MIDI division is invalid.");
            // the bar of the note output (MidiMeter): the song's meter from ample 3 on, four quarters before; a bar of 3.5 quarters (7/8) is counted in
            // half ticks, so the output's ppq is the file's times the denominator and every tick of the output is a whole number
            // (with later meters every bar has its own length, a whole number of quarter ticks in each of them)
            ClipBars? meter = r.Span?.Clock.ClipBars();
            (long quarters, long over) = meter is null ? MidiMeter.BarOf(r.Block, r.AmpleVersion, r.BeatsPerBar) : (4, 4);
            int outPpq = checked(ppq * (int)over);
            long barTicks = checked(quarters * outPpq / over);
            int firstBar = r.Span is null ? r.FirstBar : 1, barCount = r.Span?.Bars ?? r.BarCount;
            // placements restart: the bars of the longest placement are read once, and played in each
            IReadOnlyList<ClipPlace>? places = ClipPlaces.Of(r.Block);
            IReadOnlySet<int> active = places is null ? r.Span?.Active ?? r.ActiveBars : Longest(places);
            long BarOfTick(long tick) => meter is null ? tick / barTicks : meter.Place((long)((Int128)tick * NotePipeline.Beat / outPpq)).Bar - 1L;
            long StartOfBar(long bar) => meter is null ? bar * barTicks : (long)((Int128)meter.Start(checked((int)bar + 1)) * outPpq / NotePipeline.Beat);
            foreach (int index in tracks)
            {
                MidiNotePairing pairing = MidiNotePairer.Pair(file.Tracks[index], index);
                warnings.AddRange(pairing.Warnings);
                sourceNotes.AddRange(pairing.Notes.Select(SourceNote));
                if (file.Tracks[index].Events.Any(e => e.Kind == SmfEventKind.ControlChange)) warnings.Add("controllers are not represented in note output");
                if (file.Tracks[index].Events.Any(e => e.Kind is SmfEventKind.PitchBend or SmfEventKind.PolyphonicPressure or SmfEventKind.ChannelPressure)) warnings.Add("bends and pressure events are not represented in note output");
                if (pairing.Notes.Any(n => BarOfTick(n.StartTick * over) != BarOfTick((n.EndTick * over) - 1))) warnings.Add("notes crossing bars are split into adjacent note events");
                foreach (MidiNoteSpan note in pairing.Notes)
                {
                    long start = checked(note.StartTick * over), stop = checked(note.EndTick * over);
                    long first = BarOfTick(start), last = BarOfTick(stop - 1);
                    for (long bar = Math.Max(first, firstBar - 1L); bar <= Math.Min(last, firstBar + (long)barCount - 2); bar++)
                    {
                        long barStart = StartOfBar(bar), end = Math.Min(stop, StartOfBar(bar + 1));
                        if (active.Contains(checked((int)bar + 1)))
                        {
                            if (notes.Count >= StructuredMidiNotes.MaximumNotes) throw new AmpleException("AMP5504", "The MIDI note output exceeds the structured note limit.");
                            if (bar > first) sourceTies.Add((checked((int)bar + 1), note.Pitch, note.Channel));
                            notes.Add((checked((int)bar + 1), note.Pitch, Math.Max(0, start - barStart), end - Math.Max(start, barStart), note.Velocity, note.Channel, note.Bank, note.Program));
                        }
                    }
                }
            }
            Again(notes, sourceTies, places, StructuredMidiNotes.MaximumNotes);
            byte[] noteOutput = SerializeNotes(notes.OrderBy(n => n.Bar).ThenBy(n => n.Beat).ThenBy(n => n.Pitch), outPpq, sourceTies);
            HashSet<(int Bar, int Pitch, int Channel)> ties = [];
            // the project tempo and the tempo of the file should agree: if not, the notes slide against the bars (and notes over a bar line are tied)
            if (file.TempoMap.Count > 0)
            {
                double projectBpm = r.Span is null ? r.BeatsPerBar * 60 * r.SampleRate / r.SamplesPerBar : r.BaseTempo, fileBpm = 60_000_000.0 / file.TempoMap[0].MicrosecondsPerQuarter;
                if (Math.Abs(projectBpm - fileBpm) > 0.2) warnings.Add($"AMP5289: the project tempo is {projectBpm:0.##} BPM but the MIDI file is at {fileBpm:0.##} BPM; the notes do not line up with the bars. Set the project tempo to {fileBpm:0.##}.");
            }
            IReadOnlyList<(int Bar, int Pitch, long Beat, long Length, int Velocity, int Channel, int Bank, int Program)> audioNotes = PlacedTempoNotes(r, file, sourceNotes, ppq, warnings, ties);
            IReadOnlyList<RenderOutput> audio;
            try { audio = await RenderMidiAudio(r, audioNotes, AudioPpq(r, ppq), "pack:musescore-general", 0, file, tracks, cancellationToken, ties).ConfigureAwait(false); }
            catch (AmpleException ex) when (ex.DiagnosticCode == "AMP5311" && ex.Message.Contains("pack is not installed", StringComparison.Ordinal))
            {
                audio = [new RenderOutput("audio", InstrumentOut.Silence(checked(r.BarCount * r.SamplesPerBar), r.SampleRate, InstrumentOut.Floats(r.Block.Type, r), cancellationToken))];
                warnings.Add("MIDI audio is silent because the GM SoundFont pack is not installed; run tools/fetch-gm-soundfont.mjs --download.");
            }
            warnings.AddRange(audio.Where(o => o.Role == "warnings").SelectMany(o => Encoding.UTF8.GetString(o.Data).Split('\n', StringSplitOptions.RemoveEmptyEntries)));
            string warningText = string.Join('\n', warnings.Distinct(StringComparer.Ordinal));
            return [new RenderOutput("notes", noteOutput), new RenderOutput("sequence", sourceBytes), .. audio.Where(o => o.Role == "audio"), new RenderOutput("warnings", Encoding.UTF8.GetBytes(warningText))];
        }

        private static HashSet<int> Longest(IReadOnlyList<ClipPlace> places) => [.. Enumerable.Range(1, ClipPlaces.Longest(places))];

        // the notes of the longest placement once for every placement; the pieces of a note over a bar line stay pieces of one note
        private static void Again(
            List<(int Bar, int Pitch, long Beat, long Length, int Velocity, int Channel, int Bank, int Program)> notes, HashSet<(int Bar, int Pitch, int Channel)> ties,
                IReadOnlyList<ClipPlace>? places, int most)
        {
            if (places is null) return;
            List<(int Bar, int Pitch, long Beat, long Length, int Velocity, int Channel, int Bank, int Program)> once = [.. notes];
            List<(int Bar, int Pitch, int Channel)> tied = [.. ties];
            notes.Clear();
            ties.Clear();
            notes.AddRange(ClipPlaces.Apply(places, once, n => n.Bar - 1).Take(most + 1).Select(n => n.Note with { Bar = n.Note.Bar + n.Offset }));
            if (notes.Count > most) throw new AmpleException("AMP5504", "The MIDI note output exceeds the structured note limit.");
            foreach (((int bar, int pitch, int channel), int _, int offset) in ClipPlaces.Apply(places, tied, t => t.Bar - 1)) ties.Add((bar + offset, pitch, channel));
        }

        // the notes of the audio on the bars of the block. With placements restart they are read for the bars of the longest placement and played in each; in a song with later tempos the file keeps
        // the time it has at the first placement, so there the notes go by the clock of each placement (Shifted)
        private static List<(int Bar, int Pitch, long Beat, long Length, int Velocity, int Channel, int Bank, int Program)> PlacedTempoNotes(
            RenderRequest r, SmfFile file, IReadOnlyList<(long StartTick, long EndTick, int Pitch, int Velocity, int Channel, int Bank, int Program)> source, int ppq, List<string> warnings,
            HashSet<(int Bar, int Pitch, int Channel)> ties)
        {
            if (ClipPlaces.Of(r.Block) is not { } places) return MapTempoNotes(r, file, source, ppq, warnings, ties);
            if (r.Span is not null) return MapTempoNotes(r, file, source, ppq, warnings, ties, places);
            List<(int Bar, int Pitch, long Beat, long Length, int Velocity, int Channel, int Bank, int Program)> mapped =
                MapTempoNotes(r with { ActiveBars = Longest(places), BarCount = ClipPlaces.Longest(places) }, file, source, ppq, warnings, ties);
            Again(mapped, ties, places, StructuredMidiNotes.MaximumNotes);
            return mapped;
        }

        /// <summary>The MIDI file of the block and the tracks it plays (AMP5501, AMP5503).</summary>
        internal static (byte[] Bytes, SmfFile File, int[] Tracks) ReadSource(RenderRequest r)
        {
            string value = r.Block.Parameters.FirstOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"') ?? string.Empty;
            if (value.Length == 0) throw new AmpleException("AMP5501", "The MIDI block needs a project MIDI file.");
            string path = EngineFiles.Resolve(r.ProjectRoot, value);
            FileInfo info = new(path);
            if (!info.Exists || info.Length > SmfLimits.Standard.MaxFileBytes)
            {
                throw new AmpleException("AMP5501", "The MIDI file is missing or exceeds the supported size limit.");
            }

            byte[] sourceBytes = ReadMidiFile(path);
            SmfFile file;
            try { file = SmfReader.Parse(sourceBytes, SmfLimits.Standard); }
            catch (SmfFormatException ex) { throw new AmpleException("AMP5501", ex.Message); }
            return (sourceBytes, file, Tracks(r, file));
        }

        /// <summary>The tracks a block plays: all, or the one its track parameter names (AMP5503).</summary>
        internal static int[] Tracks(RenderRequest r, SmfFile file)
        {
            string selected = r.Block.Parameters.FirstOrDefault(p => p.Name == "track")?.Value.Trim().Trim('"') ?? "all";
            if (selected == "all") return [.. Enumerable.Range(0, file.Tracks.Count)];
            return int.TryParse(selected, NumberStyles.None, CultureInfo.InvariantCulture, out int track) && track >= 0 && track < file.Tracks.Count
                ? [track]
                : throw new AmpleException("AMP5503", "The MIDI track selector must be 'all' or a valid zero-based track number.");
        }

        /// <summary>A paired note of the file as the audio of a MIDI player reads it.</summary>
        internal static (long StartTick, long EndTick, int Pitch, int Velocity, int Channel, int Bank, int Program) SourceNote(MidiNoteSpan n) =>
            (n.StartTick, n.EndTick, n.Pitch, n.Velocity, n.Channel, n.Bank, n.Program);

        /// <summary>
        /// The parts of the audio of the midi block (W19): the notes of the file at its tempo map, tied over the bar lines, one GM request per bank, program and
        /// channel, and whether the sum is soft-limited. Build renders them in <see cref="RenderMidiAudio"/>, the streaming twin plays them.
        /// </summary>
        internal static (IReadOnlyList<RenderRequest> Parts, bool SoftLimit) AudioParts(RenderRequest r)
        {
            (_, SmfFile file, int[] tracks) = ReadSource(r);
            int ppq = file.TicksPerQuarter;
            if (ppq <= 0) throw new AmpleException("AMP5501", "The MIDI division is invalid.");
            List<(long StartTick, long EndTick, int Pitch, int Velocity, int Channel, int Bank, int Program)> sourceNotes = [];
            foreach (int index in tracks) sourceNotes.AddRange(MidiNotePairer.Pair(file.Tracks[index], index).Notes.Select(SourceNote));
            HashSet<(int Bar, int Pitch, int Channel)> ties = [];
            var audioNotes = PlacedTempoNotes(r, file, sourceNotes, ppq, [], ties);
            string limiter = LimiterOf(r);
            return (GroupRequests(r, audioNotes, AudioPpq(r, ppq), "pack:musescore-general", 0, file, tracks, ties, limiter), limiter == "soft");
        }

        internal static string LimiterOf(RenderRequest request)
        {
            string limiter = request.Block.Parameters.FirstOrDefault(p => p.Name == "limiter")?.Value.Trim().Trim('"') ?? "soft";
            return limiter is "soft" or "off" ? limiter : throw new AmpleException("AMP5352", "The limiter must be 'soft' or 'off'.");
        }

        private static byte[] SerializeNotes(IEnumerable<(int Bar, int Pitch, long Beat, long Length, int Velocity, int Channel, int Bank, int Program)> notes, int ppq, HashSet<(int Bar, int Pitch, int Channel)>? ties = null)
        {
            using MemoryStream stream = new();
            using Utf8JsonWriter writer = new(stream);
            writer.WriteStartObject();
            writer.WriteNumber("ppq", ppq);
            writer.WriteStartArray("notes");
            foreach (var n in notes)
            {
                writer.WriteStartObject();
                writer.WriteNumber("bar", n.Bar);
                writer.WriteNumber("pitch", n.Pitch);
                MidiClip.WriteMicrobeats(writer, "beat", checked(n.Beat * StructuredMidiNotes.MicrobeatsPerBeat / ppq));
                MidiClip.WriteMicrobeats(writer, "beats", checked(n.Length * StructuredMidiNotes.MicrobeatsPerBeat / ppq));
                writer.WriteNumber("velocity", n.Velocity);
                writer.WriteNumber("tick", n.Beat);
                writer.WriteNumber("ticks", n.Length);
                writer.WriteNumber("ppq", ppq);
                writer.WriteNumber("channel", n.Channel);
                writer.WriteNumber("bank", n.Bank);
                writer.WriteNumber("program", n.Program);
                if (n.Beat == 0 && ties is not null && ties.Contains((n.Bar, n.Pitch, n.Channel))) writer.WriteBoolean("tie", true);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.Flush();
            return stream.ToArray();
        }

        public static List<(int Bar, int Pitch, long Beat, long Length, int Velocity, int Channel, int Bank, int Program)> MapTempoNotes(RenderRequest request, SmfFile file,
            IReadOnlyList<(long StartTick, long EndTick, int Pitch, int Velocity, int Channel, int Bank, int Program)> sourceNotes, int ppq, List<string> warnings,
            HashSet<(int Bar, int Pitch, int Channel)>? ties = null, IReadOnlyList<ClipPlace>? places = null)
        {
            SmfTempo[] tempos = [.. file.TempoMap];
            BigInteger[] elapsedNumerators = new BigInteger[tempos.Length];
            for (int i = 1; i < tempos.Length; i++) elapsedNumerators[i] = elapsedNumerators[i - 1] + (BigInteger)(tempos[i].Tick - tempos[i - 1].Tick) * tempos[i - 1].MicrosecondsPerQuarter;
            BigInteger AtTick(long tick) => TimeOf(tick) * request.SampleRate * 4 / (1_000_000L * request.SamplesPerBar);

            // the time of a tick in microseconds times the ticks of a quarter note
            BigInteger TimeOf(long tick)
            {
                int low = 0, high = tempos.Length - 1;
                while (low < high)
                {
                    int mid = (low + high + 1) / 2;
                    if (tempos[mid].Tick <= tick) low = mid; else high = mid - 1;
                }
                return elapsedNumerators[low] + (BigInteger)(tick - tempos[low].Tick) * tempos[low].MicrosecondsPerQuarter;
            }

            List<(int Bar, int Pitch, long Beat, long Length, int Velocity, int Channel, int Bank, int Program)> mapped = [];
            if (request.Span is { } span)
            {
                long Frame(long tick) => (long)BigInteger.Min(TimeOf(tick) * request.SampleRate / ((BigInteger)ppq * 1_000_000), int.MaxValue);
                List<(long StartTick, long EndTick, int Pitch, int Velocity, int Channel, int Bank,
                    int Program)> frames = [.. sourceNotes.Select(n => n with { StartTick = Frame(n.StartTick), EndTick = Frame(n.EndTick) })];
                // placements restart: the file begins at the frame of every placement, and stops where that ends
                if (places is not null) frames = [.. places.SelectMany(p => Shifted(frames, span.Clock.BarStart(p.Offset + 1), span.Clock.BarStart(p.Offset + p.Bars + 1)))];
                OnSpan(request, span, frames, mapped, warnings);
                return mapped;
            }

            long barTicks = checked(4L * ppq);
            long renderStart = checked((long)(request.FirstBar - 1) * barTicks);
            long renderEnd = checked(((long)request.FirstBar + request.BarCount - 1) * barTicks);
            bool clipped = false;
            foreach (var note in sourceNotes)
            {
                long start = checked((long)BigInteger.Min(AtTick(note.StartTick), long.MaxValue));
                long end = checked((long)BigInteger.Min(AtTick(note.EndTick), long.MaxValue));
                if (end > renderEnd) clipped = true;
                long visibleStart = Math.Max(start, renderStart), visibleEnd = Math.Min(end, renderEnd);
                if (visibleEnd <= visibleStart) continue;
                long firstBar = visibleStart / barTicks, lastBar = (visibleEnd - 1) / barTicks;
                for (long bar = firstBar; bar <= lastBar; bar++)
                {
                    int absoluteBar = checked((int)bar + 1);
                    if (!request.ActiveBars.Contains(absoluteBar)) continue;
                    long barStart = bar * barTicks, segmentEnd = Math.Min(visibleEnd, barStart + barTicks);
                    if (mapped.Count >= StructuredMidiNotes.MaximumNotes) throw new AmpleException("AMP5504", "The MIDI audio note list exceeds the structured note limit.");
                    if (bar > firstBar) ties?.Add((absoluteBar, note.Pitch, note.Channel));   // the part of a note that goes on over a bar line: a continuation, not a new strike
                    mapped.Add((absoluteBar, note.Pitch, Math.Max(0, visibleStart - barStart), segmentEnd - Math.Max(visibleStart, barStart), note.Velocity, note.Channel, note.Bank, note.Program));
                }
            }
            if (clipped) warnings.Add("MIDI audio extends beyond the block's configured bar count and is truncated");
            return mapped;
        }

        private static IEnumerable<(long StartTick, long EndTick, int Pitch, int Velocity, int Channel, int Bank, int Program)> Shifted(
            IEnumerable<(long StartTick, long EndTick, int Pitch, int Velocity, int Channel, int Bank, int Program)> notes, long from, long to) =>
            notes.Where(n => from + n.StartTick < to).Select(n => n with { StartTick = from + n.StartTick, EndTick = Math.Min(to, from + n.EndTick) });

        /// <summary>
        /// The ticks of a quarter note in the notes of the audio: those of the file, or in a song with later tempos or meters so many that a tick is at most a frame
        /// (the notes then stand at frames of the one long bar the players see, <see cref="RenderClock"/>).
        /// </summary>
        /// <param name="r">The request.</param>
        /// <param name="ppq">The ticks of the file.</param>
        internal static int AudioPpq(RenderRequest r, int ppq) =>
            r.Span is null ? ppq : Math.Max(1, (int)((r.SamplesPerBar + (long)r.BeatsPerBar - 1) / (long)r.BeatsPerBar));

        /// <summary>Whether the file says a meter that is not the one of the song where it stands.</summary>
        /// <param name="r">The request.</param>
        /// <param name="file">The file.</param>
        internal static bool OtherMeter(RenderRequest r, SmfFile file)
        {
            if (r.Span is not { } span) return file.TimeSignatures.Any(t => Math.Abs(t.Numerator * 4.0 / (1 << t.DenominatorPower) - r.BeatsPerBar) > 1e-9);
            ClipBars bars = span.Clock.ClipBars();
            return file.TicksPerQuarter > 0 && file.TimeSignatures.Any(t =>
            {
                (int bar, long inBar) = bars.Place((long)((Int128)t.Tick * NotePipeline.Beat / file.TicksPerQuarter));
                return inBar != 0 || Math.Abs(t.Numerator * 4.0 / (1 << t.DenominatorPower) - bars.Beats(bar)) > 1e-9;
            });
        }

        // the notes with their frames as ticks of the span; a note is cut where the block has a bar it does not play
        private static void OnSpan(
            RenderRequest r, SongSpan span, IReadOnlyList<(long StartTick, long EndTick, int Pitch, int Velocity, int Channel, int Bank, int Program)> notes,
            List<(int Bar, int Pitch, long Beat, long Length, int Velocity, int Channel, int Bank, int Program)> mapped, List<string> warnings)
        {
            long ticks = checked((long)r.BeatsPerBar * AudioPpq(r, 1)), frames = r.SamplesPerBar;
            long Tick(long frame) => ((frame * ticks) + frames - 1) / frames;
            List<(long From, long To)> plays = [];
            for (int bar = 1; bar <= span.Bars; bar++)
            {
                if (!span.Active.Contains(bar)) continue;
                long from = span.Clock.BarStart(bar), to = Math.Min(frames, span.Clock.BarStart(bar + 1));
                if (plays.Count > 0 && plays[^1].To == from) plays[^1] = (plays[^1].From, to);
                else plays.Add((from, to));
            }

            bool clipped = false;
            foreach (var note in notes)
            {
                clipped |= note.EndTick > frames;
                foreach ((long from, long to) in plays)
                {
                    long start = Math.Max(from, note.StartTick), end = Math.Min(to, note.EndTick);
                    if (end <= start) continue;
                    if (mapped.Count >= StructuredMidiNotes.MaximumNotes) throw new AmpleException("AMP5504", "The MIDI audio note list exceeds the structured note limit.");
                    long at = Tick(start);
                    mapped.Add((1, note.Pitch, at, Math.Min(ticks, Tick(end)) - at, note.Velocity, note.Channel, note.Bank, note.Program));
                }
            }

            if (clipped) warnings.Add("MIDI audio extends beyond the block's configured bar count and is truncated");
        }

        public static async ValueTask<IReadOnlyList<RenderOutput>> RenderMidiAudio(RenderRequest request, IReadOnlyList<(int Bar, int Pitch, long Beat, long Length, int Velocity, int Channel, int Bank, int Program)> notes, int ppq, string soundFont, int gain, SmfFile file, IReadOnlyList<int> tracks, CancellationToken cancellationToken, HashSet<(int Bar, int Pitch, int Channel)>? ties = null)
        {
            string limiter = LimiterOf(request);
            long[] mixed = new long[checked(request.BarCount * request.SamplesPerBar)];
            long[]? mixedRight = null;   // made at the first stereo part: until then the sum is the same on both sides
            bool floating = InstrumentOut.Floats(request.Block.Type, request);   // ample 3: the parts are summed in double, no limiter, a float take
            double[] floatMixed = floating ? new double[mixed.Length] : [];
            double[]? floatRight = null;
            bool monoAsked = AsksMono(request.Block);
            SampledInstruments.Gm renderer = new();
            List<string> warnings = [];
            foreach (RenderRequest gmRequest in GroupRequests(request, notes, ppq, soundFont, gain, file, tracks, ties, limiter))
            {
                cancellationToken.ThrowIfCancellationRequested();
                IReadOnlyList<RenderOutput> outputs = await renderer.RenderAsync(gmRequest, cancellationToken).ConfigureAwait(false);
                byte[] part = outputs.Single(o => o.Role == "audio").Data;
                warnings.AddRange(outputs.Where(o => o.Role == "warnings").SelectMany(o => Encoding.UTF8.GetString(o.Data).Split('\n', StringSplitOptions.RemoveEmptyEntries)));
                if (floating)
                {
                    (float[] partLeft, float[] partRight, bool partStereo, _) = FloatTake.Decode(part);   // a 16-bit part is read as samples / 32768
                    if (!monoAsked && partStereo)
                    {
                        floatRight ??= [.. floatMixed];
                        for (int i = 0; i < floatMixed.Length; i++) { floatMixed[i] += partLeft[i] * 32768.0; floatRight[i] += partRight[i] * 32768.0; }
                        continue;
                    }

                    if (!monoAsked || !partStereo)
                    {
                        for (int i = 0; i < floatMixed.Length; i++) floatMixed[i] += partLeft[i] * 32768.0;
                    }
                    else
                    {
                        // a stereo part in a mono midi block: its mono mix
                        for (int i = 0; i < floatMixed.Length; i++) floatMixed[i] += (((double)partLeft[i] + partRight[i]) * 0.5) * 32768.0;
                    }

                    if (floatRight is not null) for (int i = 0; i < floatMixed.Length; i++) floatRight[i] += partLeft[i] * 32768.0;
                    continue;
                }

                if (FloatTake.Is(part)) part = FloatTake.AsPcm16(part);   // a float part in a 16-bit midi block is read as 16 bits
                if (!monoAsked && ChannelAudio.IsStereo(part))
                {
                    // a part with a place in the stereo field (controller 10, pan generators, a note's pan) keeps it: the sum is stereo from here on
                    mixedRight ??= [.. mixed];
                    (StereoBuffer both, _) = ChannelAudio.Decode(part);
                    for (int i = 0; i < mixed.Length; i++) { mixed[i] += both.Left[i]; mixedRight[i] += both.Right[i]; }
                    continue;
                }

                (short[] samples, _) = Wav.Decode(part);
                for (int i = 0; i < mixed.Length; i++) mixed[i] += samples[i];
                if (mixedRight is not null) for (int i = 0; i < mixed.Length; i++) mixedRight[i] += samples[i];
            }
            if (floating)
            {
                return [new RenderOutput("audio", InstrumentOut.Float(floatMixed, floatRight, floatMixed.Length, request.SampleRate)),
                    new RenderOutput("warnings", Encoding.UTF8.GetBytes(string.Join('\n', warnings.Distinct(StringComparer.Ordinal))))];
            }

            short[] Limited(long[] sum) => [.. sum.Select(sample => FixedAudio.Limit(sample, limiter == "soft"))];
            byte[] wav = mixedRight is null
                ? Wav.Encode(Limited(mixed), request.SampleRate)
                : StereoWav.Encode(new StereoBuffer(Limited(mixed), Limited(mixedRight)), request.SampleRate);
            return [new RenderOutput("audio", wav), new RenderOutput("warnings", Encoding.UTF8.GetBytes(string.Join('\n', warnings.Distinct(StringComparer.Ordinal))))];
        }

        /// <summary>One GM request per bank, program and channel of the notes, with the controllers of that channel at their samples (one rule for Build and the twin).</summary>
        internal static List<RenderRequest> GroupRequests(
            RenderRequest request, IReadOnlyList<(int Bar, int Pitch, long Beat, long Length, int Velocity, int Channel, int Bank, int Program)> notes, int ppq,
            string soundFont, int gain, SmfFile file, IReadOnlyList<int> tracks, HashSet<(int Bar, int Pitch, int Channel)>? ties, string limiter)
        {
            List<RenderRequest> requests = [];
            SmfTempo[] tempoMap = [.. file.TempoMap];
            BigInteger[] tempoElapsed = new BigInteger[tempoMap.Length];
            for (int i = 1; i < tempoMap.Length; i++) tempoElapsed[i] = tempoElapsed[i - 1] + (BigInteger)(tempoMap[i].Tick - tempoMap[i - 1].Tick) * tempoMap[i - 1].MicrosecondsPerQuarter;
            foreach (var group in notes.GroupBy(n => (n.Bank, n.Program, n.Channel)))
            {
                BlockNode instrument = new() { Type = "gm", Name = "midi-playback" };
                instrument.Parameters.Add(new Parameter("file", soundFont, 0));
                instrument.Parameters.Add(new Parameter("bank", group.Key.Bank.ToString(CultureInfo.InvariantCulture), 0));
                instrument.Parameters.Add(new Parameter("program", group.Key.Program.ToString(CultureInfo.InvariantCulture), 0));
                instrument.Parameters.Add(new Parameter("channel", group.Key.Channel.ToString(CultureInfo.InvariantCulture), 0));
                instrument.Parameters.Add(new Parameter("gain", (gain / 100m).ToString(CultureInfo.InvariantCulture), 0));
                instrument.Parameters.Add(new Parameter("limiter", limiter, 0));
                instrument.Parameters.Add(new Parameter("engine", request.Block.Parameters.FirstOrDefault(p => p.Name == "engine")?.Value ?? "integer", 0));
                // the notes of MapTempoNotes are in bars of four quarters (converted on the song clock), so the player reads them so in every meter
                instrument.Parameters.Add(new Parameter("meter", MidiMeter.Legacy, 0));
                byte[] groupNotes = SerializeNotes(group, ppq, ties);
                MidiPerformanceEvent[] controls = [.. tracks.SelectMany(track => file.Tracks[track].Events)
                    .Where(e => e.Channel == group.Key.Channel && e.Kind is SmfEventKind.ControlChange or SmfEventKind.PitchBend or SmfEventKind.ChannelPressure or SmfEventKind.PolyphonicPressure)
                    .Select(e => new MidiPerformanceEvent(TickToSample(request, file.TicksPerQuarter, tempoMap, tempoElapsed, e.Tick), e.Kind, e.Channel, e.Data1, e.Data2))
                    .OrderBy(e => e.Sample)];
                requests.Add(request with { Block = instrument, Inputs = new Dictionary<string, byte[]> { ["notes"] = groupNotes }, PerformanceEvents = controls });
            }

            return requests;
        }

        private static int TickToSample(RenderRequest request, int ppq, SmfTempo[] tempos, BigInteger[] elapsedAtTempo, long tick)
        {
            int low = 0, high = tempos.Length - 1;
            while (low < high)
            {
                int mid = low + (high - low + 1) / 2;
                if (tempos[mid].Tick <= tick) low = mid; else high = mid - 1;
            }
            BigInteger elapsed = elapsedAtTempo[low] + (BigInteger)(tick - tempos[low].Tick) * tempos[low].MicrosecondsPerQuarter;
            BigInteger sample = elapsed * request.SampleRate / ((BigInteger)ppq * 1_000_000) - (BigInteger)(request.FirstBar - 1) * request.SamplesPerBar;
            return sample <= 0 ? 0 : sample >= request.BarCount * (long)request.SamplesPerBar ? checked(request.BarCount * request.SamplesPerBar) : (int)sample;
        }

        internal static void ApplyControllerGain(short[] samples, IReadOnlyList<(int Sample, int Controller, int Value)> events)
        {
            int volume = 127, expression = 127, eventIndex = 0;
            var ordered = events.OrderBy(e => e.Sample).ToArray();
            for (int i = 0; i < samples.Length; i++)
            {
                while (eventIndex < ordered.Length && ordered[eventIndex].Sample <= i)
                {
                    var ev = ordered[eventIndex++];
                    if (ev.Controller == 7) volume = Math.Clamp(ev.Value, 0, 127);
                    else if (ev.Controller == 11) expression = Math.Clamp(ev.Value, 0, 127);
                }
                int gainQ15 = volume * expression * 32768 / (127 * 127);
                samples[i] = FixedAudio.Clip((long)samples[i] * gainQ15 / 32768);
            }
        }

    }

    private sealed class MidiRender : IBlockRenderer, IBlockRouter
    {
        private static readonly MachineExactRenderer FloatEngine = new(new MidiRender());

        /// <summary>The renderer of a midi-render block: this one, or with <c>engine float</c> the machine-exact one (SF3 fonts).</summary>
        public RoutedRenderer RendererFor(BlockNode block, IReadOnlyDictionary<string, string> songSettings) => new(MachineExactRenderer.IsFloat(block) ? FloatEngine : this, new Dictionary<string, string>(StringComparer.Ordinal));

        public string BlockType => "midi-render";
        public string Id => "builtin.midi-render";
        public string Version => "7/gm" + new SampledInstruments.Gm().Version;   // notes are played with the GM renderer, so its version is part of this one
        public async ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
        {
            if (!r.Inputs.TryGetValue("sequence", out byte[]? sourceBytes))
            {
                if (!r.Inputs.ContainsKey("notes")) throw new AmpleException("AMP5505", "Connect a MIDI sequence or MIDI notes to the converter.");
                return [.. (await new SampledInstruments.Gm().RenderAsync(r, cancellationToken).ConfigureAwait(false)).Where(o => o.Role is not ("send" or "chorus"))];   // the converter has no send outputs
            }
            List<string> warnings = [];
            (var notes, int ppq, string soundFont, int gain, SmfFile file, int[] tracks, HashSet<(int Bar, int Pitch, int Channel)> ties) = AudioNotes(r, sourceBytes, warnings);
            IReadOnlyList<RenderOutput> audio;
            try { audio = await Midi.RenderMidiAudio(r, notes, ppq, soundFont, gain, file, tracks, cancellationToken, ties).ConfigureAwait(false); }
            catch (AmpleException ex) when (ex.DiagnosticCode == "AMP5311" && ex.Message.Contains("pack is not installed", StringComparison.Ordinal))
            {
                audio = [new RenderOutput("audio", InstrumentOut.Silence(checked(r.BarCount * r.SamplesPerBar), r.SampleRate, InstrumentOut.Floats(r.Block.Type, r), cancellationToken))];
                warnings.Add("MIDI audio is silent because the GM SoundFont pack is not installed.");
            }
            warnings.AddRange(audio.Where(o => o.Role == "warnings").SelectMany(o => Encoding.UTF8.GetString(o.Data).Split('\n', StringSplitOptions.RemoveEmptyEntries)));
            return [.. audio.Where(o => o.Role == "audio"), new RenderOutput("warnings", Encoding.UTF8.GetBytes(string.Join('\n', warnings.Distinct(StringComparer.Ordinal))))];
        }

        /// <summary>
        /// The parts of the audio of a midi-render block that plays a sequence (W19): one GM request per bank, program and channel, and whether the sum is
        /// soft-limited; null when it plays notes (then it is the GM player itself). Build renders the same parts.
        /// </summary>
        internal static (IReadOnlyList<RenderRequest> Parts, bool SoftLimit)? AudioParts(RenderRequest r)
        {
            if (!r.Inputs.TryGetValue("sequence", out byte[]? sourceBytes)) return null;
            (var notes, int ppq, string soundFont, int gain, SmfFile file, int[] tracks, HashSet<(int Bar, int Pitch, int Channel)> ties) = AudioNotes(r, sourceBytes, []);
            string limiter = Midi.LimiterOf(r);
            return (Midi.GroupRequests(r, notes, ppq, soundFont, gain, file, tracks, ties, limiter), limiter == "soft");
        }

        // the notes of the sequence as the audio plays them (the tempo map of the file, ties over the bar lines, the bank and program overrides), with the warnings
        private static (IReadOnlyList<(int Bar, int Pitch, long Beat, long Length, int Velocity, int Channel, int Bank, int Program)> Notes, int Ppq, string SoundFont,
            int Gain, SmfFile File, int[] Tracks, HashSet<(int Bar, int Pitch, int Channel)> Ties) AudioNotes(RenderRequest r, byte[] sourceBytes, List<string> warnings)
        {
            SmfFile file;
            try { file = SmfReader.Parse(sourceBytes, SmfLimits.Standard); }
            catch (SmfFormatException ex) { throw new AmpleException("AMP5501", ex.Message); }
            int[] tracks = Midi.Tracks(r, file);
            int ppq = file.TicksPerQuarter;
            List<(long StartTick, long EndTick, int Pitch, int Velocity, int Channel, int Bank, int Program)> sourceNotes = [];
            if (Midi.OtherMeter(r, file))
                warnings.Add("the meter of the MIDI file differs from the meter of the song: the audio follows the time of the file, so it does not fall on the bar lines "
                    + "of the song (write meter on the composition line)");
            if (file.Tracks.SelectMany(t => t.Events).Any(e => e.Kind == SmfEventKind.ControlChange && e.Data1 is not (0 or 7 or 11 or 32 or 64 or 120 or 121 or 123))) warnings.Add("Some MIDI controllers are preserved by the sequence but not applied to audio");
            if (file.Tracks.SelectMany(t => t.Events).Any(e => e.Kind is SmfEventKind.PolyphonicPressure or SmfEventKind.ChannelPressure)) warnings.Add("MIDI pressure events are preserved by the sequence but not applied to audio");
            foreach (int index in tracks)
            {
                MidiNotePairing pairing = MidiNotePairer.Pair(file.Tracks[index], index);
                warnings.AddRange(pairing.Warnings);
                sourceNotes.AddRange(pairing.Notes.Select(Midi.SourceNote));
            }
            int gain = Math.Clamp(Decibels.Hundredths(r.Block.Parameters.FirstOrDefault(p => p.Name == "gain")?.Value, 0),
                -2400, FixedAudio.WideMaxDb * 100);   // hundredths of a dB
            string soundFont = r.Block.Parameters.FirstOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"') ?? "pack:musescore-general";
            // the part of a note after a bar line continues the note (it is not struck again), as in the midi block
            HashSet<(int Bar, int Pitch, int Channel)> ties = [];
            IReadOnlyList<(int Bar, int Pitch, long Beat, long Length, int Velocity, int Channel, int Bank, int Program)> notes = Midi.MapTempoNotes(r, file, sourceNotes, ppq, warnings, ties);
            int? bankOverride = SourceOverride(r, "bank", 16_383), programOverride = SourceOverride(r, "program", 127);
            if (bankOverride is not null || programOverride is not null) notes = [.. notes.Select(n => (n.Bar, n.Pitch, n.Beat, n.Length, n.Velocity, n.Channel, bankOverride ?? n.Bank, programOverride ?? n.Program))];
            return (notes, Midi.AudioPpq(r, ppq), soundFont, gain, file, tracks, ties);
        }

        private static int? SourceOverride(RenderRequest request, string name, int maximum)
        {
            string value = request.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? "source";
            if (value.Equals("source", StringComparison.OrdinalIgnoreCase)) return null;
            if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) && parsed <= maximum) return parsed;
            throw new AmpleException("AMP5503", $"The MIDI {name} override must be 'source' or an integer from 0 to {maximum}.");
        }
    }

    private sealed class Drums : IBlockRenderer
    {
        public string BlockType => "drums";

        public string Id => "builtin.drums";

        public string Version => "12";   // 11: name_vN without _rN is round robin 1, name_rN alone is round robin N; 12: without steps a bar has four
        // steps per beat in ample 2 (12 in 3/4); ample 1 writes steps 16 in other meters

        /// <summary>The two named patterns as grids (the sound they have when a bar does not have the usual number of steps).</summary>
        private static readonly Dictionary<string, string> NamedGrids = new(StringComparer.Ordinal)
        {
            ["beat-A"] = "kick:x.......x....... snare:....x.......x... hat:x.x.x.x.x.x.x.x.",
            ["beat-B"] = "kick:x.....x.x.....x. snare:....x.......x... hat:x.x.x.x.x.x.x.x.",
        };

        /// <summary>One voice of the built-in sound: a pitched hit that falls (kick, toms) or a burst of noise, how many steps it lasts, and how loud it is.</summary>
        private readonly record struct DrumVoice(bool Tonal, int Steps, int Amp, long High, long Drop);

        /// <summary>One hit of a voice grid, collected first so that a choke rule can cut it short.</summary>
        private sealed record GridHit(int At, string Voice, DrumVoice Kind, int Length, int Amp);

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
        {
            r = r with { Stop = cancellationToken };
            if (DrumKits.MissingKit(r.Block, r.ProjectRoot, r.AmpleRoot, r.Blocks) is { } missing)
            {
                // a kit that cannot be found plays silence, with the warning of AMP1129 (the checks of the editors and the CLI say the same); never the built-in sound
                RenderOutput warning = new("warnings", Encoding.UTF8.GetBytes($"AMP1129: the kit '{missing}' is not found; the block plays silence."));
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>(
                    [new RenderOutput("audio", SilentDrums(r, cancellationToken)), warning, .. ChokeTimes.Outputs(r, [])]);
            }

            if (DrumKitSources.IsSynth(DrumKitSources.KitOf(r.Block)))
            {
                // the voices of a drum-voice block or of a file, made with the seed of this block (as a .ampledrum kit)
                string source = DrumKitSources.KitOf(r.Block);
                (IReadOnlyDictionary<string, Ample.Audio.Voice.DrumVoiceSpec> voices, IReadOnlyList<string> kitWarnings) =
                    DrumKitSources.VoicesOf(source, r.ProjectRoot, r.Blocks, r.Block.Name);
                SampleSet made = DrumVoiceRenderer.SetOfSource(r, source, voices);
                return DrumVoiceRenderer.WithWarnings(SampledInstruments.Drums(r, made.Folder, made), kitWarnings);
            }

            if (SampleSet.FolderOf(r.ProjectRoot, r.AmpleRoot, r.Block) is { } folder)
            {
                return SampledInstruments.Stereo(r, pass => SampledInstruments.Drums(pass, folder));
            }

            string? kitName = DrumKits.NameOf(r.Block);
            if (kitName is null)
            {
                // pack:big-rusty and a .ampledrum file that FolderOf did not find: the folder rules say why (the pack is not installed, the file is not there)
                string? asked = r.Block.Parameters.LastOrDefault(p => p.Name == "kit")?.Value.Trim().Trim('"');
                if (asked == DrumKits.Rusty) _ = SampleSet.ResolveFolder(r.ProjectRoot, r.AmpleRoot, DrumKits.RustyFolder);
                throw new AmpleException("AMP5351", $"{r.Block.Name}: the kit {asked} is not usable.");
            }

            if (kitName != DrumKits.Legacy)
            {
                SampleSet set = DrumVoiceRenderer.SetOfKit(r, kitName);
                return SampledInstruments.Drums(r, set.Folder, set);
            }

            if (Ample.Language.ChokeGroup.Voices(r.Block).Count > 0)
            {
                throw new AmpleException("AMP5351", $"{r.Block.Name}: the kit {DrumKits.Legacy} has no choke groups; choose another kit or remove the choke sections of the voices.");
            }

            List<int> patterns = [];
            List<ToneHit> tones = HitsOf(r, patterns);
            BarGrid grid = new(r, SampledInstruments.DrumSteps(r));
            if (InstrumentOut.Floats("drums", r)) return Warned(FloatAudio(r, tones, 0));
            short[] buf = Buffer(r);
            ToneHit.AddInto(buf, tones, r.Stop);
            return Warned(Audio(r, "audio", buf));

            async ValueTask<IReadOnlyList<RenderOutput>> Warned(ValueTask<IReadOnlyList<RenderOutput>> made) =>
                grid.Warned(await made.ConfigureAwait(false), patterns.DefaultIfEmpty(0).Max());
        }

        private static byte[] SilentDrums(RenderRequest r, CancellationToken cancellationToken) =>
            InstrumentOut.Floats("drums", r)
                ? InstrumentOut.Silence(r.BarCount * r.SamplesPerBar, r.SampleRate, true, cancellationToken)
                : Wav.Encode(Buffer(r), r.SampleRate, cancellationToken);

        /// <summary>
        /// The hits of the built-in drums in the order the take adds them: the hits of beat-A and beat-B bar by bar, then the hits of the voice grids (after the
        /// choke rules). Each noise hit gets the block's noise stream where the renderer reached it.
        /// </summary>
        /// <param name="r">The request.</param>
        /// <param name="patterns">Gets the steps of every pattern that plays, for the warning of a shorter bar; or null.</param>
        internal static List<ToneHit> HitsOf(RenderRequest r, List<int>? patterns = null)
        {
            List<ToneHit> tones = [];
            int total = r.BarCount * r.SamplesPerBar;
            string writtenPattern = r.Block.Parameters.FirstOrDefault(p => p.Name == "pattern")?.Value ?? "beat-A";
            string pattern = DrumHelpers.PatternOf(r.Block, writtenPattern, SampledInstruments.DrumSteps(r), r.BaseBeats);   // NT12: voice lines become grids
            string ParamText(string name) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value ?? string.Empty;
            int Percent(string name, int maximum) => double.TryParse(ParamText(name).Trim().Trim('"').TrimEnd('%', ' '), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? Math.Clamp((int)v, 0, maximum) : 0;
            DrumSong song = DrumSong.Parse(ParamText("patterns"), ParamText("song"), ["beat-A", "beat-B"]);
            IReadOnlyList<string> sequence = song.Expand();
            Ample.Audio.Random.StableRng noise = new(r.Seed), jitter = new(r.Seed + 1);
            int swing = Math.Clamp(Decibels.Hundredths(ParamText("swing"), 0), 0, Swing.MaxHundredths);   // hundredths of a percent
            int human = Percent("humanize", 100);
            int nudge = DrumGrid.Nudge(ParamText("nudge"));
            long? seed = DrumGrid.Seed(ParamText("seed"));
            int stepsInBar = SampledInstruments.DrumSteps(r);   // 16 in 4/4, 12 in 3/4, or the steps parameter
            BarGrid grid = new(r, stepsInBar);
            bool plainSteps = stepsInBar == Math.Max(1, (int)Math.Round(4 * r.BaseBeats));   // the steps of a bar are the usual ones: beat-A and beat-B keep their own sound
            bool feel = Ample.Language.DrumFeel.Moves(r.Block, r.AmpleVersion);
            SampleMath math = SampleMath.Of(r);   // #2515: the level of a hit   // #2601: swing and humanize move beat-A and beat-B too (ample 3)
            Dictionary<string, int> barsPlayed = new(StringComparer.Ordinal);
            List<GridHit> hits = [];
            // a range build goes through the bars of the block before the range as well, so that what depends on the bars before (where a long grid is, the bars of the song of
            // patterns, the humanize and the noise streams, a hit that rings on) is what the full build has; the hits that end before the range are left out at the end
            IReadOnlyList<ClipPlace>? places = ClipPlaces.Of(r.Block);
            int firstSample = grid.First;   // the start of the song, as a sample of the range (0 in a full build)
            foreach (int bar in grid.Bars(before: true))   // one bar after the range as well: a hit of it may start early (humanize, nudge)
            {
                int inBar = grid.Count(bar);   // as many as stepsInBar, but for a bar of another meter
                int own = ClipPlaces.SourceBar(places, bar);   // placements restart: the song and a long grid begin again at every placement
                if (places is not null && own == 1) barsPlayed.Clear();
                string barPattern = DrumSong.NameAtBar(sequence, (own == 0 ? bar : own) - 1);
                if (song.IsRest(barPattern)) continue;
                string chosen = barPattern == DrumSong.MainName ? pattern : song.Patterns.TryGetValue(barPattern, out string? definedGrid) ? definedGrid : barPattern;
                string named = chosen.Trim().Trim('"');
                if (!plainSteps && NamedGrids.TryGetValue(named, out string? namedGrid))
                {
                    chosen = namedGrid;   // beat-A and beat-B as grids, so that they follow the steps of the bar
                }

                int played = barsPlayed.GetValueOrDefault(chosen);
                barsPlayed[chosen] = played + 1;
                if (chosen.Contains(':', StringComparison.Ordinal))
                {
                    // voice grids (kick:x...x... snare:....x...): the steps are used, as with a sample kit: sixteen steps in a 4/4 bar, a shorter grid repeats inside the bar,
                    // a longer grid goes on over the next bars (32 steps are two bars)
                    foreach ((string voice, string steps, int levelDb, int ownSwing, bool mute) in GridVoices(chosen))
                    {
                        if (mute)
                        {
                            continue;
                        }

                        DrumVoice kind = VoiceOf(voice);
                        IReadOnlyList<DrumStep> cells = DrumGrid.ParseLenient(steps);
                        patterns?.Add(cells.Count);
                        ulong? chanceKey = null;
                        for (int s = 0; s < inBar; s++)
                        {
                            int step = grid.Length(bar, s);
                            DrumStep cell = cells[(cells.Count <= stepsInBar ? s : (played * stepsInBar) + s) % cells.Count];
                            if (!GridLevel(cell.Level, out int level))
                            {
                                continue;
                            }

                            // NT11: a hit with a chance plays when the one keep-or-drop rule says so, on the step counted from the start of the song
                            if (cell.Chance > 0 && !DrumGrid.Plays(chanceKey ??= DrumGrid.VoiceKey(seed, r.Seed, voice), ((long)(bar - 1) * stepsInBar) + s, cell.Chance))
                            {
                                continue;
                            }

                            int at = grid.At(bar, s) + (int)Swing.Offset(step, s, ownSwing >= 0 ? ownSwing : swing) + DrumGrid.NudgeOffset(step, cell.Nudge, nudge);
                            double loudness = level / 100.0 * math.Pow(10, levelDb / 2000.0);
                            if (human > 0)
                            {
                                loudness *= 1 + (((long)((jitter.Next() >> 40) % 2001) - 1000) * human / 500_000.0);      // up to 20 % louder or softer at humanize 100
                                at += (int)((((long)((jitter.Next() >> 40) % 1001)) - 500) * human * r.SampleRate / 10_000_000);   // up to 5 ms early or late at humanize 100
                            }

                            int length = step * (kind.Steps + cell.Extra);
                            if (cell.Flam) hits.Add(new GridHit(Math.Max(firstSample, at - (step / 4)), voice, kind, length, (int)(kind.Amp * loudness * 0.4)));   // the grace hit
                            if (cell.Roll > 1)
                            {
                                // NT11: a roll is the one ratchet rule of the note pipelines, on the frames of the step
                                foreach (PipeNote piece in NotePipeline.Ratchet(new PipeNote(at, step, 60, 100, string.Empty, string.Empty), cell.Roll, cell.RollStep))
                                {
                                    int pieceLength = (int)Math.Max(1, piece.Len * (kind.Steps + cell.Extra));
                                    hits.Add(new GridHit(Math.Max(firstSample, (int)piece.At), voice, kind, pieceLength, (int)(kind.Amp * (piece.Vel == 100 ? loudness : loudness * piece.Vel / 100))));
                                }

                                continue;
                            }

                            hits.Add(new GridHit(Math.Max(firstSample, at), voice, kind, length, (int)(kind.Amp * loudness)));
                        }
                    }

                    continue;
                }

                int[] kick = named == "beat-B" ? [0, 6, 8, 14] : [0, 8];
                patterns?.Add(stepsInBar);
                for (int s = 0; s < inBar; s++)
                {
                    int step = grid.Length(bar, s), at = grid.At(bar, s);
                    if (kick.Contains(s))
                    {
                        Beat(s, step, at, step * 4, true, 30000, 60_000_000, 40_000_000);
                    }

                    if (s is 4 or 12)
                    {
                        Beat(s, step, at, step * 3, false, 18000);
                    }

                    if (s % 2 == 0)
                    {
                        Beat(s, step, at, step, false, 6000);
                    }
                }
            }

            hits.RemoveAll(h => h.At >= total);   // the hits of the bar after the range that start after it

            // a hit of the built-in beat-A or beat-B: on the step (ample 1 and 2, feel ample-legacy-v0.2.2), or swung and humanized as a grid hit is (feel all, #2601)
            void Beat(int s, int step, int at, int length, bool tonal, int amp, long high = 60_000_000, long drop = 40_000_000)
            {
                if (feel)
                {
                    at += (int)Swing.Offset(step, s, swing);
                    if (human > 0)
                    {
                        amp = (int)(amp * (1 + (((long)((jitter.Next() >> 40) % 2001) - 1000) * human / 500_000.0)));
                        at += (int)((((long)((jitter.Next() >> 40) % 1001)) - 500) * human * r.SampleRate / 10_000_000);
                    }

                    at = Math.Max(firstSample, at);
                }

                Hit(tones, total, at, length, tonal, amp, noise, high, drop);
            }
            // choke: the voice before the colon is cut short by the next hit of any voice after it (open:hat cuts an open hat when a closed hat is struck)
            Dictionary<string, string[]> choke = ChokeRules(ParamText("choke"));
            if (ParamText("choke-fade").Trim().Trim('"').Length > 0)
            {
                // the sound of 0.1.32 cuts a hit short without a fade, byte for byte as it did; a fade needs a kit
                throw new AmpleException("AMP5351", $"{r.Block.Name}: choke-fade needs a kit; {DrumKits.Legacy} cuts without a fade");
            }

            foreach (GridHit hit in hits)
            {
                int length = hit.Length;
                if (choke.TryGetValue(hit.Voice, out string[]? cutters))
                {
                    int next = hits.Where(h => h.At > hit.At && cutters.Contains(h.Voice)).Select(h => h.At).DefaultIfEmpty(int.MaxValue).Min();
                    length = Math.Min(length, Math.Max(1, next - hit.At));
                }

                Hit(tones, total, hit.At, length, hit.Kind.Tonal, hit.Amp, noise, hit.Kind.High, hit.Kind.Drop);
            }

            tones.RemoveAll(t => t.Start + t.Total <= 0);   // a hit of the bars before the range that has rung out before it starts
            return tones;
        }

        /// <summary>A live hit (W20): a General MIDI drum note as the voice of the built-in sound (36 kick, 38 snare, 42 hat, 46 open hat, toms, clap, rim, cymbals).</summary>
        internal static DrumHit Live(RenderRequest r, int pitch, int velocity, ulong count)
        {
            DrumVoice kind = VoiceOf(Voice(pitch));
            int step = new BarGrid(r, SampledInstruments.DrumSteps(r)).Length(1, 0);
            Ample.Audio.Random.StableRng noise = new(r.Seed ^ (count * 0x9E3779B97F4A7C15UL));
            return new DrumHit(0, Math.Max(1, step * kind.Steps), kind.Tonal, (int)((long)kind.Amp * velocity / 127), noise, kind.High, kind.Drop, pitch);
        }

        /// <summary>The voice a General MIDI drum note plays (live notes of the drums and of a kit, W20, W21).</summary>
        /// <param name="pitch">The MIDI pitch.</param>
        /// <returns>The voice name.</returns>
        internal static string Voice(int pitch) => DrumNoteMap.Gm(pitch);

        /// <summary>The built-in voices: kick and toms are pitched hits that fall, the others bursts of noise of different length (a rim is a click, a clap a short burst, a crash a long one). A voice the built-in sound does not know sounds like a closed hat.</summary>
        private static DrumVoice VoiceOf(string voice)
        {
            if (voice.StartsWith("kick", StringComparison.Ordinal) || voice == "bd") return new DrumVoice(true, 4, 30000, 60_000_000, 40_000_000);
            if (voice.StartsWith("snare", StringComparison.Ordinal) || voice == "sd") return new DrumVoice(false, 3, 18000, 0, 0);
            if (voice.Contains("tom", StringComparison.Ordinal)) return new DrumVoice(true, 4, 22000, voice.Contains("low", StringComparison.Ordinal) ? 90_000_000 : voice.Contains("hi", StringComparison.Ordinal) ? 160_000_000 : 120_000_000, 55_000_000);
            if (voice.Contains("clap", StringComparison.Ordinal)) return new DrumVoice(false, 2, 16000, 0, 0);
            if (voice.Contains("rim", StringComparison.Ordinal)) return new DrumVoice(false, 1, 14000, 0, 0);
            if (voice.Contains("open", StringComparison.Ordinal) || voice == "oh") return new DrumVoice(false, 4, 6000, 0, 0);
            if (voice.Contains("ride", StringComparison.Ordinal) || voice.Contains("crash", StringComparison.Ordinal) || voice.Contains("cymbal", StringComparison.Ordinal)) return new DrumVoice(false, 8, 5000, 0, 0);
            return new DrumVoice(false, 1, 6000, 0, 0);
        }

        /// <summary>The choke text ("open:hat,pedal; ...") as voice to the voices that cut it.</summary>
        private static Dictionary<string, string[]> ChokeRules(string text)
        {
            Dictionary<string, string[]> rules = new(StringComparer.Ordinal);
            foreach (Ample.Language.DrumChoke.Rule rule in Ample.Language.DrumChoke.Rules(text))
            {
                if (rule.HasColon && rule.Voice.Length > 0) rules[rule.Voice] = rule.Closers;
            }

            return rules;
        }

        /// <summary>The voices of a grid text ("kick:x...x...@l-3,s30 snare:....x..."): the lower-case voice name, its steps, and its options after an @: m (mute), l (level in dB), s (swing). The pan and tune options belong to a sample kit and are not used here.</summary>
        private static List<(string Voice, string Steps, int LevelDb, int Swing, bool Mute)> GridVoices(string text)
        {
            List<(string Voice, string Steps, int LevelDb, int Swing, bool Mute)> voices = [];
            foreach (string part in text.Trim().Trim('"').Split([' ', '|', ';'], StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = part.IndexOf(':', StringComparison.Ordinal);
                if (colon <= 0)
                {
                    continue;
                }

                string steps = part[(colon + 1)..];
                int levelDb = 0, swing = -1;
                bool mute = false;
                int at = steps.IndexOf('@', StringComparison.Ordinal);
                if (at >= 0)
                {
                    foreach (string option in steps[(at + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (option == "m")
                        {
                            mute = true;
                        }
                        else if (option.Length > 1 && option[0] == 'l' && Decibels.Hundredths(option[1..], int.MinValue) is int l && l != int.MinValue)
                        {
                            levelDb = Math.Clamp(l, -2400, 1200);   // hundredths of a dB
                        }
                        else if (option.Length > 1 && option[0] == 's' && Decibels.Hundredths(option[1..], -1) is int sw && sw >= 0)
                        {
                            swing = Math.Clamp(sw, 0, 6000);   // hundredths of a percent
                        }
                    }

                    steps = steps[..at];
                }

                if (steps.Length > 0)
                {
                    voices.Add((part[..colon].ToLowerInvariant(), steps, levelDb, swing, mute));
                }
            }

            return voices;
        }

        /// <summary>The loudness of a grid character in percent: x a hit, X an accent, o a ghost, 1 to 9 a velocity; a . (or anything else) is a rest.</summary>
        private static bool GridLevel(char c, out int level)
        {
            level = c switch { 'x' => 100, 'X' => 127, 'o' => 40, >= '0' and <= '9' => (c - '0') * 100 / 9, _ => 0 };
            return level > 0;
        }

        // one hit: a noise hit takes the noise stream as it is now, and the stream goes on past the numbers the hit uses inside the take
        private static void Hit(
            List<ToneHit> played, int total, int start, int length, bool tonal, int amp, Ample.Audio.Random.StableRng noise, long high = 60_000_000, long drop = 40_000_000)
        {
            played.Add(new DrumHit(start, length, tonal, amp, tonal ? null : noise, high, drop, 0));
            if (tonal) return;
            for (int i = 0; i < length && start + i < total; i++) noise.Next();
        }
    }

    private sealed class Bass : IBlockRenderer
    {
        public string BlockType => "bass";

        public string Id => "builtin.bass";

        public string Version => "7";   // 7: name_vN without _rN is round robin 1, name_rN alone is round robin N

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
        {
            r = r with { Stop = cancellationToken };
            if (SampleSet.FolderOf(r.ProjectRoot, r.AmpleRoot, r.Block) is { } folder)
            {
                return SampledInstruments.Stereo(r, pass => SampledInstruments.Bass(pass, folder));
            }

            if (InstrumentOut.Floats(BlockType, r)) return FloatAudio(r, HitsOf(r), ToneGain(r));
            short[] buf = Buffer(r);
            ToneHit.AddInto(buf, HitsOf(r), r.Stop);
            return Audio(r, "audio", WithGain(r, buf));
        }

        /// <summary>The hits of the built-in bass in the order the take adds them: per bar the lowest note an octave down, one falling square per beat.</summary>
        internal static List<ToneHit> HitsOf(RenderRequest r)
        {
            List<ToneHit> hits = [];
            SampledInstruments.Humanizer human = HumanizerOf(r);
            BarGrid grid = new(r, 1);
            RenderRequest inBars = BarGrid.InBars(r);
            foreach (int bar in grid.Bars(before: false))
            {
                int[] notes = Notes(inBars, bar);
                if (notes.Length == 0)
                {
                    continue;
                }

                int pitch = notes.Min() - 12;
                uint inc = FixedAudio.Increment(pitch, r.SampleRate);
                uint phase = 0;   // the phase goes on from beat to beat in the bar
                int end = grid.Start(bar + 1);
                for (int b = 0; b < (int)Math.Ceiling(r.Span is null ? r.BeatsPerBar : r.BeatsOf(bar)); b++)
                {
                    (int offset, int loud) = human.On ? human.Next() : (0, 32768);
                    int from = BarGrid.Beat(r, bar, b), beat = r.Span is null ? (int)(r.SamplesPerBar / r.BeatsPerBar) : Math.Max(1, BarGrid.Beat(r, bar, b + 1) - from);
                    int count = Math.Max(0, Math.Min(beat, end - from));
                    long start = (long)from + offset;
                    hits.Add(new BassHit(start, count, inc, phase, beat, loud, pitch + 12));
                    phase += inc * (uint)count;
                }
            }

            return hits;
        }

        /// <summary>A live note of the bass (W18): the note an octave down, falling over a second.</summary>
        internal static BassHit Live(int rate, int pitch, int velocity) =>
            new BassHit(0, rate, FixedAudio.Increment(pitch - 12, rate), 0, rate, velocity * 32768 / 127, pitch);
    }

    private sealed class Piano : IBlockRenderer
    {
        public string BlockType => "piano";

        public string Id => "builtin.piano";

        public string Version => "8";   // 8: name_vN without _rN is round robin 1, name_rN alone is round robin N

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
        {
            r = r with { Stop = cancellationToken };
            if (SampleSet.FolderOf(r.ProjectRoot, r.AmpleRoot, r.Block) is { } folder)
            {
                return SampledInstruments.Stereo(r, pass => SampledInstruments.Keys(pass, folder));
            }

            if (InstrumentOut.Floats(BlockType, r)) return FloatAudio(r, HitsOf(r), ToneGain(r));
            short[] buf = Buffer(r);
            ToneHit.AddInto(buf, HitsOf(r), r.Stop);
            return Audio(r, "audio", WithGain(r, buf));
        }

        /// <summary>The notes of the built-in piano in the order the take adds them (bar by bar, in the order of the notes input).</summary>
        internal static List<ToneHit> HitsOf(RenderRequest r)
        {
            List<ToneHit> hits = [];
            SampledInstruments.Humanizer human = HumanizerOf(r);
            // the pieces in play order, on the grid (before humanize); a tied piece that goes on with an earlier one makes that note longer (ample 2, TieJoin)
            List<(int Note, long Start, int Length)> pieces = [];
            List<(long Start, long End, int Pitch, bool Tied, int Channel)> spans = [];
            foreach (int bar in r.ActiveBars.Where(b => b >= r.FirstBar && b < r.FirstBar + r.BarCount).Order())
            {
                int barStart = (bar - r.FirstBar) * r.SamplesPerBar;
                foreach ((int note, double beat, double beats, _, bool tied, int channel) in TiedNoteEvents(r, bar))
                {
                    long start = barStart + (int)(beat * r.SamplesPerBar / r.BeatsPerBar);
                    int length = Math.Max(1, (int)(beats * r.SamplesPerBar / r.BeatsPerBar));
                    pieces.Add((note, start, length));
                    spans.Add((start, start + length, note, tied, channel));
                }
            }

            int[] heads = TieJoin.Restrikes(r) ? [.. Enumerable.Repeat(-1, pieces.Count)] : TieJoin.Heads(spans);
            long[] ends = [.. spans.Select(s => s.End)];
            for (int i = 0; i < pieces.Count; i++)
            {
                if (heads[i] >= 0) ends[heads[i]] = Math.Max(ends[heads[i]], spans[i].End);
            }

            for (int i = 0; i < pieces.Count; i++)
            {
                if (heads[i] >= 0) continue;
                (int note, long at, _) = pieces[i];
                (int offset, int loud) = human.On ? human.Next() : (0, 32768);
                int start = (int)Math.Max(0, at + offset);
                int length = (int)Math.Max(1, ends[i] - at);
                hits.Add(new PianoHit(start, length, FixedAudio.Increment(note, r.SampleRate), loud, note));
            }

            return hits;
        }

        /// <summary>A live note of the piano (W18): it falls to nothing over two seconds.</summary>
        internal static PianoHit Live(int rate, int pitch, int velocity) =>
            new PianoHit(0, 2 * rate, FixedAudio.Increment(pitch, rate), velocity * 32768 / 127, pitch);
    }

    private sealed class Mixer(string blockType) : IBlockRenderer
    {
        public string BlockType => blockType;

        public string Id => "builtin." + blockType;

        public string Version => blockType == "bus" ? "3" : "4";   // 2 and 4: a gain with a decimal part is rounded, it was 0 dB; bus 3: the gain follows a curve

        // the frames a mix adds up at a time (plan D step 10): its sums are this long, not as long as the song
        private const int MixChunk = MixChunkFrames;

        /// <summary>The positions of the mix that an input covers: where it starts in the range, and the positions it overlaps (all of the input when it is padded to the range already).</summary>
        private static (int From, int To, long Offset) Overlap(RenderRequest r, int k, int mixLength, int inputLength)
        {
            long offset = r.Placements is not null && r.Placements.TryGetValue("in" + k, out InputPlacement? place) ? place.OffsetSamples : 0;
            long from = Math.Max(0, offset), to = Math.Min(mixLength, offset + inputLength);
            return to <= from ? (0, 0, offset) : ((int)from, (int)to, offset);
        }

        /// <summary>
        /// The mix of an ample 2 song in float (twin: <c>floatMix</c> in web/lib/float-take.mjs): each input times its gain and pan as one factor
        /// (gain x pan scale / 32768^2, from the same Q15 tables as the 16-bit mix), summed in double in the order of the inputs, times the bus gain; no soft knee.
        /// </summary>
        internal static byte[] FloatMix(
            RenderRequest r, int mixLength, Func<int, int> gainOf, Func<int, int> panOf, bool stereo, bool mono, int busGain, int[]? busCurve, ChannelCurves? channels = null)
        {
            // a chunk at a time, written straight into the take (plan D step 10): every sample is the same sum in the same order of inputs as over the whole mix,
            // without two arrays of doubles as long as the song
            bool two = stereo && !mono;
            long origin = (long)(r.FirstBar - 1) * r.SamplesPerBar;   // the song sample of the first one of the mix, for the curves of the inputs
            int top = MixChannels.Top(r.Block);   // the inputs that exist: 16, or more when the block has more
            byte[] take = FloatTake.Header(mixLength, two, r.SampleRate);
            double[] sum = new double[Math.Min(MixChunk, mixLength)];
            double[]? rightSum = stereo ? new double[sum.Length] : null;
            for (int c0 = 0; c0 < mixLength; c0 += MixChunk)
            {
                int n = Math.Min(MixChunk, mixLength - c0);
                Array.Clear(sum, 0, n);
                if (rightSum is not null) Array.Clear(rightSum, 0, n);
                for (int k = 1; k <= top; k++)
                {
                    if (!r.Inputs.TryGetValue("in" + k, out byte[]? data)) continue;
                    int gain = gainOf(k);
                    FloatTake.FloatView input = new(data);   // read in place: no copy of the input (plan D step 10)
                    (int from, int to, long shift) = Overlap(r, k, mixLength, input.Frames);
                    int a = Math.Max(from, c0), b = Math.Min(to, c0 + n);
                    if (rightSum is not null)
                    {
                        int pan = panOf(k);
                        int leftScale = pan == 0 ? 32768 : (int)Math.Min(32768, (long)PanTable.LeftGainCenti(pan) * 32768 / PanTable.LeftGain(0));
                        int rightScale = pan == 0 ? 32768 : (int)Math.Min(32768, (long)PanTable.RightGainCenti(pan) * 32768 / PanTable.RightGain(0));
                        if (channels?.Moves(k) == true)
                        {
                            // a level or a pan that follows a curve: the same factor, worked out at every sample
                            for (int i = a; i < b; i++)
                            {
                                int at = (int)(i - shift), level = channels.Gain(k, origin + i, gain);
                                sum[i - c0] += input.Left(at) * ((double)channels.Left(k, origin + i, leftScale) * level / (32768.0 * 32768.0));
                                rightSum[i - c0] += input.Right(at) * ((double)channels.Right(k, origin + i, rightScale) * level / (32768.0 * 32768.0));
                            }

                            continue;
                        }

                        double leftFactor = (double)leftScale * gain / (32768.0 * 32768.0), rightFactor = (double)rightScale * gain / (32768.0 * 32768.0);
                        for (int i = a; i < b; i++)
                        {
                            int at = (int)(i - shift);
                            sum[i - c0] += input.Left(at) * leftFactor;
                            rightSum[i - c0] += input.Right(at) * rightFactor;
                        }

                        continue;
                    }

                    // a mono mix of a stereo input takes the mean of its sides, as the 16-bit mix does when it decodes the input to mono
                    double factor = gain / 32768.0;
                    for (int i = a; i < b; i++)
                    {
                        int at = (int)(i - shift);
                        if (channels is not null) factor = channels.Gain(k, origin + i, gain) / 32768.0;
                        sum[i - c0] += ((input.Left(at) + (double)input.Right(at)) / 2) * factor;
                    }
                }

                if (rightSum is not null && mono)
                {
                    for (int j = 0; j < n; j++) sum[j] = (sum[j] + rightSum[j]) / 2;
                }

                for (int j = 0; j < n; j++)
                {
                    int i = c0 + j;
                    double bus = (busCurve is null ? busGain : busCurve[i]) / 32768.0;   // a bus curve: one gain per sample
                    FloatTake.Write(take, i, 0, two, (float)(sum[j] * bus));
                    if (two) FloatTake.Write(take, i, 1, true, (float)(rightSum![j] * bus));
                }
            }

            return take;
        }

        /// <summary>
        /// Folds the fader of a bus or mixer into its gain: a fixed fader multiplies <paramref name="busGain"/> (or each sample of <paramref name="busCurve"/>), a moving
        /// one makes a curve of one Q15 gain per sample (the gain times the knob at that song sample). Not written or at 100 %: nothing changes.
        /// </summary>
        /// <returns>Whether the mix is scaled by the fader.</returns>
        internal static bool Faded(RenderRequest r, int mixLength, bool muted, ref int busGain, ref int[]? busCurve)
        {
            string Text(string name) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;
            Fader? fader = muted ? null : Fader.Of(Text("fader"), Text("fader-curve"), r.SamplesPerBar, r.SampleRate);
            if (fader is null) return false;
            if (fader.Fixed is int still)
            {
                if (busCurve is null) busGain = (int)((long)busGain * still / 32768);
                else for (int i = 0; i < busCurve.Length; i++) busCurve[i] = (int)((long)busCurve[i] * still / 32768);
                return true;
            }

            long origin = (long)(r.FirstBar - 1) * r.SamplesPerBar;
            int[] curve = busCurve ?? new int[mixLength];
            for (int i = 0; i < mixLength; i++) curve[i] = (int)((long)(busCurve is null ? busGain : curve[i]) * fader.At(origin + i) / 32768);
            busCurve = curve;
            return true;
        }

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
        {
            string[] gains = (r.Block.Parameters.FirstOrDefault(p => p.Name == "gains")?.Value ?? "0 0 0 0").Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int mixLength = r.BarCount * r.SamplesPerBar;   // the length of the mix
            int top = MixChannels.Top(r.Block);   // the inputs that exist: 16, or more when the block has more
            long[] sum = ScratchPool.Rent<long>(Math.Min(MixChunk, mixLength), clear: true);   // scratch: one chunk of the mix at a time (plan D step 10)
            long[]? rightRented = null;
            try
            {
                // pan (left, centre, right or a number from -32 to 32 per input) and channels stereo make the mix stereo even when every input is mono; without them the mix is as before
                string[] pans = (r.Block.Parameters.FirstOrDefault(p => p.Name == "pan")?.Value ?? "c").Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries);
                string? Written(string name) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value;
                // the level and the pan of one input as parameters of their own (gain2, pan2): they go before the item of the list, and can follow a curve
                string? Level(int k) => MixChannels.Own(Written, "gain", k) is { } own ? ChannelCurves.IsCurve(own) ? "0" : own : k - 1 < gains.Length ? gains[k - 1] : null;
                string? Place(int k) => MixChannels.Own(Written, "pan", k) is { } own ? ChannelCurves.IsCurve(own) ? "c" : own : k - 1 < pans.Length ? pans[k - 1] : null;
                int PanOf(int k) => Place(k) is { } place
                    ? place.ToLowerInvariant() switch
                    {
                        "l" or "left" => -(PanTable.Range * 100),
                        "r" or "right" => (PanTable.Range * 100),
                        "c" or "centre" or "center" => 0,
                        var text => Math.Clamp(Decibels.Hundredths(text, 0), -(PanTable.Range * 100), (PanTable.Range * 100)),
                    }
                    : 0;
                // mutes and solos (mixer and bus): one on/off per input; with any solo on only the soloed inputs are heard, a mute on a soloed input still wins (the maths of the bus solo, per input)
                string[] mutes = (r.Block.Parameters.FirstOrDefault(p => p.Name == "mutes")?.Value ?? "").Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries);
                string[] solos = (r.Block.Parameters.FirstOrDefault(p => p.Name == "solos")?.Value ?? "").Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries);
                bool On(string[] list, int k) => k - 1 < list.Length && list[k - 1].Equals("on", StringComparison.OrdinalIgnoreCase);
                bool anySolo = Enumerable.Range(1, MixChannels.SoloTop(r.Block)).Any(k => On(solos, k));
                ChannelCurves? moving = ChannelCurves.Of(Written, r.SamplesPerBar, r.SampleRate, k => On(mutes, k) || (anySolo && !On(solos, k)), top);
                bool placed = moving is { Placed: true } || Enumerable.Range(1, top).Any(k => PanOf(k) != 0) || r.Block.Parameters.FirstOrDefault(p =>
                    p.Name == "channels")?.Value.Trim().Trim('"') == "stereo";
                bool two = placed || r.Inputs.Values.Any(data => ChannelAudio.IsStereo(data));
                long[]? rightSum = two ? (rightRented = ScratchPool.Rent<long>(Math.Min(MixChunk, mixLength), clear: true)) : null;
                // a bus has one more gain for the whole sum and a mute
                bool muted = blockType == "bus" && r.Block.Parameters.FirstOrDefault(p => p.Name == "mute")?.Value.Trim().Trim('"') == "on";
                int busDb = blockType == "bus" ? Decibels.Hundredths(r.Block.Parameters.FirstOrDefault(p => p.Name == "gain")?.Value, 0) : 0;
                int busGain = muted ? 0 : FixedAudio.GainFromCentiDb(busDb);
                // a curve on the gain of a bus (auto, lfo, env, a fade): one gain per sample, read as the gain of a volume, before the limiter
                string busText = r.Block.Parameters.FirstOrDefault(p => p.Name == "gain")?.Value.Trim().Trim('"') ?? string.Empty;
                int[]? busCurve = blockType == "bus" && !muted ? VolumeRenderer.GainsOf(busText, r, mixLength) : null;
                // the fader of the whole mix (Fader, the rule of the volume block): a knob 0..100 % times the bus gain; fixed, it is folded in, moving, it is read per sample
                bool faded = Faded(r, mixLength, muted, ref busGain, ref busCurve);
                if (FloatTake.Makes(blockType, false, r.FloatMode))
                {
                    // ample 2: the sum stays float (no 16-bit step, no soft knee); the master rounds once
                    bool monoMix = r.Block.Parameters.FirstOrDefault(p => p.Name == "channels")?.Value.Trim().Trim('"') == "mono";
                    return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("mix", FloatMix(r, mixLength, k =>
                    {
                        int db = Level(k) is { } level ? Decibels.Hundredths(level, 0) : 0;
                        return On(mutes, k) || (anySolo && !On(solos, k)) ? 0 : FixedAudio.GainFromCentiDb(db);
                    }, PanOf, rightRented is not null, monoMix, busGain, busCurve, moving))]);
                }

                // a chunk at a time, read from the inputs where they are and written straight into the WAV (plan D step 10): every sample is the same sum of the
                // same integers as over the whole mix, without the inputs decoded again, sums as long as the song and the samples in arrays before the file
                List<(int Lane, Pcm16 Input, int Gain, int LeftScale, int RightScale, int From, int To, long Shift)> parts = [];
                long origin = (long)(r.FirstBar - 1) * r.SamplesPerBar;
                for (int k = 1; k <= top; k++)
                {
                    if (!r.Inputs.TryGetValue("in" + k, out byte[]? data))
                    {
                        continue;
                    }

                    int db = Level(k) is { } level ? Decibels.Hundredths(level, 0) : 0;
                    int gain = On(mutes, k) || (anySolo && !On(solos, k)) ? 0 : FixedAudio.GainFromCentiDb(db);
                    Pcm16 input = Wav.Read(data, mono: !two);
                    int pan = two ? PanOf(k) : 0;
                    int leftScale = pan == 0 ? 32768 : (int)Math.Min(32768, (long)PanTable.LeftGainCenti(pan) * 32768 / PanTable.LeftGain(0));
                    int rightScale = pan == 0 ? 32768 : (int)Math.Min(32768, (long)PanTable.RightGainCenti(pan) * 32768 / PanTable.RightGain(0));
                    (int from, int to, long shift) = Overlap(r, k, mixLength, input.Frames);
                    parts.Add((k, input, gain, leftScale, rightScale, from, to, shift));
                }

                // channels mono: the two sides are added into one (the mean), so the mix is a plain mono file even when an input is stereo
                bool monoChannels = two && r.Block.Parameters.FirstOrDefault(p => p.Name == "channels")?.Value.Trim().Trim('"') == "mono";
                bool stereoOut = two && !monoChannels;
                byte[] wav = stereoOut ? StereoWav.Header(mixLength, r.SampleRate) : Wav.Header(mixLength, r.SampleRate);
                for (int c0 = 0; c0 < mixLength; c0 += MixChunk)
                {
                    int n = Math.Min(MixChunk, mixLength - c0);
                    Array.Clear(sum, 0, n);
                    if (rightSum is not null) Array.Clear(rightSum, 0, n);
                    foreach ((int lane, Pcm16 input, int still, int leftStill, int rightStill, int from, int to, long shift) in parts)
                    {
                        int a = Math.Max(from, c0), b = Math.Min(to, c0 + n), gain = still, leftScale = leftStill, rightScale = rightStill;
                        bool moves = moving?.Moves(lane) == true;
                        for (int i = a; i < b; i++)
                        {
                            int at = (int)(i - shift);
                            if (moves) (gain, leftScale, rightScale) = (moving!.Gain(lane, origin + i, still), moving.Left(lane, origin + i, leftStill), moving.Right(lane, origin + i, rightStill));
                            if (rightSum is null)
                            {
                                sum[i - c0] += (long)input.Left(at) * gain / 32768;
                                continue;
                            }

                            sum[i - c0] += (long)PanTable.Apply(input.Left(at), leftScale) * gain / 32768;
                            rightSum[i - c0] += (long)PanTable.Apply(input.Right(at), rightScale) * gain / 32768;
                        }
                    }

                    for (int j = 0; j < n; j++)
                    {
                        if (blockType == "bus" || faded)
                        {
                            long g = busCurve is null ? busGain : busCurve[c0 + j];
                            sum[j] = sum[j] * g / 32768;
                            if (rightSum is not null) rightSum[j] = rightSum[j] * g / 32768;
                        }

                        if (monoChannels) sum[j] = (sum[j] + rightSum![j]) / 2;
                        if (stereoOut)
                        {
                            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(44 + ((c0 + j) * 4)), FixedAudio.Limit(sum[j], true));
                            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(46 + ((c0 + j) * 4)), FixedAudio.Limit(rightSum![j], true));
                        }
                        else
                        {
                            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(44 + ((c0 + j) * 2)), FixedAudio.Limit(sum[j], true));
                        }
                    }
                }

                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("mix", wav)]);
            }
            finally
            {
                ScratchPool.Return(sum);
                ScratchPool.Return(rightRented);
            }
        }
    }

    private sealed class Master : IBlockRenderer
    {
        public string BlockType => "master";

        public string Id => "builtin.master";

        public string Version => "6";   // 6: ample 2, equal sides get the same dither (FloatTake.DitherPair)

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
        {
            bool floating = InstrumentOut.Floats("master", r);   // ample 3: the limiter in float, the master take stays float (no rounding, no dither)
            if (!r.Inputs.TryGetValue("mix", out byte[]? data))
            {
                return floating
                    ? ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("master", InstrumentOut.Silence(r.BarCount * r.SamplesPerBar, r.SampleRate, true, cancellationToken))])
                    : Audio(r, "master", Buffer(r));
            }

            // the limiter parameter is the ceiling: peaks above it are pulled down (look-ahead, no clipping); quieter music passes untouched
            string text = r.Block.Parameters.FirstOrDefault(p => p.Name == "limiter")?.Value.Trim().Trim('"') is { Length: > 0 } v ? v : r.Template.Parameters.GetValueOrDefault("limiter") ?? "-1 dB";
            int ceiling = Math.Clamp(Decibels.Hundredths(text, -100), -1200, 0);
            bool truePeak = MasterTruePeak.IsOn(r.Block);
            // a float mix (ample 2) is limited in float and rounded to 16 bits here, once, with TPDF dither; the master is seed-free, so the noise is the same in every song
            byte[] limited = floating
                ? FloatMaster.RenderFloat(data, ceiling, truePeak)
                : FloatTake.Is(data)
                ? FloatMaster.Render(data, ceiling, r.Seed, (long)(r.FirstBar - 1) * r.SamplesPerBar, truePeak)
                : AudioEffects.LimitAudio(data, ceiling, truePeak: truePeak);
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("master", Slice(r, limited))]);
        }

        /// <summary>The master slice: only the bars slice_from to slice_to (counted in the song, both included) are kept and the sound starts at the beginning of that part; without them the whole song is the output.</summary>
        private static byte[] Slice(RenderRequest r, byte[] audio)
        {
            string? Text(string name) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"');
            bool hasFrom = int.TryParse(Text("slice_from"), NumberStyles.None, CultureInfo.InvariantCulture, out int from), hasTo = int.TryParse(Text("slice_to"), NumberStyles.None, CultureInfo.InvariantCulture, out int to);
            if (!hasFrom && !hasTo) return audio;
            from = hasFrom ? Math.Max(from, 1) : r.FirstBar;
            to = hasTo ? to : r.Span?.Bars ?? (r.FirstBar + r.BarCount - 1);
            long startAt = StartOf(from), endAt = StartOf(to + 1L);
            long StartOf(long bar) => r.Span is { } span ? span.Clock.BarStart((int)Math.Clamp(bar, 1, span.Bars + 1L)) : (bar - r.FirstBar) * r.SamplesPerBar;
            if (FloatTake.Is(audio))
            {
                (float[] fl, float[] fr, bool floatStereo, int floatRate) = FloatTake.Decode(audio);
                long fromFrame = Math.Clamp(startAt, 0, fl.Length), toFrame = Math.Clamp(endAt, fromFrame, fl.Length);
                if (fromFrame == 0 && toFrame == fl.Length) return audio;
                return FloatTake.Encode(fl[(int)fromFrame..(int)toFrame], floatStereo ? fr[(int)fromFrame..(int)toFrame] : null, floatRate);
            }

            (StereoBuffer both, int rate) = ChannelAudio.Decode(audio);
            long start = Math.Clamp(startAt, 0, both.Length), end = Math.Clamp(endAt, start, both.Length);
            if (start == 0 && end == both.Length) return audio;
            short[] left = both.Left[(int)start..(int)end], right = both.Right[(int)start..(int)end];
            return ChannelAudio.IsStereo(audio) ? StereoWav.Encode(new StereoBuffer(left, right), rate) : Wav.Encode(left, rate);
        }
    }

    private sealed class Lyrics : IBlockRenderer
    {
        public string BlockType => "lyrics";

        public string Id => "builtin.lyrics";

        public string Version => "3";

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("words", Encoding.UTF8.GetBytes(WordsOf(r)))]);
    }

    private sealed class MoodScene : IBlockRenderer
    {
        public string BlockType => "mood-scene";

        public string Id => "builtin.mood-scene";

        public string Version => "1";

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
        {
            string direction = (r.Block.Parameters.FirstOrDefault(p => p.Name == "direction")?.Value ?? string.Empty).Replace("\\n", "\n", StringComparison.Ordinal);
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("style", Encoding.UTF8.GetBytes(direction))]);
        }
    }

    /// <summary>The words of a lyrics block: the lyrics file of the project (without its [bar N] markers), empty when there is no file or it is empty.</summary>
    internal static string WordsOf(RenderRequest r)
    {
        if (LyricsFile(r.ProjectRoot, r.Block) is { } file)
        {
            return string.Join('\n', File.ReadAllText(file).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select(l => BarMarker().Replace(l, string.Empty))).Trim();
        }

        return string.Empty;
    }

    /// <summary>The full path of the lyrics file a lyrics block names with <c>file</c>, when it exists in the project and is not empty; else null.</summary>
    public static string? LyricsFile(string? projectRoot, BlockNode block)
    {
        if (block.Type != "lyrics" || projectRoot is null || block.Parameters.FirstOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"') is not { Length: > 0 } value)
        {
            return null;
        }

        try
        {
            string full = EngineFiles.Resolve(projectRoot, value);
            return File.Exists(full) && new FileInfo(full).Length > 0 ? full : null;
        }
        catch (AmpleException)
        {
            return null;
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex("^\\s*\\[bar\\s+[0-9.]+\\]\\s*", System.Text.RegularExpressions.RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial System.Text.RegularExpressions.Regex BarMarker();

    private sealed class Group : IBlockRenderer
    {
        public string BlockType => "group";

        public string Id => "builtin.group";

        public string Version => "1";

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<RenderOutput>>(r.Inputs.TryGetValue("in", out byte[]? data) ? [new RenderOutput("out", data)] : []);
    }
}
