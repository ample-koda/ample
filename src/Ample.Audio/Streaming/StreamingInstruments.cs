using System.Globalization;
using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Language;

namespace Ample.Audio.Streaming;

/// <summary>
/// An instrument that can start at any frame of its take (plan/pulse/segments-on-demand.md phase 3). Its voices are made from the notes and step on
/// their own, so the voices that sound at a frame are rebuilt from the notes and their age (strategy 2: reconstruction), without playing the song
/// before. State that several voices share (the synth's low pass on the sum) cannot be rebuilt that way: it is saved and restored (strategy 1: a
/// checkpoint), and without it the start is approximate.
/// </summary>
public interface ISeekableInstrument : IStreamingInstrument
{
    /// <summary>Starts again at <paramref name="frame"/> of the take, as <see cref="IStreamingInstrument.Restart"/> does at frame 0.</summary>
    /// <param name="frame">The frame of the take.</param>
    /// <returns>True when the next frames are exactly the take's without a restored state; false when <see cref="RestoreState"/> must follow.</returns>
    bool SkipTo(long frame);

    /// <summary>Gets the state that the notes do not give (empty when there is none), at <see cref="IStreamingInstrument.Position"/>.</summary>
    /// <returns>The values; the caller keeps them with the position and an identity of the instrument (its type, values and notes).</returns>
    long[] SaveState();

    /// <summary>Puts back a state saved at the frame the instrument was just moved to with <see cref="SkipTo"/>.</summary>
    /// <param name="values">The values <see cref="SaveState"/> gave.</param>
    void RestoreState(long[] values);

    /// <summary>Goes to a frame exactly by itself, where <see cref="SkipTo"/> cannot, faster than by playing up to it (never the audio thread: it may take a while).</summary>
    /// <param name="frame">The frame of the take.</param>
    /// <returns>False (the default) when it has no way of its own: it is then played from its start.</returns>
    bool WalkTo(long frame) => false;

    /// <summary>
    /// Begins near a frame without what came before it, when going there exactly would mean playing everything before it: what is heard is close, not the take (a quick start).
    /// </summary>
    /// <param name="frame">The frame.</param>
    /// <returns>False when it did nothing: the instrument has no such start, or needs none.</returns>
    bool StartNear(long frame) => false;

    /// <summary>Says that nobody plays it any more: a walk that is under way ends soon (any thread).</summary>
    void LetGo()
    {
    }

    /// <summary>
    /// Gets the most frames any one of the instrument's hits sounds from its start (held and released), an upper bound of how long a note can still be heard after it
    /// started; -1 when it is not known (the default). A segment's key may leave out the notes that started earlier than this before the segment
    /// (plan/pulse/segments-on-demand.md 11.1); -1 means it may not. It says nothing about what else a hit depends on (see the audited rules in the test planner).
    /// </summary>
    long LongestHitFrames => -1;

    /// <summary>
    /// Gets whether <see cref="SaveState"/> is empty at every frame and <see cref="SkipTo"/> always gives the take's next frames exactly: the notes (or the file)
    /// are all there is, so the state at a bar line is found without playing the bars before it. False (the default) for an instrument whose state grows with what
    /// it played.
    /// </summary>
    bool HasNoState => false;
}

/// <summary>An instrument that counts what it plays unheard to get to a place.</summary>
internal interface IWalked
{
    /// <summary>Gets the frames of the take the last <see cref="ISeekableInstrument.WalkTo"/> played unheard.</summary>
    long Walked { get; }

    /// <summary>Gets whether that way began at the start of the take.</summary>
    bool FromStart { get; }
}

/// <summary>
/// An instrument twin that takes new values while it plays (plan/pulse-live P2): a twin made off the audio thread from the new text, with the same notes, takes over
/// from the twin that plays, without a build and without a new tree. The notes that sound go on with the values they started with, except what the type changes in
/// a sounding note (the synth's gain and the cutoff of its low pass, glided); the notes of the take that start from the place on play with the new values. The rest
/// of the take is then the take of the new text.
/// </summary>
public interface IRetunableInstrument : ISeekableInstrument
{
    /// <summary>
    /// Takes over from <paramref name="playing"/> at its place (audio thread: no allocation). This twin must be new (never played); <paramref name="playing"/> is
    /// not played again afterwards.
    /// </summary>
    /// <param name="playing">The twin that plays now.</param>
    /// <returns>False when it cannot (another kind of twin, other channels or another length, a value over time, too many sounding notes): nothing changed.</returns>
    bool TakeOver(IStreamingInstrument playing);

    /// <summary>
    /// Whether this twin may be handed to a place where <paramref name="playing"/> plays (off the audio thread). True (the default) for one that takes over or can start at any
    /// frame and fade in; a twin that can do neither says so here, and the tree is made again.
    /// </summary>
    /// <param name="playing">The twin that plays now.</param>
    /// <returns>False when it cannot be handed over.</returns>
    bool CanTakeOver(IStreamingInstrument playing) => true;

    /// <summary>
    /// Gets a value indicating whether the sound of a new twin comes some time after the twin (speech, made beside the sound): it then takes over for new notes too, and the sound that
    /// plays goes on until its own is there.
    /// </summary>
    bool ComesLater => false;
}

/// <summary>
/// An instrument that plays its notes buffer by buffer (Fuse and Pulse, W16/W18): the notes come from the take of the block that makes them (small musical data,
/// W15), the sound is computed live. A twin marked exact gives the samples of the instrument's take when the device runs at the song's rate.
/// </summary>
public interface IStreamingInstrument
{
    /// <summary>Gets the block type.</summary>
    string BlockType { get; }

    /// <summary>Gets the channels the engine gives this instrument's take (1, or 2 when a note is panned).</summary>
    int Channels { get; }

    /// <summary>Gets the length of the take in frames.</summary>
    long LengthFrames { get; }

    /// <summary>Gets the frame the next render starts at.</summary>
    long Position { get; }

    /// <summary>Writes the next frames (the engine's integers, interleaved for <paramref name="channels"/>; a mono take is written on every channel).</summary>
    /// <param name="interleaved">The samples.</param>
    /// <param name="frames">How many frames (not past the end of the take).</param>
    /// <param name="channels">The channels of the buffer.</param>
    void Render(Span<int> interleaved, int frames, int channels);

    /// <summary>Starts again at the take's first frame (a loop): every voice as before it sounded.</summary>
    void Restart();

    /// <summary>Plays a note now, beside the notes of the take (live playing, W16/W36; any thread, taken at the next frame).</summary>
    /// <param name="pitch">The MIDI pitch.</param>
    /// <param name="velocity">1 to 127.</param>
    /// <returns>False when this instrument cannot be played live.</returns>
    bool NoteOn(int pitch, int velocity);

    /// <summary>Lets go of a live note (any thread, taken at the next frame).</summary>
    /// <param name="pitch">The MIDI pitch.</param>
    void NoteOff(int pitch);

    /// <summary>Bends the live notes (the pitch wheel; any thread, smoothed on the audio thread); the notes of the take do not bend. Default: no bend.</summary>
    /// <param name="semitones">Semitones, 0 for the middle.</param>
    void Bend(double semitones)
    {
    }
}

/// <summary>The instruments with a streaming twin so far.</summary>
public static class StreamingInstruments
{
    /// <summary>Gets the SoundFont players (W19): their twin plays the plan of their take with the level the take has (declared first: Types reads it).</summary>
    public static IReadOnlyCollection<string> SoundFonts { get; } = ["gm", "midi", "midi-render"];

    /// <summary>
    /// Gets the sources that play a file or make sound themselves (W23): their twin asks the frame function Build writes the take with (declared before
    /// Types: it reads them).
    /// </summary>
    public static IReadOnlyCollection<string> Sources { get; } = ["silence", "click", "ambience", "import-audio"];

    /// <summary>Gets the mda instruments: their twin runs the build's own engine (voices with state, as the Delay Llama's; declared before Types: it reads them).</summary>
    public static IReadOnlyCollection<string> Mda { get; } = [MdaEPianoRenderer.Type, MdaDX10Renderer.Type, MdaPianoRenderer.Type, OplRenderer.Type];

    private static readonly string[] CoreTypes =
        ["synth", "bass", "piano", "drums", "drum-voice", "sampler", "guitar", "delay-llama", "miauw", "physical", ModalRenderer.Type, "macro", "sequencer", "tracker",
        .. Mda, .. SoundFonts, .. Sources];

    private static string[] withExtended = CoreTypes;
    private static IReadOnlyDictionary<string, string> extendedLabels = new Dictionary<string, string>();

    /// <summary>
    /// Gets or sets what a program that runs more instruments makes of a block of an extended type live: the block, its template, its notes, the timing, the bars, the seed
    /// and the project folder give a twin, or null (the take plays). Only a program that sets it (with <see cref="Extend"/>) has those twins.
    /// </summary>
    public static Func<BlockNode, TemplateSpec, byte[]?, StreamTiming, int, ulong, string, IStreamingInstrument?>? ExtendedTwin { get; set; }

    /// <summary>
    /// Gets or sets what a program makes of a link that reads an extra output (out2 to out5) of a block of an extended type: the block, its template, its notes, the
    /// timing, the bars, the seed, the project folder and the output give a twin that only reads that output, or null (the take plays).
    /// </summary>
    public static Func<BlockNode, TemplateSpec, byte[]?, StreamTiming, int, ulong, string, string, IStreamingInstrument?>? ExtendedAuxTwin { get; set; }

    /// <summary>Gets the block types with a streaming twin.</summary>
    public static IReadOnlyCollection<string> Types => withExtended;

    /// <summary>Gets what the capabilities list says of an extended type (its label text), by block type.</summary>
    public static IReadOnlyDictionary<string, string> ExtendedLabels => extendedLabels;

    /// <summary>Adds block types whose twin <see cref="ExtendedTwin"/> makes.</summary>
    /// <param name="labels">The block type and what the capabilities list says of it.</param>
    public static void Extend(IReadOnlyDictionary<string, string> labels)
    {
        ArgumentNullException.ThrowIfNull(labels);
        extendedLabels = labels;
        withExtended = [.. CoreTypes, .. labels.Keys];
    }

    /// <summary>Gets the block types whose twin plays from the block's own text, without notes from another block (W20: the drums; W23: the sources).</summary>
    public static IReadOnlyCollection<string> OwnText { get; } = ["drums", "drum-voice", "midi", "sequencer", "tracker", "speech", .. Sources];

    /// <summary>
    /// Whether the twin of an instrument or source gives this output (W19, W23): its main sound only. A SoundFont's sends, an import-audio's body and
    /// loop region play from the take. The output is the name the model carries (a silence's and a click's audio is <c>out</c> inside).
    /// </summary>
    /// <param name="blockType">The block type.</param>
    /// <param name="output">The output the chain reads.</param>
    /// <returns>True when the twin plays it.</returns>
    public static bool PlaysOutput(string blockType, string output) => blockType switch
    {
        "silence" or "click" or "ambience" => output is "audio" or "out",
        "speech" => output is "audio" or "mix" or "out",   // rendered once when the song opens (RendersOnOpen): its sound is its main output
        "sequencer" => output is "audio" or "mix" || LaneOf(output) > 0,
        "tracker" => Tracker.TrackerOutputs.SlotOf(output) >= 0,
        _ => output == "audio",
    };

    /// <summary>Whether an output name is one of the extra outputs of a plugin (out2 to out5).</summary>
    /// <param name="output">The output name, or null.</param>
    /// <returns>True for out2 to out5.</returns>
    public static bool IsAuxOutput(string? output) => output is "out2" or "out3" or "out4" or "out5";

    /// <summary>The lane (1 to 8) an output of a sequencer names, 0 for its main output (or no output) and -1 for anything else.</summary>
    /// <param name="output">The output name: audio, mix or lane1 to lane8.</param>
    /// <returns>The lane number.</returns>
    public static int LaneOf(string? output)
    {
        if (string.IsNullOrEmpty(output) || output is "audio" or "mix") return 0;
        return output.Length == 5 && output.StartsWith("lane", StringComparison.Ordinal) && output[4] is >= '1' and <= '8' ? output[4] - '0' : -1;
    }

    /// <summary>Gets or sets whether a twin of added hits mixes a stretch at a time (the same samples as frame by frame, faster); off for comparisons.</summary>
    public static bool BlockMix { get; set; } = Environment.GetEnvironmentVariable("AMPLE_PULSE_BLOCKMIX") != "0";

    /// <summary>
    /// A new twin at the start of the same take that shares the sampled sounds with the given one (a sampler on one file): making a twin reads the file, moves it to
    /// every pitch and reads the notes, a second playhead needs none of that. Null for a twin of another kind. The given twin must never have been played.
    /// </summary>
    /// <param name="twin">A twin made by Create.</param>
    /// <returns>The new twin, or null.</returns>
    public static IStreamingInstrument? Again(IStreamingInstrument twin) => (twin as ToneStream)?.Again() ?? ClipLevelStream.Again(twin);

    /// <summary>
    /// Makes the streaming twin of an instrument block from the block itself (W18, W20, W21): the synth as before, and the instruments that add hits into
    /// their take (bass, piano, drums, sampler) from the very hits the renderer adds. Null when there is no twin: another type, or a sample set of real
    /// samples (those play from their take).
    /// </summary>
    /// <param name="block">The block as the song has it.</param>
    /// <param name="template">Its template.</param>
    /// <param name="notes">The notes the block gets (the take of the block that makes them), or null for none.</param>
    /// <param name="timing">Where the take sits in the song.</param>
    /// <param name="bars">The bars of the take.</param>
    /// <param name="seed">The block's seed as the build gives it (humanize, the drums' noise).</param>
    /// <param name="projectRoot">The project (the sampler's file, a sample set, a SoundFont).</param>
    /// <param name="midi">The module MIDI of a SoundFont block (controllers, bends, tempo map), or null (Z83).</param>
    /// <param name="measures">What the dry passes of SoundFont twins of this project learned before (a gm take measured once), or null to measure every time.</param>
    /// <param name="key">
    /// The sound on the key input as the build gives it to the block (the take of the key's block, not placed or shifted), or null: a synth 2.0 that uses the
    /// follow source has a twin only with it, and follows that sound as the build does.
    /// </param>
    /// <param name="voiceBlocks">
    /// The drum-voice blocks of the song by name (<see cref="DrumKitSources.VoiceBlocks"/>), or null: a drums block that takes voices from one (<c>synth:</c>)
    /// then plays its take.
    /// </param>
    /// <param name="chokeInputs">
    /// The notes of the blocks that cut a sampler 2.0, by input name (<c>choke</c> and <c>choke~group~block</c>, see <see cref="ChokeFeeds"/>), or null: a sampler that
    /// reads a choke input then plays its take.
    /// </param>
    /// <param name="output">The output of the block that is read (a sequencer's or a tracker's lane1 to lane8), or null for its main sound.</param>
    /// <param name="trackers">The players that the trackers of one tree share, or null: a tracker then has a player of its own.</param>
    /// <returns>The instrument, or null.</returns>
    public static IStreamingInstrument? Create(
        BlockNode block, TemplateSpec template, byte[]? notes, StreamTiming timing, int bars, ulong seed, string projectRoot, ModuleMidiTwin? midi = null,
        TwinMeasures? measures = null, byte[]? key = null, IReadOnlyDictionary<string, BlockNode>? voiceBlocks = null,
        IReadOnlyDictionary<string, byte[]>? chokeInputs = null, string? output = null, Tracker.TrackerTileTable? trackers = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(timing);
        notes = PlayedNotes.Of(block, notes, timing.Song is null ? timing.FirstBar : 1);   // before the clock writes the bars of a block as one
        if (timing.Song is not null)
        {
            // a song with later tempos or meters: the twin sees the block as Build does, its bars as one (RenderClock.Prepare), so every plan below is the plan of the take
            if (RenderClock.Live(block, template, notes, chokeInputs, timing, bars, projectRoot) is not { } whole) return null;
            return Create(whole.Block, template, whole.Notes, whole.Timing, 1, seed, projectRoot, midi, measures, key, voiceBlocks, whole.Chokes, output, trackers);
        }

        if (GainCurveReason(block) is not null) return null;
        if (GainCurve.Has(block))
        {
            // gm, piano, ..., midi-render: Build renders at the default gain and follows the curve on the finished sound, as the last step
            GainCurveLevels? gain;
            try
            {
                int bar = ClipLevelStream.BarOf(timing);
                block = GainCurve.Settle(UnitValues.Normalize(block, template.Sections), template, bar, timing.DeviceRate, timing.FirstBar, Math.Max(1, bars) * bar);
                gain = GainCurveLevels.Of(block, template, bar, timing.DeviceRate);
            }
            catch (Ample.Core.Abstractions.AmpleException ex)
            {
                TwinRefusal.Say(ex.Message);
                return null;   // Build refuses the curve; the take says why
            }

            if (gain is not null)
            {
                IStreamingInstrument? level = Create(
                    GainCurve.Without(block), template, notes, timing, bars, seed, projectRoot, midi, measures, key, voiceBlocks, chokeInputs, output, trackers);
                return level is null ? null : ClipLevelStream.WithGain(level, gain, timing);
            }
        }

        IStreamingInstrument? Straight(byte[]? played) =>
            CreateBare(block, template, played, timing, bars, seed, projectRoot, midi, measures, key, voiceBlocks, chokeInputs, output, trackers) is { } bare
                // the volume, expression and pan of the clip come right after the instrument, as in the build: every twin is made here, so none can miss them
                ? ClipLevelStream.Wrap(bare, played, timing) : null;
        if (notes is null || !Bends(block.Type) || !PitchBend.Has(notes)) return Straight(notes);
        if (extendedLabels.ContainsKey(block.Type)) return Straight(notes);   // a plugin: its own pump bends what it plays (PluginBend)
        if (!BendsAfter(block.Type)) return null;
        // Build bends the whole sound of the block, with its levels in it, after it is rendered (PitchBend.Apply): the twin plays the notes without their bends, and its sound goes
        // through the same steps
        return Straight(PitchBend.Without(notes)) is not { } straight ? null
            : straight is ISeekableInstrument seekable ? BentInstrument.Of(seekable, notes, RequestOf(block, template, notes, timing, bars, seed, projectRoot), () => Straight(NoNotes))
            : null;   // it cannot start inside its take: the take plays
    }

    // a clip without notes: what the live notes of a bent instrument are played on
    private static readonly byte[] NoNotes = "{\"ppq\":1000000,\"notes\":[]}"u8.ToArray();

    /// <summary>
    /// Whether the sound of a block type is bent after it is made, live as in the build. Not a Delay Llama (it sings the bend), a sequencer (its channels bend by themselves), a
    /// tracker (Build does not bend it), a source without notes, and not a plugin: its own pump bends it (PluginBend).
    /// </summary>
    /// <param name="blockType">The block type.</param>
    /// <returns>True when a bend of its notes is played live.</returns>
    public static bool BendsAfter(string blockType) =>
        CoreTypes.Contains(blockType) && blockType is not ("delay-llama" or "sequencer" or "tracker") && !Sources.Contains(blockType);

    private static IStreamingInstrument? CreateBare(
        BlockNode block, TemplateSpec template, byte[]? notes, StreamTiming timing, int bars, ulong seed, string projectRoot, ModuleMidiTwin? midi,
        TwinMeasures? measures, byte[]? key, IReadOnlyDictionary<string, BlockNode>? voiceBlocks,
        IReadOnlyDictionary<string, byte[]>? chokeInputs, string? output, Tracker.TrackerTileTable? trackers)
    {
        if (extendedLabels.ContainsKey(block.Type))
        {
            return IsAuxOutput(output)
                ? ExtendedAuxTwin?.Invoke(block, template, notes, timing, bars, seed, projectRoot, output!)
                : ExtendedTwin?.Invoke(block, template, notes, timing, bars, seed, projectRoot);
        }

        // Build hands a renderer the block with its first part at bar 1 and places the take in the song: a source that finds its place itself (import-audio, ambience) would
        // else start its file that many bars into the take
        block = RenderClock.FromBarOne(block);

        // ample 3: an instrument that writes a float take has no 16-bit twin (a synth carries its own float twin): its take plays
        // (the sample, drum, bass, piano, guitar and source twins play the floats of the take: see ToneStream and FloatFrameStream)
        if (TakePrecision.MakesFloat(block, timing.FloatMode) && block.Type != "synth" && !FloatTwinTypes.Contains(block.Type)) return null;
        if (SamplerTwoReason(block, chokeInputs) is not null) return null;
        if (block.Sections.Count > 0 && block.Type == "synth") return SynthTwoOf(block, template, notes, timing, bars, seed, projectRoot, key);
        if (block.Type == "synth")
        {
            string Text(string name) => block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v
                ? v
                : template.Parameters.GetValueOrDefault(name) ?? string.Empty;
            IStreamingInstrument? plain = Create("synth", Text, notes, timing, bars, TieJoin.BlockFrames(block, timing.AmpleVersion));
            // ample 3: Build keeps the sum of the voices as a float take (no clip at 16 bits); the twin gives the same floats
            if (plain is SynthStream sum && TakePrecision.MakesFloat(block, timing.FloatMode)) sum.Floats = true;
            return plain;
        }

        if (!Types.Contains(block.Type)) return null;
        if (block.Type == ModalRenderer.Type)
        {
            if (ModalReason(block) is not null) return null;
            RenderRequest modal = RequestOf(block, template, notes, timing, bars, seed, projectRoot);
            return ModalStream.Of(modal, (long)modal.BarCount * modal.SamplesPerBar);
        }

        // a sequencer plays all its channels live and gives the mix or the lane its output names
        if (block.Type == "sequencer")
        {
            int lane = LaneOf(output);
            return lane < 0 ? null : SequencerRenderer.TwinOf(RequestOf(block, template, notes, timing, bars, seed, projectRoot), lane, measures);
        }

        // a tracker plays its module live, the mix or a lane; the lanes of one block share the player
        if (block.Type == "tracker") return Tracker.TrackerStream.Of(RequestOf(block, template, notes, timing, bars, seed, projectRoot), output, trackers);

        // the voices of the block itself, its pattern and its notes (the take of DrumVoiceRenderer)
        if (block.Type == "drum-voice")
        {
            RenderRequest own = RequestOf(block, template, notes, timing, bars, seed, projectRoot);
            return DrumVoiceOf(CutBy(own with { Blocks = voiceBlocks }, chokeInputs), FloatsOf(own));
        }

        // a sample set (W21): the folder Build finds; a set that is named but not found plays from its take
        if (block.Type == "drums" && DrumKitSources.IsSynth(DrumKitSources.KitOf(block)))
        {
            // a kit of voices made by a drum-voice block or a file (before the sample-set folder rules: synth:drums/mine.ampledrum has a slash)
            return DrumsTakeReason(block, projectRoot, voiceBlocks) is null
                ? SynthKitOf(CutBy(RequestOf(block, template, notes, timing, bars, seed, projectRoot) with { Blocks = voiceBlocks }, chokeInputs))
                : null;
        }

        bool named = block.Parameters.Any(p => SampleSet.Parameters.Contains(p.Name) && p.Value.Contains('/', StringComparison.Ordinal));
        string? folder = named ? SampleSet.FolderOf(projectRoot, block) : null;
        if ((named && folder is null) || (block.Type == "guitar" && folder is null)) return null;
        RenderRequest request = RequestOf(block, template, notes, timing, bars, seed, projectRoot) with { Blocks = voiceBlocks };
        request = CutBy(request, chokeInputs);
        long length = (long)request.BarCount * request.SamplesPerBar;
        if (midi is not null) request = request with { MidiPpq = midi.Ppq, MidiTempoMap = midi.Tempos, PerformanceEvents = midi.Events };
        if (block.Type == PhysicalRenderer.Type) return PhysicalStream.Of(request);
        if (SoundFonts.Contains(block.Type)) return SoundFontOf(request, notes, length, measures);
        if (Sources.Contains(block.Type)) return SourceOf(request);
        if (block.Type == "delay-llama") return LlamaStream.Of(request, notes, length);
        if (block.Type == "miauw") return MiauwStream.Of(request, length);
        if (block.Type == "macro") return MacroStream.TakeReason(block) is null ? MacroStream.Of(request) : null;
        if (block.Type == MdaEPianoRenderer.Type) return MdaEPianoRenderer.StreamOf(request, notes, length);
        if (block.Type == MdaDX10Renderer.Type) return MdaDX10Renderer.StreamOf(request, notes, length);
        if (block.Type == OplRenderer.Type) return OplRenderer.StreamOf(request, notes, length);
        if (block.Type == MdaPianoRenderer.Type) return MdaPianoStream.Of(request, length);
        if (DrumsTakeReason(block, projectRoot, voiceBlocks) is not null) return null;
        if (block.Type == "drums" && folder is null && !DrumKits.IsLegacy(block)) return KitOf(request, length);
        if (folder is not null) return SampleSetOf(request, folder, length);
        if (block.Type != "sampler")
        {
            ToneHit[] hits = [.. BuiltInRenderers.ToneHitsOf(request)!];
            return new ToneStream(block.Type, [hits], BuiltInRenderers.ToneGain(request), length, (p, v, n) => [BuiltInRenderers.LiveToneHit(request, p, v, n)], FloatsOf(request));
        }

        // the sampler 2.0 with a pan: one pass for each side, the pan gains in the voice (OneShotSamplerRenderer.PannedAsync)
        StereoProbe probe = new();
        if (block.Sections.Count > 0 && OneShotSamplerRenderer.Panned(request))
        {
            ToneHit[] first = [.. OneShotSamplerRenderer.HitsOf(request with { PanSide = 1, SampleChannel = 1, Probe = probe })];
            ToneHit[] second = [.. OneShotSamplerRenderer.HitsOf(request with { PanSide = 2, SampleChannel = 2, Probe = probe })];
            return new ToneStream("sampler", [first, second], 0, length, null, FloatsOf(request));
        }

        // the sampler: a stereo file is played once per channel, as the renderer does (A02)
        ToneHit[] left = [.. OneShotSamplerRenderer.HitsOf(request with { SampleChannel = 1, Probe = probe }, out OneShotSamplerRenderer.LiveSample? one)];
        if (!probe.Seen)
        {
            return new ToneStream("sampler", [left], 0, length, one is null ? null : (p, v, _) => [OneShotSamplerRenderer.LiveHit(one, p, v)], FloatsOf(request), one?.Gain ?? Unity);
        }

        ToneHit[] right = [.. OneShotSamplerRenderer.HitsOf(request with { SampleChannel = 2, Probe = probe }, out OneShotSamplerRenderer.LiveSample? two)];
        Func<int, int, ulong, ToneHit[]>? both = one is null || two is null
            ? null
            : (p, v, _) => [OneShotSamplerRenderer.LiveHit(one, p, v), OneShotSamplerRenderer.LiveHit(two, p, v)];
        return new ToneStream("sampler", [left, right], 0, length, both, FloatsOf(request), one?.Gain ?? Unity);
    }

    // the notes and hits that cut the block, under the input names the build gives them
    private static RenderRequest CutBy(RenderRequest request, IReadOnlyDictionary<string, byte[]>? cuts) => cuts is not { Count: > 0 } ? request
        : request with { Inputs = new Dictionary<string, byte[]>(request.Inputs.Concat(cuts), StringComparer.Ordinal) };

    /// <summary>
    /// The built-in tone of a sequencer channel, played live (plan M25): a twin that plays only live notes. A key holds it for eight seconds at most.
    /// </summary>
    /// <param name="wave">square, triangle or saw.</param>
    /// <param name="shift">The shift of the channel in semitones.</param>
    /// <param name="length">The frames of the empty take.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="step">What one step of velocity adds (<see cref="Ample.Language.ToneLevel.StepOf"/>).</param>
    /// <returns>The twin.</returns>
    public static IStreamingInstrument ChannelTone(string wave, int shift, long length, int rate, long step) => new ToneStream(
        "sequencer", [[]], 0, length, (p, v, _) => [new SequenceToneHit(wave, Math.Clamp(p + shift, 0, 127), v, 0, rate * 8, rate, step)]);

    /// <summary>A twin that is played by hand only: a module that runs free without notes (the macro in its free mode) is silent until a key goes down.</summary>
    /// <param name="twin">A twin made without notes.</param>
    /// <returns>The same twin.</returns>
    public static IStreamingInstrument ByHand(IStreamingInstrument twin)
    {
        (twin as MacroStream)?.ByHand();
        (twin as MiauwStream)?.Dispose();   // it stops making the saved states of an empty take of hours; it plays on
        return twin;
    }

    /// <summary>
    /// The level a SoundFont take has: the factor its <c>level auto</c> puts on every sample (1 without it), so a live note is as loud as the note in the build.
    /// </summary>
    /// <param name="twin">The twin of the take, with its notes.</param>
    /// <returns>The factor, or null for a twin of another kind.</returns>
    public static double? LevelOf(IStreamingInstrument twin) =>
        twin is SoundFontStream { Measured: [var one] } ? (one.Unity > 0 ? 16423.0 / one.Unity : 1.0) : null;

    /// <summary>The choke groups of the kit of a drum block (an SFZ kit has them), for its live pads.</summary>
    /// <param name="block">The block.</param>
    /// <param name="template">Its template.</param>
    /// <param name="timing">The timing.</param>
    /// <param name="seed">The seed.</param>
    /// <param name="projectRoot">The project.</param>
    /// <param name="voiceBlocks">The drum-voice blocks of the song.</param>
    /// <returns>The groups of a voice at a velocity, the choke fade of the kit in ms, or null, and the voices of a kit from files (empty for a made one).</returns>
    public static (Func<string, int, (int Group, int OffBy)> Of, int? FadeMs, IReadOnlyList<string> Voices) KitChokes(
        BlockNode block, TemplateSpec template, StreamTiming timing, ulong seed, string projectRoot, IReadOnlyDictionary<string, BlockNode>? voiceBlocks)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(timing);
        try
        {
            if (block.Type == "drums" && SampleSet.FolderOf(projectRoot, block) is { } folder)
            {
                return SampledInstruments.KitGroups(RequestOf(block, template, null, timing, 1, seed, projectRoot) with { Blocks = voiceBlocks }, folder);
            }
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or IOException)
        {
            // a kit that cannot be read has no groups; its voices say what is wrong
        }

        return ((_, _) => (0, 0), null, []);
    }

    // a source that plays a file or makes sound itself (W23): the frame function of its take; null when Build refuses the block (its take says why)
    // the instruments whose twin gives the floats of the take in ample 3 (IFloatInstrument); the other float types have no twin
    private static readonly HashSet<string> FloatTwinTypes = new(StringComparer.Ordinal)
    {
        "drums", "drum-voice", "bass", "piano", "guitar", "sampler", "click", "ambience", "silence", "import-audio", "gm", "midi", "midi-render",
        "mda-piano", "mda-epiano", "mda-dx10", "opl", "modal", "physical", "delay-llama", "miauw", "macro", "sequencer", "tracker",
    };

    // ample 3: a WAV of 24 bits or more at the song's rate (ample 4: at any rate) is a float take (ImportAudioRenderer.FloatPlaced), placed once here (not on the audio thread); else the 16-bit take
    private static IFrameSource ImportTakeOf(RenderRequest request) =>
        FloatsOf(request) && ImportAudioRenderer.FloatPlaced(request) is { } placed
            ? new ImportAudioRenderer.FloatImportTake(placed.Left, placed.Right)
            : ImportAudioRenderer.TakeOf(request);

    private static FrameStream? SourceOf(RenderRequest request)
    {
        try
        {
            if (request.Block.Type == "click")
            {
                // ample 3: the click's float take is its exact level (ClickTake.AtExact), the same frames as the build
                ClickTake click = new(request);
                bool floats = FloatTake.Makes("click", false, request.FloatMode);
                return new FrameStream("click", click, floats);
            }

            IFrameSource take = request.Block.Type switch
            {
                "silence" => SilenceBlock.TakeOf(request),
                "ambience" => AmbienceTake.Of(request, CancellationToken.None),
                _ => ImportTakeOf(request),
            };
            return new FrameStream(request.Block.Type, take, FloatsOf(request));
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or IOException)
        {
            TwinRefusal.Say(ex.Message);
            return null;
        }
    }

    /// <summary>
    /// Why a drums block has no live twin and plays from its take, or null when it has one (or is no drums block): a voice section that takes its sound from
    /// another block, voices of another block (<c>synth:</c>, which Build reads from the song and the twin cannot see), or a kit that is not found (its take is
    /// silence with AMP1129).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="projectRoot">The project folder, or null.</param>
    /// <param name="voiceBlocks">The drum-voice blocks of the song by name, or null (then every <c>synth:</c> block is a reason).</param>
    /// <returns>A short reason, or null.</returns>
    public static string? DrumsTakeReason(BlockNode block, string? projectRoot, IReadOnlyDictionary<string, BlockNode>? voiceBlocks = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "drums") return null;
        // a voice section (source, gain, pan of a lane) is in the hits Build makes (KitHitsOf reads it) and the twin adds those very hits; what the twin cannot see
        // is a voice that takes its sound from a block that is not a drum-voice block of the song (a synth block played at a note). The cuts of its choke sections are in
        // those hits too; the cuts that come from other blocks are inputs the caller gives (ChokeFeeds)
        if (DrumKits.IsLegacy(block) && ChokeGroup.Voices(block).Count > 0) return $"the kit {DrumKits.Legacy} has no choke groups";
        foreach (SectionNode section in block.Sections.SelectMany(s => s.All().Prepend(s)))
        {
            if (section.Parameters.FirstOrDefault(p => p.Name == "source") is { } source && !SourceIsSeen(source.Value, projectRoot, voiceBlocks))
            {
                return "voices of another block (synth:)";
            }
        }

        if (block.Parameters.FirstOrDefault(p => p.Name == "kit") is { } kit && !SourceIsSeen(kit.Value, projectRoot, voiceBlocks)) return "voices of another block (synth:)";
        if (block.Parameters.Any(p => p.Name != "kit" && p.Value.Contains(DrumKitSources.SynthPrefix, StringComparison.Ordinal))) return "voices of another block (synth:)";
        return DrumKits.MissingKit(block, projectRoot, null, voiceBlocks) is { } missing ? $"the kit '{missing}' is not found" : null;
    }

    // a source the twin can make: anything without synth:, a .ampledrum file, or a drum-voice block of the song (the voice after a dot or the whole block)
    private static bool SourceIsSeen(string value, string? projectRoot, IReadOnlyDictionary<string, BlockNode>? voiceBlocks)
    {
        string text = value.Trim().Trim('"').Trim();
        if (!DrumKitSources.IsSynth(text)) return true;
        string bare = DrumKitSources.Bare(text);
        if (DrumVoiceFile.IsPath(bare)) return projectRoot is not null;
        if (voiceBlocks is null) return false;
        int dot = bare.LastIndexOf('.');
        return voiceBlocks.ContainsKey(bare) || (dot > 0 && (voiceBlocks.ContainsKey(bare[..dot]) || DrumVoiceFile.IsPath(bare[..dot])));
    }

    /// <summary>
    /// Why an instrument block has no live twin and plays the take Build made of it, or null when it has one: the one rule for every front. A voice in a choke
    /// group, a sampler 2.0 that reads its choke input, a synth 2.0 that follows its key, a gain curve and the drums blocks of <see cref="DrumsTakeReason"/>.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="projectRoot">The project folder, or null.</param>
    /// <param name="voiceBlocks">The drum-voice blocks of the song by name, or null.</param>
    /// <param name="song">The blocks of the song, or null: a sampler 2.0 that is cut by an input then plays its take (the caller that gives the song gives the cuts to Create too).</param>
    /// <returns>A short reason, or null.</returns>
    public static string? TakeReason(BlockNode block, string? projectRoot, IReadOnlyDictionary<string, BlockNode>? voiceBlocks = null, IReadOnlyCollection<BlockNode>? song = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (RendersOnOpen(block.Type)) return "it is rendered once when the song opens, as Build renders it, and that rendering plays";
        if (song is null && ChokeGroup.Voices(block).Values.Any(v => v.Group.Length > 0)) return "a voice in a choke group";   // another block may cut it
        if (song is not null && ChokeReason(block, song, projectRoot, voiceBlocks) is { } uncut) return uncut;
        return SamplerTwoReason(block, song is null ? null : PlannedChokeInputs(block, song)) ?? GainCurveReason(block) ?? SynthTwoReason(block)
            ?? DrumsTakeReason(block, projectRoot, voiceBlocks) ?? ModalReason(block)
            ?? (block.Type == "macro" ? MacroStream.TakeReason(block) : null)
            ?? (block.Type == "miauw" ? MiauwStream.TakeReason(block) : null)
            ?? (block.Type == "tracker" ? Tracker.TrackerLive.TakeReason(block, projectRoot) : null);
    }

    // the instruments whose take the build bends after the render (PitchBend.Apply)
    private static bool Bends(string type) => type is not ("delay-llama" or "tracker" or "sequencer");

    /// <summary>
    /// The input a clip comes in on. The hits of a drums block are its pattern, not the notes on <c>trigger</c>, but the volume, expression, pan and bend of that clip
    /// are on its sound in the build (<see cref="ClipControls"/>, <see cref="PitchBend"/>).
    /// </summary>
    /// <param name="type">The block type.</param>
    /// <returns>The name of the input.</returns>
    public static string NotesInput(string type) => type == "drums" ? "trigger" : "notes";

    // the names of the choke inputs a caller that knows the song gives to Create (empty values: only the names count for the reason)
    private static Dictionary<string, byte[]> PlannedChokeInputs(BlockNode block, IEnumerable<BlockNode> song) =>
        ChokeFeeds(block, song).ToDictionary(f => f.Input, _ => Array.Empty<byte>(), StringComparer.Ordinal);

    /// <summary>
    /// Why a modal block plays its take, or null when its twin plays it (plan/pulse-live P3): the twin gets the notes only, so a block that reads its blow,
    /// strike or FM input plays its take. One rule for Create and <see cref="TakeReason"/>.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <returns>A short reason, or null.</returns>
    public static string? ModalReason(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != ModalRenderer.Type) return null;
        return block.Froms.Any(f => !f.Disabled && ModalStream.SoundInputs.Contains(f.Input)) ? "its blow-in, strike-in or fm-in is not read live" : null;
    }

    /// <summary>
    /// Why a sampler 2.0 block plays its take, or null when its twin plays it (plan instrument-depth ID15): the twin gets the notes only, so a block that
    /// reads its choke input plays its take. One rule for Create and <see cref="TakeReason"/>.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="chokeInputs">The choke inputs the caller gives to Create by input name, or null for none: an input that is not among them plays the take.</param>
    /// <returns>A short reason, or null.</returns>
    public static string? SamplerTwoReason(BlockNode block, IReadOnlyDictionary<string, byte[]>? chokeInputs = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "sampler" || block.Sections.Count == 0) return null;
        // the notes that cut it (an input choke, or choke~group~block) are read live when the caller gives them (the planner reads them from the clips like the notes)
        bool unread = block.Froms.Any(f => !f.Disabled && f.Input != "notes" && !(ChokeGroup.IsChokeInput(f.Input) && chokeInputs?.ContainsKey(f.Input) == true));
        return unread ? "the choke input is not read live: it plays its take" : null;
    }

    /// <summary>
    /// Where the cuts of a sampler 2.0 or of the voices of a drum block come from, as Build reads them: the connections written to its <c>choke</c> input and the links of its choke group
    /// (<see cref="ChokeGroup.Links"/>: the notes of the samplers that cut the group and the hits of the drum blocks that cut it). Empty for any other block.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="song">The blocks of the song.</param>
    /// <returns>The connections, with the input name each is read under.</returns>
    public static IReadOnlyList<FromLine> ChokeFeeds(BlockNode block, IEnumerable<BlockNode> song)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(song);
        if (block.Type is "drums" or "drum-voice") return ChokeGroup.Links(block, song);
        if (block.Type != "sampler" || block.Sections.Count == 0) return [];
        return [.. block.Froms.Where(f => !f.Disabled && ChokeGroup.IsChokeInput(f.Input)), .. ChokeGroup.Links(block, song)];
    }

    /// <summary>
    /// Why a block that is cut (a choke group) cannot be cut live, or null: every cut must be a note of a clip or a hit of a drum block whose hits can be worked out (<see cref="CutsOf"/>).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="song">The blocks of the song.</param>
    /// <param name="projectRoot">The project folder, or null.</param>
    /// <param name="voiceBlocks">The drum-voice blocks of the song by name, or null.</param>
    /// <returns>A short reason, or null.</returns>
    public static string? ChokeReason(BlockNode block, IReadOnlyCollection<BlockNode> song, string? projectRoot, IReadOnlyDictionary<string, BlockNode>? voiceBlocks)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(song);
        if (ChokeGroup.Voices(block).Count > 0 && song.FirstOrDefault(b => !b.Skipped && ChokeGroup.Loop(block, b) is not null) is { } loop)
        {
            return $"it and {loop.Name} cut each other, which the build refuses";
        }

        foreach (FromLine feed in ChokeFeeds(block, song).Where(f => f.Output != "notes"))
        {
            BlockNode? cutter = song.FirstOrDefault(b => b.Name == feed.Block);
            if (cutter?.Type is not ("drums" or "drum-voice")) return $"{feed.Block} cuts it and its hits cannot be read live";
            if (DrumsTakeReason(cutter, projectRoot, voiceBlocks) is { } why) return $"{cutter.Name} cuts it and its hits cannot be read live: {why}";
        }

        return null;
    }

    /// <summary>
    /// The hits of a drum block that cut a choke group, as the output <c>choke~&lt;group&gt;</c> of its build: worked out from its pattern, with no sound made of it.
    /// </summary>
    /// <param name="block">The drums or drum-voice block.</param>
    /// <param name="template">Its template.</param>
    /// <param name="output">The output (<see cref="ChokeGroup.OutputName"/>).</param>
    /// <param name="timing">Where the take sits in the song.</param>
    /// <param name="bars">The bars of the take.</param>
    /// <param name="seed">The block's seed as the build gives it.</param>
    /// <param name="projectRoot">The project.</param>
    /// <param name="voiceBlocks">The drum-voice blocks of the song by name, or null.</param>
    /// <returns>The notes data of the output, or null when the hits cannot be made (the take says why).</returns>
    public static byte[]? CutsOf(BlockNode block, TemplateSpec template, string output, StreamTiming timing, int bars, ulong seed, string projectRoot,
        IReadOnlyDictionary<string, BlockNode>? voiceBlocks)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(timing);
        if (timing.Song is not null)
        {
            return RenderClock.Live(block, template, null, null, timing, bars, projectRoot) is { } whole
                ? CutsOf(whole.Block, template, output, whole.Timing, 1, seed, projectRoot, voiceBlocks) : null;
        }

        block = RenderClock.FromBarOne(UnitValues.Normalize(block, template.Sections));
        if (DrumsTakeReason(block, projectRoot, voiceBlocks) is not null) return null;
        RenderRequest request = RequestOf(block, template, null, timing, bars, seed, projectRoot) with { Blocks = voiceBlocks };
        try
        {
            return KitHitsOf(request)?.Chokes.FirstOrDefault(o => o.Role == output)?.Data;
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or IOException)
        {
            TwinRefusal.Say(ex.Message);
            return null;
        }
    }

    // the hits of a drum block on whatever it plays: the kit of its own voices, a kit of a drum-voice block or a file, a built-in kit, a sample set
    private static SampledInstruments.KitHits? KitHitsOf(RenderRequest request)
    {
        BlockNode block = request.Block;
        if (block.Type == "drum-voice") return DrumVoiceRenderer.PatternHitsOf(request);
        if (DrumKitSources.IsSynth(DrumKitSources.KitOf(block)))
        {
            string source = DrumKitSources.KitOf(block);
            SampleSet made = DrumVoiceRenderer.SetOfSource(request, source, DrumKitSources.VoicesOf(source, request.ProjectRoot, request.Blocks, block.Name).Item1);
            return SampledInstruments.KitHitsOf(request, made.Folder, made);
        }

        if (DrumKits.NameOf(block) is { } kit && DrumKits.IsVoiceKit(kit))
        {
            SampleSet set = DrumVoiceRenderer.SetOfKit(request, kit);
            return SampledInstruments.KitHitsOf(request, set.Folder, set);
        }

        return SampleSet.FolderOf(request.ProjectRoot, request.AmpleRoot, block) is { } folder ? SampledInstruments.KitHitsOf(request, folder) : null;
    }

    /// <summary>
    /// Why a synth 2.0 block plays its take, or null when its twin plays it (plan instrument-depth ID15): the follow source listens to the key input, which a twin
    /// gets only where the caller hands it the key's sound (Fuse, <c>Create</c> with a key). One rule for Create and <see cref="TakeReason"/>.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <returns>A short reason, or null.</returns>
    public static string? SynthTwoReason(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "synth" || block.Sections.Count == 0) return null;
        bool follow = block.Sections.SelectMany(s => s.All().Prepend(s)).SelectMany(s => s.Parameters)
            .Any(p => p.Value.Contains("follow", StringComparison.Ordinal));
        return follow ? "the follow source listens to the key input: it plays its take" : null;
    }

    // a synth 2.0 (plan instrument-depth ID15): the chains of its take as voices that go on; null (the take plays) when Build refuses the block
    private static SynthEngine.TakeStream? SynthTwoOf(
        BlockNode block, TemplateSpec template, byte[]? notes, StreamTiming timing, int bars, ulong seed, string projectRoot, byte[]? key)
    {
        if (SynthTwoReason(block) is not null && key is null) return null;   // the follow source with the key's sound: Build's follow curve
        block = UnitValues.Normalize(block, template.Sections);   // the units of the section options as Build writes them before the renderer reads them

        RenderRequest request = RequestOf(block, template, notes, timing, bars, seed, projectRoot);
        if (key is not null) request = request with { Inputs = new Dictionary<string, byte[]>(request.Inputs, StringComparer.Ordinal) { ["key"] = key } };
        string Text(string name) => block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v
            ? v
            : template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        if (Text("enabled") == "off") return null;
        int length = request.BarCount * request.SamplesPerBar;
        try
        {
            SynthRenderer.Setup s = SynthRenderer.Prepare(request, Text, request.SampleRate, length);
            SynthEngine.Take take = SynthEngine.Plan(
                s.Patch, s.Notes, length, request.SampleRate, request.Seed, s.Bpm, s.BeatsPerBar, s.SongStart, s.Sidechain, s.Tables, s.Samples, s.OperatorSamples,
                s.FilterCurves, s.Cc) ?? new SynthEngine.Take(null, [], length);
            return new SynthEngine.TakeStream(take, FloatTake.Makes("synth", true, timing.FloatMode));   // takes float: the twin gives the float take
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or IOException)
        {
            TwinRefusal.Say(ex.Message);
            return null;
        }
    }

    /// <summary>The hits of a kit twin as their samples with a gain, for a pad that plays them itself: nothing is rendered and the samples are shared.</summary>
    /// <param name="twin">The twin of a drum block, 16-bit.</param>
    /// <returns>For each channel the start, the sample and the gain (Q15) of every hit; null when a hit is more than that (the kit before kits, a cut hit, a gain of the block).</returns>
    internal static IReadOnlyList<IReadOnlyList<(long Start, short[] Sample, int Gain)>>? PlainHits(IStreamingInstrument twin)
    {
        if (twin is not ToneStream { GivesFloat: false } tones || tones.PlainHits() is not { } hits) return null;
        return hits;
    }

    /// <summary>
    /// Why an instrument with a moving gain (<see cref="GainCurve.Types"/>: gm, piano, bass, guitar, sampler, ...) plays its take, or null: its twin follows
    /// auto, lfo and env as the build does (<see cref="GainCurveLevels"/>), not a fade or a control. One rule for Create and <see cref="TakeReason"/>.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <returns>A short reason, or null.</returns>
    public static string? GainCurveReason(BlockNode block) => GainCurve.Has(block) && !GainCurve.Follows(block) ? "a fade or a control on its gain is not followed live: it plays its take" : null;

    /// <summary>Whether a block type has no live twin and is rendered once, off the audio thread, when the song opens (speech): Pulse plays that rendering.</summary>
    /// <param name="blockType">The block type.</param>
    /// <returns>True for speech.</returns>
    public static bool RendersOnOpen(string blockType) => blockType is "speech";

    /// <summary>Whether a block plays live where the sound is played at its own pace (the live tree of the Studio): the types with a twin, and speech.</summary>
    /// <param name="blockType">The block type.</param>
    /// <returns>True when the live tree may ask for its twin.</returns>
    public static bool PlaysInRealTime(string blockType) => Types.Contains(blockType) || blockType == "speech";

    /// <summary>Waits until a twin that is made beside the sound (speech) has its sound: before the first play, so that the song does not start without it.</summary>
    /// <param name="instrument">The twin.</param>
    /// <returns>False when its sound cannot be made (the build refuses the block): the take plays and says why. True at once for any other twin.</returns>
    public static Task<bool> WhenReady(IStreamingInstrument instrument)
    {
        ArgumentNullException.ThrowIfNull(instrument);
        return ChannelFold.Inside(instrument) is SpeechStream speech ? speech.Finished : Task.FromResult(true);
    }

    /// <summary>
    /// The twin of a speech block for the live tree of the Studio, which plays at the pace of the sound: its voice is made on a thread beside it and the twin does not wait for it. What
    /// works ahead of the sound (Pulse, an export) must not use it; it plays the take (<see cref="RendersOnOpen"/>).
    /// </summary>
    /// <param name="block">The block as the song has it.</param>
    /// <param name="template">Its template.</param>
    /// <param name="notes">The notes of words mode, or null.</param>
    /// <param name="timing">Where the take sits in the song.</param>
    /// <param name="bars">The bars of the take.</param>
    /// <param name="seed">The block's seed as the build gives it.</param>
    /// <param name="projectRoot">The project.</param>
    /// <returns>The instrument, or null: the take plays.</returns>
    public static IStreamingInstrument? SpeechInRealTime(BlockNode block, TemplateSpec template, byte[]? notes, StreamTiming timing, int bars, ulong seed, string projectRoot)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(timing);
        if (timing.Song is not null)
        {
            return RenderClock.Live(block, template, notes, null, timing, bars, projectRoot) is { } whole
                ? SpeechInRealTime(whole.Block, template, whole.Notes, whole.Timing, 1, seed, projectRoot) : null;
        }

        BlockNode read = RenderClock.FromBarOne(UnitValues.Normalize(block, template.Sections));
        return SpeechStream.Of(RequestOf(read, template, notes, timing, bars, seed, projectRoot));
    }

    /// <summary>An instrument that plays a take as it is (a block with no live twin): exact, no live notes, no allocation while it plays.</summary>
    /// <param name="blockType">The block type.</param>
    /// <param name="channels">The samples of the take, one array per channel (1 or 2, of the same length).</param>
    /// <returns>The instrument.</returns>
    public static IStreamingInstrument FromTake(string blockType, short[][] channels)
    {
        ArgumentNullException.ThrowIfNull(channels);
        if (channels.Length is < 1 or > 2 || channels.Any(c => c.Length != channels[0].Length)) throw new ArgumentException("one or two channels of one length", nameof(channels));
        return new FrameStream(blockType, new TakeSamples(channels));
    }

    private sealed class TakeSamples(short[][] channels) : IFrameSource
    {
        public int Channels => channels.Length;

        public long Length => channels[0].Length;

        public short At(long frame, int channel) => frame >= 0 && frame < channels[0].Length ? channels[channel][frame] : (short)0;
    }

    // a drums block on a kit that is not the legacy sound (Renderers.Drums): a kit of voices with the set and hits Build makes, the Big Rusty pack and a
    // .ampledrum file as a sample set; null (the block plays its take) when the kit cannot be read (DrumsTakeReason is asked before)
    private static ToneStream? KitOf(RenderRequest request, long length)
    {
        BlockNode block = request.Block;
        try
        {
            if (DrumKits.NameOf(block) is { } kit && DrumKits.IsVoiceKit(kit))
            {
                SampleSet set = DrumVoiceRenderer.SetOfKit(request, kit);
                SampledInstruments.KitHits hits = SampledInstruments.KitHitsOf(request, set.Folder, set);
                ToneHit[][] channels = hits.Right is null ? [[.. hits.Left]] : [[.. hits.Left], [.. hits.Right]];
                Func<int, int, ulong, ToneHit?> live = SampledInstruments.LiveKit(request, set.Folder, set);
                return new ToneStream("drums", channels, 0, length, (p, v, n) => live(p, v, n) is { } hit ? [hit] : null, FloatsOf(request));
            }

            return SampleSet.FolderOf(request.ProjectRoot, request.AmpleRoot, block) is { } folder ? SampleSetOf(request, folder, length) : null;
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or IOException)
        {
            TwinRefusal.Say(ex.Message);
            return null;
        }
    }

    // a drum-voice block (plan note-tools NT9): the voices are made as Build makes them, here off the audio thread, and the twin adds the hits and the note sum of Build's take
    private static IStreamingInstrument? DrumVoiceOf(RenderRequest request, bool floats)
    {
        if (DrumVoiceRenderer.TwinHitsOf(request) is not { } made) return null;
        long frames = (long)request.BarCount * request.SamplesPerBar;
        ToneStream stream = new("drum-voice", made.Channels, 0, frames, made.Live, floats);
        return made.WideNotes is { } notes ? new NotedFloatStream(stream, notes) : stream;
    }

    // a drums block on a kit of voices made by a drum-voice block or a .ampledrum file (kit synth:pad): the voices are made as Build makes them (DrumVoice.Render, with
    // the seed of this block), here off the audio thread, and the hits are the hits of Build's KitHitsOf; null (the take) when the voices cannot be made
    private static ToneStream? SynthKitOf(RenderRequest request)
    {
        try
        {
            string source = DrumKitSources.KitOf(request.Block);
            (IReadOnlyDictionary<string, DrumVoiceSpec> voices, _) = DrumKitSources.VoicesOf(source, request.ProjectRoot, request.Blocks, request.Block.Name);
            SampleSet set = DrumVoiceRenderer.SetOfSource(request, source, voices);
            SampledInstruments.KitHits hits = SampledInstruments.KitHitsOf(request, set.Folder, set);
            ToneHit[][] channels = hits.Right is null ? [[.. hits.Left]] : [[.. hits.Left], [.. hits.Right]];
            Func<int, int, ulong, ToneHit?> live = SampledInstruments.LiveKit(request, set.Folder, set);
            long frames = (long)request.BarCount * request.SamplesPerBar;
            return new ToneStream("drums", channels, 0, frames, (p, v, n) => live(p, v, n) is { } hit ? [hit] : null, FloatsOf(request));
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or IOException)
        {
            TwinRefusal.Say(ex.Message);
            return null;
        }
    }

    // the sample-set player (W21): the very hits Build adds, once per channel of the files as Build's second pass does (SampledInstruments.Stereo), and
    // live notes from the same set; null when Build refuses the block
    private static ToneStream? SampleSetOf(RenderRequest request, string folder, long length)
    {
        string type = request.Block.Type;
        try
        {
            StereoProbe probe = new();
            RenderRequest first = request with { SampleChannel = 1, Probe = probe };
            (List<ToneHit> left, List<ToneHit>? panned) = PassOf(first, folder);
            ToneHit[][] channels;
            RenderRequest? second = null;
            if (!probe.Seen)
            {
                channels = panned is null ? [[.. left]] : [[.. left], [.. panned]];
            }
            else
            {
                second = request with { SampleChannel = 2, Probe = probe };
                (List<ToneHit> mono, List<ToneHit>? right) = PassOf(second, folder);
                channels = [[.. left], [.. right ?? mono]];
            }

            Func<int, int, ulong, ToneHit?> one = LiveOf(first, folder);
            Func<int, int, ulong, ToneHit?>? two = second is null ? null : LiveOf(second, folder);
            return new ToneStream(type, channels, 0, length, (p, v, n) =>
            {
                ToneHit? a = one(p, v, n);
                if (a is null) return null;
                if (two is null) return [a];
                return two(p, v, n) is { } b ? [a, b] : null;
            }, FloatsOf(request), type == "drums" ? Unity : GainInHits(request));
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or IOException)
        {
            TwinRefusal.Say(ex.Message);
            return null;
        }
    }

    // the gain of a sampled bass, piano or guitar is in each hit
    private static int GainInHits(RenderRequest request) => BuiltInRenderers.ToneGain(request) is not 0 and int gain ? gain : Unity;

    // ample 3: whether the build writes the take of this block as a float take (the twin then gives the floats of that take)
    private static bool FloatsOf(RenderRequest request) => InstrumentOut.Floats(request.Block.Type, request);

    // one pass of the sample-set player: the hits of one channel of the files (a kit also gives a right channel when a voice is panned)
    private static (List<ToneHit> Left, List<ToneHit>? Right) PassOf(RenderRequest r, string folder)
    {
        if (r.Block.Type == "drums")
        {
            SampledInstruments.KitHits kit = SampledInstruments.KitHitsOf(r, folder);
            return (kit.Left, kit.Right);
        }

        SampledInstruments.HitSink sink = new(null);
        if (r.Block.Type == "piano") SampledInstruments.KeysInto(r, folder, sink);
        else if (r.Block.Type == "bass") SampledInstruments.BassInto(r, folder, sink);
        else SampledInstruments.Guitar.Into(r, folder, sink);
        return (sink.Hits, null);
    }

    private static Func<int, int, ulong, ToneHit?> LiveOf(RenderRequest r, string folder) =>
        r.Block.Type == "drums" ? SampledInstruments.LiveKit(r, folder) : SampledInstruments.LiveSet(r, folder);

    // the request a twin is made from: what Create plays and what GmIdentity names are the same take
    internal static RenderRequest RequestOf(BlockNode block, TemplateSpec template, byte[]? notes, StreamTiming timing, int bars, ulong seed, string projectRoot)
    {
        int rate = timing.DeviceRate;
        int samplesPerBar = timing.DeviceRate == timing.SongRate
            ? timing.SamplesPerBar
            : (int)((long)timing.SamplesPerBar * timing.DeviceRate / timing.SongRate);
        int count = Math.Max(1, bars);
        Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal);
        if (notes is not null) inputs["notes"] = notes;
        // a song with later tempos shows the block as one bar; which bars it sounds in is then in the span
        HashSet<int> active = timing.Span is null ? RenderClock.PlayedBars(block, timing.FirstBar, count) : [.. Enumerable.Range(timing.FirstBar, count)];
        return new RenderRequest(block, template, rate, samplesPerBar, timing.FirstBar, count, active, inputs, seed, projectRoot)
        {
            BeatsPerBar = timing.BeatsPerBar,
            AmpleVersion = timing.AmpleVersion,
            FloatTakes = timing.FloatTakes,
            FloatAll = timing.FloatAll,
            Span = timing.Span,
            SongOrigin = timing.DeviceRate == timing.SongRate ? timing.ClockStart : timing.ClockStart * timing.DeviceRate / Math.Max(1, timing.SongRate),
            // as Build: a tracker that follows the song works its tempo out from the exact length of a bar
            ExactSamplesPerBar = timing.Span is not null ? samplesPerBar : block.Type == "tracker" && timing.TempoMilli > 0 ? timing.BeatsPerBar * 60.0 * rate * 1000 / timing.TempoMilli : 0,
        };
    }

    /// <summary>
    /// Everything that decides the sound of a <c>gm</c> take, as one identity: the block's values and the template's, the notes, the timing, the seed and the SoundFont
    /// file (its path, size, write time and content). The take's level (<c>level auto</c>) and the fade at its end belong to the whole take, so a change anywhere in it
    /// is a change of every frame; a key of a part of the take must use this and nothing smaller. The same rule keys the twin's measures.
    /// </summary>
    /// <param name="block">The block as the song has it.</param>
    /// <param name="template">Its template.</param>
    /// <param name="notes">The notes the block gets.</param>
    /// <param name="timing">Where the take sits in the song.</param>
    /// <param name="bars">The bars of the take.</param>
    /// <param name="seed">The block's seed as the build gives it.</param>
    /// <param name="projectRoot">The project (a SoundFont file of the project).</param>
    /// <param name="content">The identity of a file's content (<see cref="SampleFingerprints.Identity"/>), or null for its hash by size and time.</param>
    /// <returns>The identity.</returns>
    public static string GmIdentity(BlockNode block, TemplateSpec template, byte[]? notes, StreamTiming timing, int bars, ulong seed, string projectRoot,
        Func<string, string>? content = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(timing);
        RenderRequest request = RequestOf(block, template, notes, timing, bars, seed, projectRoot);
        return TwinMeasures.KeyOf(request, GmFont(request), content);
    }

    /// <summary>Whether a <c>gm</c> twin made now with these measures starts without a dry pass over its whole take: its take was measured before.</summary>
    /// <param name="block">The block as the song has it.</param>
    /// <param name="template">Its template.</param>
    /// <param name="notes">The notes the block gets.</param>
    /// <param name="timing">Where the take sits in the song.</param>
    /// <param name="bars">The bars of the take.</param>
    /// <param name="seed">The block's seed as the build gives it.</param>
    /// <param name="projectRoot">The project (a SoundFont file of the project).</param>
    /// <param name="measures">The measures.</param>
    /// <returns>True when the measure is known.</returns>
    public static bool GmMeasured(BlockNode block, TemplateSpec template, byte[]? notes, StreamTiming timing, int bars, ulong seed, string projectRoot, TwinMeasures measures)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(timing);
        ArgumentNullException.ThrowIfNull(measures);
        RenderRequest request = RequestOf(block, template, notes, timing, bars, seed, projectRoot);
        return measures.Known(TwinMeasures.KeyOf(request, GmFont(request), measures.Content, measures.Portable));
    }

    /// <summary>
    /// The identity of every sample file a block plays from (T5): its own <c>kit</c> or <c>set</c> folder, the kits of its voice map and its fallback, each WAV file
    /// with its path, size, write time and content, the settings file of the folder, and for an <c>.sfz</c> set the file and the hashes of everything it reads. Empty for a block
    /// that names no sample set. A change of any of these changes every frame of the take (a round robin or a layer is chosen over the whole take).
    /// </summary>
    /// <param name="block">The block as the song has it.</param>
    /// <param name="projectRoot">The project (a set of the project, or the place a pack is searched from).</param>
    /// <param name="content">The identity of a file's content (<see cref="SampleFingerprints.Identity"/>), or null for its hash by size and time.</param>
    /// <param name="listOnly">True: only which files there are is wanted (<paramref name="content"/> is told each), so an <c>.sfz</c> is not read through.</param>
    /// <returns>The identity text, or an empty text.</returns>
    /// <exception cref="NotSupportedException">The block names a <c>.ampledrum</c> kit (made of voices; not keyed yet).</exception>
    public static string SampleFilesIdentity(BlockNode block, string projectRoot, Func<string, string>? content = null, bool listOnly = false)
    {
        ArgumentNullException.ThrowIfNull(block);
        string Stat(string path) => SampleFingerprints.Describe(path, content);
        if (block.Type == "sequencer")
        {
            // the sequence file, and every sample, loop, set folder and SoundFont its channels name (what Build reads), each by content, with the settings file of a set folder
            StringBuilder files = new();
            IReadOnlyList<string> list = SequencerFiles.Of(projectRoot, null, block);
            foreach (string file in list) files.Append(Stat(file)).Append('\n');
            foreach (string? folderOf in list.Select(Path.GetDirectoryName).Distinct(StringComparer.Ordinal))
            {
                if (folderOf is not null) files.Append("settings=").Append(Stat(Path.Combine(folderOf, SampleSet.SettingsFile))).Append('\n');
            }
            return files.ToString();
        }

        // the module and every sample beside it, by what they hold; the text of the song is in the key already
        // every file the block names in or beside its sections, by the list of the build (SynthFiles); the text of a block without them is as it was
        (IReadOnlyList<string> zones, string? sfz) = Voice.SamplerFiles.Names(block);
        string named = string.Concat(Voice.SynthFiles.Of(block).Concat(zones).Select(NamedFile)) + (sfz is null ? string.Empty : NamedSfz(sfz));
        string NamedFile(string file)
        {
            try
            {
                return "named=" + Stat(EngineFiles.Resolve(projectRoot, file)) + "\n";
            }
            catch (Ample.Core.Abstractions.AmpleException)
            {
                return "named=refused\n";   // Build refuses it with its own message
            }
        }

        string NamedSfz(string file)
        {
            try
            {
                string full = EngineFiles.Resolve(projectRoot, file);
                string text = NamedFile(file) + "reading=" + SampleSet.SfzReading + "\n";
                if (listOnly || !File.Exists(full)) return text;
                return text + string.Concat(Engine.Sfz.SfzReader.UsedFiles(full, EngineFiles.ReadRootOf(projectRoot), projectJail: true).Select(f => f.RelativePath + "=" + f.Hash + "\n"));
            }
            catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or IOException or InvalidDataException)
            {
                return "sfz=refused\n";   // Build refuses it with its own message
            }
        }

        // no token: the key of a segment is asked without one for every block
        if (block.Type == "tracker") return string.Concat(Tracker.TrackerFiles.Of(projectRoot, null, block).Select(f => Stat(f) + "\n"));

        string? folder = SampleSet.FolderOf(projectRoot, block);
        if (folder is null && block.Type is "sampler" or "import-audio")
        {
            // the one file of the block: its path, size, write time and what it holds
            return ImportAudioRenderer.FileOf(projectRoot, block) is { } wav ? named + "file=" + Stat(wav) : named + "file=missing";
        }

        // the recording of an ambience block (without one it is silent, or Build refuses it)
        if (block.Type == "ambience" && ImportAudioRenderer.FileOf(projectRoot, block) is { } recording) return named + "file=" + Stat(recording);
        if (folder is null) return named;
        if (folder.EndsWith(".ampledrum", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException($"{block.Name}: a kit made of voices ({folder}) is not yet audited for local keys");
        }

        StringBuilder s = new(named);
        foreach (string name in new[] { folder }.Concat(SampledInstruments.ExtraKitFolders(block)).Distinct(StringComparer.Ordinal))
        {
            s.Append("folder=").Append(name).Append('\n');
            string full;
            try
            {
                full = SampleSet.ResolveFolder(projectRoot, null, name);
            }
            catch (Ample.Core.Abstractions.AmpleException)
            {
                s.Append("missing\n");   // Build refuses it with its own message; the key just must not equal one of a kit that is there
                continue;
            }

            if (SampleSet.IsSfz(name))
            {
                s.Append(CultureInfo.InvariantCulture, $"sfz={Stat(full)}|reading={SampleSet.SfzReading}\n");
                if (!listOnly) foreach ((string Name, string Hash) h in SampleSet.Hashes(projectRoot, null, name)) s.Append(h.Name).Append('=').Append(h.Hash).Append('\n');
                continue;
            }

            foreach (string file in EngineFiles.FilesIn(full, "*.wav").Order(StringComparer.Ordinal)) s.Append(Stat(file)).Append('\n');
            s.Append("settings=").Append(Stat(Path.Combine(full, SampleSet.SettingsFile))).Append('\n');
        }

        return s.ToString();
    }

    /// <summary>The SoundFont file a <c>gm</c>, <c>midi</c> or <c>midi-render</c> block plays, with its content; empty for another block or one whose font cannot be found.</summary>
    /// <param name="block">The block.</param>
    /// <param name="template">Its template.</param>
    /// <param name="projectRoot">The project.</param>
    /// <param name="content">The identity of a file's content, or null for its hash by size and time.</param>
    /// <returns>The identity text.</returns>
    public static string SoundFontIdentity(BlockNode block, TemplateSpec template, string projectRoot, Func<string, string>? content = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(template);
        if (!SoundFonts.Contains(block.Type)) return string.Empty;
        try
        {
            string path = GmFont(RequestOf(block, template, null, new StreamTiming(44100, 44100, 44100, 4, 1, Ample.Language.AmpleVersions.Current, false, false), 1, 0, projectRoot));
            return "font=" + SampleFingerprints.Describe(path, content);
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return string.Empty;   // not installed or not a project path: the plan refuses the block with its own words
        }
    }

    // the SoundFont file of a gm block, for the key of its measures (as the plan finds it; an unknown one keys on its name, the plan refuses it anyway)
    private static string GmFont(RenderRequest r)
    {
        string file = r.Block.Parameters.FirstOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"') is { Length: > 0 } own
            ? own
            : r.Template.Parameters.GetValueOrDefault("file") ?? string.Empty;
        string path = Ample.Audio.Instruments.SoundFontAsset.Resolve(r.ProjectRoot, r.AmpleRoot, file);
        return File.Exists(path) || !string.Equals(file, Ample.Audio.Instruments.SoundFontAsset.TemplateDefault, StringComparison.Ordinal)
            ? path
            : Ample.Audio.Instruments.SoundFontAsset.Resolve(r.ProjectRoot, r.AmpleRoot, Ample.Audio.Instruments.SoundFontAsset.GeneralMidi);
    }

    // a SoundFont player (W19): its plans as Build makes them, and the twin learns the take's level from them; null when Build would refuse the block, or when
    // the notes carry a bend (Build bends the whole take afterwards) or a midi-render gets neither notes nor a sequence
    internal static SoundFontStream? SoundFontOf(RenderRequest request, byte[]? notes, long length, TwinMeasures? measures)
    {
        string type = request.Block.Type;
        if (notes is not null && notes.AsSpan().IndexOf("\"bend\""u8) >= 0) return null;
        bool sequence = notes is { Length: > 4 } && notes.AsSpan(0, 4).SequenceEqual("MThd"u8);
        if (type == "midi-render")
        {
            if (notes is null) return null;
            if (sequence) request = request with { Inputs = new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["sequence"] = notes } };
        }

        try
        {
            if (BuiltInRenderers.SoundFontPlansOf(request) is not { } made) return null;
            bool floats = InstrumentOut.Floats(type, request);   // ample 3: the twin plays the floats of the take, its measures are its own
            if (measures is null || type != "gm" || floats) return new SoundFontStream(type, made.Plans, made.Summed, made.SoftLimit, made.Stereo, length, !made.Summed, null, floats);

            // a gm take measured before (the same block, notes, timing and font): its level and end fade are taken, the dry pass is not run again
            SoundFontStream? first = null;
            string key = TwinMeasures.KeyOf(request, GmFont(request), measures.Content, measures.Portable);
            if (measures.EstimateFrames > 0 && !measures.Known(key))
            {
                // never measured and a mode that is an approximation all the way: a level guessed from the first seconds now, the whole take measured after the start
                IReadOnlyList<TwinMeasure> guessed = measures.Guess(
                    key,
                    () =>
                    {
                        first = new SoundFontStream(type, made.Plans, made.Summed, made.SoftLimit, made.Stereo, length, !made.Summed, null, false, measures.EstimateFrames);
                        return first.Measured;
                    },
                    () => new SoundFontStream(type, made.Plans, made.Summed, made.SoftLimit, made.Stereo, length, !made.Summed, oneThread: measures.OneThread, stop: measures.PassStop).Measured);
                return first ?? new SoundFontStream(type, made.Plans, made.Summed, made.SoftLimit, made.Stereo, length, !made.Summed, guessed);
            }

            IReadOnlyList<TwinMeasure> known = measures.Of(key, () =>
            {
                first = new SoundFontStream(type, made.Plans, made.Summed, made.SoftLimit, made.Stereo, length, !made.Summed, oneThread: measures.OneThread, stop: measures.PassStop);
                return first.Measured;
            });
            return first ?? new SoundFontStream(type, made.Plans, made.Summed, made.SoftLimit, made.Stereo, length, !made.Summed, known);
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or IOException)
        {
            TwinRefusal.Say(ex.Message);
            return null;   // Build refuses the block too (a missing font, an SF3 font without engine float, a bad value): its take shows why
        }
    }

    /// <summary>Makes the streaming twin of an instrument block, or null when there is none.</summary>
    /// <param name="blockType">The block type.</param>
    /// <param name="text">The text of a parameter as the engine reads it.</param>
    /// <param name="notes">The notes the block gets (the take of the block that makes them), or null for none.</param>
    /// <param name="timing">Where the take sits in the song.</param>
    /// <param name="bars">The bars of the take (the song's length for a block that is not placed).</param>
    /// <param name="tieFrames">The frames tied pieces may be apart (<see cref="TieJoin.BlockFrames(BlockNode, int)"/>); null reads the ties word of the text.</param>
    /// <returns>The instrument, or null.</returns>
    public static IStreamingInstrument? Create(string blockType, Func<string, string> text, byte[]? notes, StreamTiming timing, int bars, int? tieFrames = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(timing);
        string T(string name) => (text(name) ?? string.Empty).Trim().Trim('"');
        int rate = timing.DeviceRate;
        int samplesPerBar = timing.DeviceRate == timing.SongRate ? timing.SamplesPerBar : (int)((long)timing.SamplesPerBar * timing.DeviceRate / timing.SongRate);
        long length = (long)Math.Max(1, bars) * samplesPerBar;
        if (blockType != "synth") return null;
        if (T("enabled") == "off") return new SynthStream([], null, length, false, 0);
        SynthRenderer.SynthSettings settings = SynthRenderer.SettingsOf(T, rate);
        // the curves as Synth.cs reads them (the same text tests, the same points and ranges): a gain curve scales the sum and the voices play at 0 dB, a cutoff curve
        // gives the low pass a cutoff at every sample; a curve that cannot be followed live (a fade, a malformed text) gives no twin
        LiveCurve? gains = null, cutoffs = null;
        if (Automation.Is(T("gain")))
        {
            gains = LiveCurve.Of(T("gain"), timing, FixedAudio.GainFromCentiDb, fades: false, scale: 100);
            if (gains is null) return null;
            settings = settings with { Gain = 32768 };
        }

        if (Automation.Is(T("cutoff")) && (cutoffs = LiveCurve.OfCenti(T("cutoff"), timing, 40, 20000)) is null) return null;
        if (Automation.Is(T("detune")))
        {
            // the voices read it at every sample of the take, as in the build; not a curve the reader follows (a fade, a control): the take plays
            int[]? detune = null;
            try
            {
                if (length <= int.MaxValue) detune = SynthRenderer.DetuneCurveOf(T("detune"), samplesPerBar, rate, timing.FirstBar, (int)length);
            }
            catch (Ample.Core.Abstractions.AmpleException)
            {
                // Build refuses the curve; the take says why
            }

            if (detune is null) return null;
            settings = settings with { DetuneCurve = detune };
        }

        (List<SynthRenderer.SynthNote> notesOf, Dictionary<int, List<(int Start, int End, int Pitch)>> paths) = SynthRenderer.VoicesOf(
            notes, timing.FirstBar, Math.Max(1, bars), samplesPerBar, (decimal)timing.BeatsPerBar, rate, tieFrames ?? TieJoin.FramesOf(T("ties"), timing.AmpleVersion));
        long origin = (long)(timing.FirstBar - 1) * samplesPerBar;   // attack, decay, sustain and release as curves: read at each note's start, as Synth.cs does
        SynthRenderer.SynthVoice[] voices = [.. notesOf.Select((n, i) => new SynthRenderer.SynthVoice(
            n, paths.GetValueOrDefault(i), SynthRenderer.AtNote(settings, T, origin + n.Start, samplesPerBar, rate), rate))];
        long coefficient = settings.Cutoff < ((rate / 2) - 1) * 100 && settings.Cutoff < 1900000 ? AudioEffects.CoefficientCenti(settings.Cutoff, rate) : 0;
        return new SynthStream(voices, settings, length, notesOf.Any(n => n.Pan != 0), coefficient, rate) { Gains = gains, Cutoffs = cutoffs, Timing = timing };
    }

    /// <summary>
    /// The synth: its voices (the very steppers the renderer uses) start at their sample, add into the frame (panned when a note is), and the block's one-pole low
    /// pass runs over the sum; no allocation while it plays (a loop resets the voices).
    /// </summary>
    // a key pressed (a voice) or let go (no voice), in the order it happened: one queue per instrument (Z69); made off the audio thread, only read on it
    private sealed record SynthLiveEvent(SynthRenderer.SynthVoice? On, int Pitch);

    // the steps of a live voice for BentStepper (made once: no allocation on the audio thread)
    private static readonly Func<SynthRenderer.SynthVoice, int> StepSynth = v => v.Step();

    private static readonly Func<ToneHit, int> StepTone = h => h.Step();

    // Gain: the gain that is in the hits already (32768 is 0 dB), of the twin that made them
    private sealed record ToneLiveEvent(ToneHit[]? Hits, int Pitch, int Gain = Unity);

    private const int Unity = 32768;

    // the keys that go up, made once: the audio thread lets go of a note without allocating
    private static readonly SynthLiveEvent[] SynthOffs = [.. Enumerable.Range(0, 128).Select(p => new SynthLiveEvent(null, p))];
    private static readonly ToneLiveEvent[] ToneOffs = [.. Enumerable.Range(0, 128).Select(p => new ToneLiveEvent(null, p))];

    /// <summary>Gets the frames a knob glides over in an instrument twin (the gain of a sounding synth voice, the synth's low pass; plan/pulse-live P2).</summary>
    public const int KnobGlide = 256;

    // the most sounding notes a twin carries over from the one it takes over from (plan/pulse-live P2); more: the swap fades instead
    private const int MostCarried = 64;

    /// <summary>One step of the low pass on the sum of the synth without sections, as the build takes it. It never puts two states in the other order.</summary>
    /// <param name="state">The state.</param>
    /// <param name="input">The sample.</param>
    /// <param name="a">The coefficient, 0 to 32768.</param>
    /// <returns>The next state, which is also the sample given.</returns>
    internal static long LowPassStep(long state, long input, long a) => state + (a * (input - state) >> 15);

    private sealed class SynthStream : IRetunableInstrument, IFloatInstrument, IWalked, Ample.Audio.Live.IPreparedNotes
    {
        private readonly SynthRenderer.SynthVoice[] byStart;
        // voices of the twin this one took over from that still sound (plan/pulse-live P2): their own values, the new gain glided in
        private readonly SynthRenderer.SynthVoice[] carried = new SynthRenderer.SynthVoice[MostCarried];
        private int carriedCount;
        // the coefficient of the low pass gliding to this twin's after a take-over; Pass: no filter (the output is the input)
        private long glideCoefficient;
        private long glideTarget;
        private int glideLeft;
        private const long Pass = 32768;
        private readonly SynthRenderer.SynthVoice[] active;
        private readonly bool stereo;
        private readonly long coefficient;
        private readonly long[] low = new long[2];
        private readonly SynthRenderer.SynthSettings? settings;
        private readonly int rate;
        private readonly SynthRenderer.SynthVoice?[] played = new SynthRenderer.SynthVoice?[MaxLive];
        // one queue in the order the keys were pressed and let go (Z69): a key pressed again in the same buffer must not be let go by the release of the press before it
        private readonly System.Collections.Concurrent.ConcurrentQueue<SynthLiveEvent> events = new();
        private readonly LiveBend bend = new();
        private readonly BentStepper[] bentLive = new BentStepper[MaxLive];
        private int activeCount;
        private int next;
        private long liveCount;
        private long curveCoefficient;
        private int curveCenti = -1;

        // the most live notes at once; one more takes the place of the oldest (voice stealing, W16)
        private const int MaxLive = 32;

        public SynthStream(SynthRenderer.SynthVoice[] voices, SynthRenderer.SynthSettings? settings, long length, bool stereo, long coefficient, int rate = 48000)
        {
            this.settings = settings;
            this.rate = rate;
            byStart = [.. voices.OrderBy(v => v.Start)];
            active = new SynthRenderer.SynthVoice[Math.Max(1, voices.Length)];
            LengthFrames = length;
            this.stereo = stereo;
            this.coefficient = coefficient;
        }

        /// <summary>Gets the curve on the gain of the sum (Q15), or null.</summary>
        public LiveCurve? Gains { get; init; }

        /// <summary>Gets the curve on the cutoff in hundredths of a hertz, or null.</summary>
        public LiveCurve? Cutoffs { get; init; }

        /// <summary>Gets where the take sits, which the curves need.</summary>
        public StreamTiming? Timing { get; init; }

        // the low pass on the sum is the one shared state: a constant cutoff below the top, or a curve
        private bool Filtered => coefficient > 0 || Cutoffs is not null;

        public string BlockType => "synth";

        public int Channels => stereo ? 2 : 1;

        public long LengthFrames { get; }

        public long Position { get; private set; }

        public bool NoteOn(int pitch, int velocity)
        {
            if (PrepareLive(pitch, velocity) is not { } made) return false;
            StartLive(made);
            return true;
        }

        public object? PrepareLive(int pitch, int velocity)
        {
            if (settings is null) return null;
            // made here (not on the audio thread): a note held until it is let go, centred, the block's sound
            // (a curve on the detune is read from where the song is now)
            int start = settings.DetuneCurve is null ? 0 : (int)Math.Clamp(Position, 0, LengthFrames);
            SynthRenderer.SynthNote note = new(start, int.MaxValue / 4, Math.Clamp(pitch, 0, 127), Math.Clamp(velocity, 1, 127), 0, 0, 0, -1, 100, false, false, 0);
            return new SynthLiveEvent(new SynthRenderer.SynthVoice(note, null, settings, rate), pitch);
        }

        public void StartLive(object made) => events.Enqueue((SynthLiveEvent)made);

        public void NoteOff(int pitch) => events.Enqueue(SynthOffs[Math.Clamp(pitch, 0, 127)]);

        public void Bend(double semitones) => bend.Set(semitones);

        // ample 3: the sum of the voices as floats, not clipped to 16 bits (Synth.cs writes the take so)
        public bool Floats { get; set; }

        public bool GivesFloat => Floats;

        public void RenderFloat(Span<float> interleaved, int frames, int channels)
        {
            if (!Floats) throw new InvalidOperationException("this twin gives no floats");
            RenderCore(default, interleaved, frames, channels);
        }

        public void Render(Span<int> interleaved, int frames, int channels) => RenderCore(interleaved, default, frames, channels);

        private void RenderCore(Span<int> interleaved, Span<float> floating, int frames, int channels)
        {
            TakeLive();
            bend.Begin(frames, rate);
            for (int f = 0; f < frames; f++, Position++)
            {
                long at = Position;
                (long left, long right) = TakeAt(at);
                for (int k = 0; k < carriedCount; k++)
                {
                    SynthRenderer.SynthVoice v = carried[k];
                    int voiced = v.Step();
                    if (stereo)
                    {
                        left += (int)((long)voiced * PanTable.LeftGain(v.Position) >> 15);
                        right += (int)((long)voiced * PanTable.RightGain(v.Position) >> 15);
                    }
                    else
                    {
                        left += voiced;
                    }

                    if (v.Steps >= v.Total) carried[k--] = carried[--carriedCount];
                }

                for (int k = 0; k < MaxLive; k++)
                {
                    if (played[k] is not { } v) continue;
                    int voiced;
                    if (bend.Active)
                    {
                        voiced = bentLive[k].Next(bend.Ratio(f), StepSynth, v);   // the wheel: the live voice steps faster or slower
                    }
                    else
                    {
                        voiced = v.Step();
                        bentLive[k].Plain(voiced);
                    }

                    left += voiced;
                    if (stereo) right += voiced;
                    if (v.Steps >= v.Total) played[k] = null;
                }

                int l = (int)left, r = stereo ? (int)right : l;
                long a = coefficient;
                if (glideLeft > 0)
                {
                    glideCoefficient += (glideTarget - glideCoefficient) / glideLeft;   // a knob turned: the last step lands on the new coefficient
                    glideLeft--;
                    a = glideCoefficient;
                }

                if (Cutoffs is not null) a = CurveAt(at);
                if (a > 0 || Cutoffs is not null)
                {
                    low[0] = LowPassStep(low[0], l, a);
                    l = (int)low[0];
                    if (stereo)
                    {
                        low[1] = LowPassStep(low[1], r, a);
                        r = (int)low[1];
                    }
                    else
                    {
                        r = l;
                    }
                }
                else
                {
                    low[0] = l;   // no low pass: its state follows the sum, so a knob that brings the low pass in starts from where the sound is
                    low[1] = r;
                }

                if (Gains is { } gains && Timing is { } songTime)
                {
                    int g = gains.At(songTime.SongSample(at));   // on the sum, after the low pass, as Build does
                    l = (int)((long)l * g >> 15);
                    r = stereo ? (int)((long)r * g >> 15) : l;
                }

                int i = f * channels;
                if (!floating.IsEmpty)
                {
                    floating[i] = l / 32768f;
                    for (int ch = 1; ch < channels; ch++) floating[i + ch] = (ch == 1 ? r : l) / 32768f;
                    continue;
                }

                interleaved[i] = FixedAudio.Clip(l);
                for (int ch = 1; ch < channels; ch++) interleaved[i + ch] = FixedAudio.Clip(ch == 1 ? r : l);
            }
        }

        // the sum of the voices of the take at a frame, each stepped once
        private (long Left, long Right) TakeAt(long at)
        {
            long left = 0, right = 0;
            while (next < byStart.Length && byStart[next].Start <= at)
            {
                SynthRenderer.SynthVoice v = byStart[next++];
                if (v.Start + v.Total <= at) continue;   // ended before now: nothing to step (a jump into the take, phase 3)
                while (v.Start + v.Steps < at && v.Steps < v.Total) v.Step();   // a voice that began before the take: silent steps up to now
                if (v.Steps < v.Total) active[activeCount++] = v;
            }

            for (int k = 0; k < activeCount; k++)
            {
                SynthRenderer.SynthVoice v = active[k];
                int voiced = v.Step();
                if (stereo)
                {
                    left += (int)((long)voiced * PanTable.LeftGain(v.Position) >> 15);
                    right += (int)((long)voiced * PanTable.RightGain(v.Position) >> 15);
                }
                else
                {
                    left += voiced;
                }

                if (v.Steps >= v.Total)
                {
                    active[k--] = active[--activeCount];   // done: the last one takes its place (the sum does not care about order)
                }
            }

            return (left, right);
        }

        // the coefficient a curve on the cutoff gives at a frame
        private long CurveAt(long at)
        {
            if (Cutoffs is not { } cutoffs || Timing is not { } timing) return coefficient;
            int centi = cutoffs.At(timing.SongSample(at));
            if (centi != curveCenti)
            {
                curveCoefficient = AudioEffects.CoefficientCenti(centi, rate);   // as LowPassCurve: worked out when the cutoff changes
                curveCenti = centi;
            }

            return curveCoefficient;
        }

        // the live notes asked for since the last buffer: new ones take a free place or the oldest one's, a let-go note starts its release
        private void TakeLive()
        {
            while (events.TryDequeue(out SynthLiveEvent? e))
            {
                if (e.On is { } on)
                {
                    int slot = Array.FindIndex(played, v => v is null);
                    if (slot < 0) slot = (int)(liveCount % MaxLive);   // the oldest place goes
                    played[slot] = on;
                    bentLive[slot].Reset(0);
                    liveCount++;
                    continue;
                }

                foreach (SynthRenderer.SynthVoice? v in played)
                {
                    if (v is not null && v.Pitch == e.Pitch) v.ReleaseNow();
                }
            }
        }

        public void Restart()
        {
            Position = 0;
            next = 0;
            activeCount = 0;
            carriedCount = 0;   // the notes of the twin taken over from belong to its lap
            glideLeft = 0;
            Array.Clear(low);
            foreach (SynthRenderer.SynthVoice v in byStart) v.Reset();
        }

        // the coefficient the low pass runs with now (Pass when there is none)
        private long Coefficient => glideLeft > 0 ? glideCoefficient : coefficient > 0 ? coefficient : Pass;

        // plan/pulse-live P2: the voices that sound go on here with their values and glide to this twin's gain; the low pass keeps its state and glides to this
        // twin's cutoff; the voices of the take that start from the place on are this twin's. A curve on the gain or the cutoff is refused (the swap fades instead)
        public bool TakeOver(IStreamingInstrument playing)
        {
            if (playing is not SynthStream old || settings is null || old.settings is null) return false;
            if (old.stereo != stereo || old.rate != rate || old.LengthFrames != LengthFrames || old.Floats != Floats) return false;
            if (Gains is not null || Cutoffs is not null || old.Gains is not null || old.Cutoffs is not null || Position != 0) return false;
            old.TakeLive();   // keys pressed or let go in the last moment
            if (old.activeCount + old.carriedCount > carried.Length) return false;
            long at = old.Position;
            Position = at;
            while (next < byStart.Length && byStart[next].Start < at) next++;   // they sound on the old twin's voices, which go on here
            for (int k = 0; k < old.activeCount; k++) carried[carriedCount++] = old.active[k];
            for (int k = 0; k < old.carriedCount; k++) carried[carriedCount++] = old.carried[k];
            for (int k = 0; k < carriedCount; k++) carried[k].GlideGain(settings.Gain, KnobGlide);
            for (int k = 0; k < MaxLive; k++)
            {
                played[k] = old.played[k];
                bentLive[k] = old.bentLive[k];
                played[k]?.GlideGain(settings.Gain, KnobGlide);
            }

            liveCount = old.liveCount;
            low[0] = old.low[0];
            low[1] = old.low[1];
            long from = old.Coefficient, to = coefficient > 0 ? coefficient : Pass;
            if (from != to)
            {
                glideCoefficient = from;
                glideTarget = to;
                glideLeft = KnobGlide;
            }

            return true;
        }

        // the voices come back from the notes and their age; the low pass on the sum is the one shared state (exact only without it, see WalkTo)
        public bool SkipTo(long frame)
        {
            Restart();
            Position = frame;
            return !Filtered;
        }

        public long Walked { get; private set; }

        public bool FromStart { get; private set; }

        // The low pass is the one state the notes do not give. A step of it never puts two states in the other order (a is at most 32768), so one that starts at the highest
        // state there can be and one at the lowest keep the true one between them: where the two are equal, that is the state of the take, to the last bit. How long that
        // takes follows the cutoff. A stretch where they do not meet (a silence leaves them apart) is tried again from further back, at last from the start of the take.
        // In a silence a step that changes nothing is the last one that has to be taken: every next one is the same, unless a curve moves the cutoff.
        public bool WalkTo(long frame)
        {
            Walked = 0;
            FromStart = false;
            if (SkipTo(frame) || frame <= 0) return true;
            long a = Math.Max(1, Cutoffs is null ? coefficient : CurveAt(frame));
            long last = 0;   // where the last note before the place ends: only sound brings the two together
            foreach (SynthRenderer.SynthVoice v in byStart)
            {
                if (v.Start < frame) last = Math.Max(last, Math.Min(frame, v.Start + v.Total));
            }

            if (last <= 0) return true;   // nothing sounded yet: the state is still 0, as SkipTo left it

            for (long back = 1024 + (32 * 32768 / a); ; back *= 4)
            {
                long begin = Math.Max(0, last - back);
                SkipTo(begin);
                long most = begin == 0 ? 0 : 1L << 32;   // the sum is an int, so no state lies outside; at the start the state is 0
                (long over, long under, long overRight, long underRight) = (most, -most, most, -most);
                for (; Position < frame; Position++)
                {
                    (long left, long right) = TakeAt(Position);
                    if (Cutoffs is not null) a = CurveAt(Position);
                    (long, long, long, long) before = (over, under, overRight, underRight);
                    over = LowPassStep(over, (int)left, a);
                    under = LowPassStep(under, (int)left, a);
                    if (stereo)
                    {
                        overRight = LowPassStep(overRight, (int)right, a);
                        underRight = LowPassStep(underRight, (int)right, a);
                    }

                    if (Position >= last && Cutoffs is null && before == (over, under, overRight, underRight)) break;
                }

                Walked += Position - begin;
                if (over != under || (stereo && overRight != underRight)) continue;
                low[0] = over;
                low[1] = stereo ? overRight : 0;
                Position = frame;
                FromStart = begin == 0;
                return true;
            }
        }

        public long[] SaveState() => !Filtered ? [] : [low[0], low[1]];

        public void RestoreState(long[] values)
        {
            ArgumentNullException.ThrowIfNull(values);
            if (!Filtered) return;
            if (values.Length != 2) throw new ArgumentException("a state of another length", nameof(values));
            low[0] = values[0];
            low[1] = values[1];
        }
    }

    /// <summary>
    /// A source that plays a file or makes sound itself (W23): at every frame the sample its take has there, from the very function Build writes the
    /// take with. No live notes; no allocation while it plays.
    /// </summary>
    private sealed class FrameStream(string blockType, IFrameSource source, bool floats = false) : ISeekableInstrument, IFloatInstrument
    {
        // ample 3: the build writes the take of the source as floats (FrameSources.EncodeFloat), the twin gives the same floats
        private readonly IFloatFrameSource? floating = floats ? source as IFloatFrameSource : null;

        public bool GivesFloat => floating is not null;

        public void RenderFloat(Span<float> interleaved, int frames, int channels)
        {
            if (floating is null) throw new InvalidOperationException("this twin gives no floats");
            int last = source.Channels - 1;
            for (int f = 0; f < frames; f++, Position++)
            {
                for (int c = 0; c < channels; c++) interleaved[(f * channels) + c] = floating.FloatAt(Position, Math.Min(c, last));
            }
        }

        public string BlockType { get; } = blockType;

        public int Channels => source.Channels;

        public long LengthFrames => source.Length;

        public long Position { get; private set; }

        public bool NoteOn(int pitch, int velocity) => false;

        public void NoteOff(int pitch)
        {
        }

        public void Render(Span<int> interleaved, int frames, int channels)
        {
            int last = source.Channels - 1;
            for (int f = 0; f < frames; f++, Position++)
            {
                for (int c = 0; c < channels; c++)
                {
                    interleaved[(f * channels) + c] = floating is null ? source.At(Position, Math.Min(c, last)) : FloatTake.Round(floating.FloatAt(Position, Math.Min(c, last)));
                }
            }
        }

        public void Restart() => Position = 0;

        // every frame is read from the source at its place: nothing to rebuild
        public bool SkipTo(long frame)
        {
            Position = frame;
            return true;
        }

        public bool HasNoState => true;

        public long[] SaveState() => [];

        public void RestoreState(long[] values)
        {
        }
    }

    /// <summary>
    /// The pattern of a drum-voice block with notes in an ample 3 song: Build writes the pattern as a float take, then adds the notes' double sum to the floats read
    /// back (<see cref="DrumVoiceRenderer"/>), so the twin does the same two steps: the float of the pattern's twin, then the notes. No allocation while it plays.
    /// </summary>
    private sealed class NotedFloatStream(ToneStream pattern, double[] notes) : ISeekableInstrument, IFloatInstrument
    {
        public string BlockType => pattern.BlockType;

        public int Channels => pattern.Channels;

        public long LengthFrames => pattern.LengthFrames;

        public long Position => pattern.Position;

        public bool GivesFloat => true;

        public bool HasNoState => true;

        public void RenderFloat(Span<float> interleaved, int frames, int channels)
        {
            for (int done = 0; done < frames;)
            {
                long at = pattern.Position;
                int n = Math.Min(256, frames - done);
                Span<float> piece = interleaved.Slice(done * channels, n * channels);
                pattern.RenderFloat(piece, n, channels);
                for (int f = 0; f < n; f++)
                {
                    double note = at + f < notes.Length ? notes[at + f] : 0;
                    if (note == 0) continue;
                    for (int c = 0; c < channels; c++) piece[(f * channels) + c] = (float)((((double)piece[(f * channels) + c] * 32768.0) + note) / 32768.0);
                }

                done += n;
            }
        }

        // the 16-bit step a 16-bit reader gets from the float take (FloatTake.Round), a few hundred frames at a time
        public void Render(Span<int> interleaved, int frames, int channels)
        {
            Span<float> piece = stackalloc float[256 * Math.Max(1, channels)];
            for (int done = 0; done < frames;)
            {
                int n = Math.Min(256, frames - done);
                RenderFloat(piece[..(n * channels)], n, channels);
                for (int i = 0; i < n * channels; i++) interleaved[(done * channels) + i] = FloatTake.Round(piece[i]);
                done += n;
            }
        }

        public void Restart() => pattern.Restart();

        public bool SkipTo(long frame) => pattern.SkipTo(frame);

        public bool NoteOn(int pitch, int velocity) => false;

        public void NoteOff(int pitch)
        {
        }

        public long[] SaveState() => [];

        public void RestoreState(long[] values)
        {
        }
    }

    /// <summary>
    /// An instrument that adds hits into its take (bass, piano, drums, sampler; W18, W20, W21): the very hits the renderer adds, each starting at its sample.
    /// At every frame the hits that sound are added in the renderer's order with a clip at every add (the take's saturating sum), then the block's gain.
    /// No allocation while it plays (a loop resets the hits).
    /// </summary>
    private sealed class ToneStream : IRetunableInstrument, IFloatInstrument, Ample.Audio.Live.IPreparedNotes
    {
        // a let-go live note fades out over this many frames (no click)
        private const int Fade = 480;

        // the most live notes at once; one more takes the place of the oldest (voice stealing, W16)
        private const int MaxLive = 32;

        private readonly ToneHit[][] hits;
        private readonly int[][] byStart;
        private readonly int[][] active;
        private readonly int[] activeCount;
        private readonly int[] next;
        private readonly int gain;
        private readonly Func<int, int, ulong, ToneHit[]?>? live;
        private readonly ToneHit[]?[] played = new ToneHit[]?[MaxLive];
        private readonly int[] fading = new int[MaxLive];
        private readonly int[] pitches = new int[MaxLive];

        // the gain of the live notes, for a gain that changes while they sound: a note whose level is its own is added after the gain of the take, at the level it is on
        // its way to (LevelFrames); the others are added before it, as the take's hits are
        private const int LevelFrames = 960;   // 20 ms at 48 kHz
        private readonly int hitGain;
        private readonly int[] madeWith = new int[MaxLive];
        private readonly bool[] ownLevel = new bool[MaxLive];
        private readonly double[] level = new double[MaxLive];
        private readonly double[] levelTo = new double[MaxLive];
        private readonly int[] levelLeft = new int[MaxLive];

        // one queue in the order the keys were pressed and let go (Z69): a key pressed again in the same buffer must not be let go by the release of the press before it
        private readonly System.Collections.Concurrent.ConcurrentQueue<ToneLiveEvent> events = new();
        private readonly LiveBend bend = new();
        private readonly BentStepper[] bentLive;
        private ulong liveCount;
        private long asked;
        // hits of the twin this one took over from that still sound (plan/pulse-live P2), per channel, with the gain of that twin
        private readonly ToneHit[][] carried;
        private readonly int[][] carriedGain;
        private readonly int[] carriedCount;
        private int carriedAll;

        // ample 3: the build writes the sum of the hits as a float take (InstrumentOut.Hits): no clip at the adds, the gain in double; this twin plays the take's hits only
        private readonly bool floats;

        public ToneStream(string blockType, ToneHit[][] hits, int gain, long length, Func<int, int, ulong, ToneHit[]?>? live, bool floats = false, int hitGain = Unity)
        {
            this.floats = floats;
            this.hitGain = hitGain;
            BlockType = blockType;
            this.hits = hits;
            this.gain = gain;
            this.live = live;
            LengthFrames = length;
            byStart = [.. hits.Select(c => Enumerable.Range(0, c.Length).OrderBy(k => c[k].Start).ThenBy(k => k).ToArray())];
            active = [.. hits.Select(c => new int[Math.Max(1, c.Length)])];
            activeCount = new int[hits.Length];
            next = new int[hits.Length];
            bentLive = new BentStepper[MaxLive * Math.Max(1, hits.Length)];
            carried = [.. hits.Select(_ => new ToneHit[MostCarried])];
            carriedGain = [.. hits.Select(_ => new int[MostCarried])];
            carriedCount = new int[hits.Length];
        }

        // plan/pulse-live P2: the hits that sound go on here with the values (and the gain) they started with; the hits of the take that start from the place on, and
        // new live notes, are this twin's. The instruments of hits cannot change a hit that sounds (owner decision 1: the next notes), but the gain is only a level: the
        // live notes glide to the one of this twin
        public bool TakeOver(IStreamingInstrument playing)
        {
            if (floats || playing is not ToneStream old || old.floats) return false;
            if (old.BlockType != BlockType || old.hits.Length != hits.Length || old.LengthFrames != LengthFrames || Position != 0) return false;
            for (int c = 0; c < hits.Length; c++)
            {
                if (old.activeCount[c] + old.carriedCount[c] > carried[c].Length) return false;
            }

            old.TakeLive();
            long at = old.Position;
            Position = at;
            carriedAll = 0;
            for (int c = 0; c < hits.Length; c++)
            {
                int[] order = byStart[c];
                while (next[c] < order.Length && hits[c][order[next[c]]].Start < at) next[c]++;   // they sound on the old twin's hits, which go on here
                int n = 0;
                for (int i = 0; i < old.activeCount[c]; i++)
                {
                    carried[c][n] = old.hits[c][old.active[c][i]];
                    carriedGain[c][n++] = old.gain;
                }

                for (int i = 0; i < old.carriedCount[c]; i++)
                {
                    carried[c][n] = old.carried[c][i];
                    carriedGain[c][n++] = old.carriedGain[c][i];
                }

                carriedCount[c] = n;
                carriedAll += n;
            }

            for (int k = 0; k < MaxLive; k++)
            {
                played[k] = old.played[k];
                fading[k] = old.fading[k];
                pitches[k] = old.pitches[k];
                if (played[k] is not null) TakeLevel(k, old);
            }

            Array.Copy(old.bentLive, bentLive, Math.Min(old.bentLive.Length, bentLive.Length));
            liveCount = old.liveCount;
            asked = Interlocked.Read(ref old.asked);
            return true;
        }

        // the gain of the take as a factor
        private double Post => gain == 0 ? 1 : gain / (double)Unity;

        // the level at which a hit that was made with a gain sounds as one of this twin
        private double LevelOf(int gainOfHit) => Post * hitGain / gainOfHit;

        private void TakeLevel(int k, ToneStream old)
        {
            madeWith[k] = old.madeWith[k];
            double from = old.ownLevel[k] ? old.level[k] : old.Post, to = LevelOf(madeWith[k]);
            bool struck = false;
            foreach (ToneHit h in played[k]!) struck |= h.Steps > 0;
            ownLevel[k] = madeWith[k] != hitGain || (struck && from != to);
            (level[k], levelTo[k], levelLeft[k]) = struck ? (from, to, from == to ? 0 : LevelFrames) : (to, to, 0);
        }

        // the carried hits of one channel at this frame: before the gain those with this twin's gain (as the take adds them), after it those with another
        private int Carried(int c, int sample, bool beforeGain)
        {
            ToneHit[] list = carried[c];
            int[] gains = carriedGain[c];
            for (int i = 0; i < carriedCount[c]; i++)
            {
                if ((gains[i] == gain) != beforeGain || list[i].Steps >= list[i].Total) continue;
                int v = list[i].Step();
                if (!beforeGain && gains[i] != 0) v = (int)((long)v * gains[i] / 32768);
                sample = FixedAudio.Clip(sample + v);
            }

            return sample;
        }

        // after a frame: a carried hit that is done leaves
        private void EndCarried()
        {
            if (carriedAll == 0) return;
            carriedAll = 0;
            for (int c = 0; c < carried.Length; c++)
            {
                ToneHit[] list = carried[c];
                int kept = 0;
                for (int i = 0; i < carriedCount[c]; i++)
                {
                    if (list[i].Steps >= list[i].Total) continue;
                    carriedGain[c][kept] = carriedGain[c][i];
                    list[kept++] = list[i];
                }

                carriedCount[c] = kept;
                carriedAll += kept;
            }
        }

        public string BlockType { get; }

        // a note keeps how far it has played, so every twin gets notes of its own (on the same samples); only the sampler's notes are known to hold nothing else
        public IReadOnlyList<IReadOnlyList<(long Start, short[] Sample, int Gain)>>? PlainHits()
        {
            if (gain != 0 || hits.Any(c => c.Any(h => h is not MixHit { Whole: not null }))) return null;
            return [.. hits.Select(c => c.Select(h => (h.Start, ((MixHit)h).Whole!.Value.Sample, ((MixHit)h).Whole!.Value.Gain)).ToArray())];
        }

        public ToneStream? Again() => hits.All(c => c.All(h => h is SamplerHit))
            ? new(BlockType, [.. hits.Select(c => c.Select(h => (ToneHit)((SamplerHit)h).Copy()).ToArray())], gain, LengthFrames, live, floats, hitGain)
            : null;

        public int Channels => hits.Length;

        public long LengthFrames { get; }

        public long Position { get; private set; }

        /// <inheritdoc/>
        public bool GivesFloat => floats;

        /// <summary>Writes the next frames as the floats of the build's take: the hits added without a clip, then the gain (<see cref="InstrumentOut.Gained"/>).</summary>
        /// <param name="interleaved">The samples.</param>
        /// <param name="frames">How many frames.</param>
        /// <param name="channels">The channels of the buffer.</param>
        public void RenderFloat(Span<float> interleaved, int frames, int channels)
        {
            if (!floats) throw new InvalidOperationException("this twin gives no floats");
            for (int f = 0; f < frames; f++, Position++)
            {
                float first = 0;
                for (int c = 0; c < hits.Length; c++)
                {
                    float sample = InstrumentOut.Gained(TakeWide(c, Position), gain);
                    if (c == 0) first = sample;
                    if (c < channels) interleaved[(f * channels) + c] = sample;
                }

                for (int ch = hits.Length; ch < channels; ch++) interleaved[(f * channels) + ch] = first;   // a mono take on every channel
            }
        }

        // the 16-bit step a 16-bit reader gets from the float take (FloatTake.Round), a few hundred frames at a time
        private void RenderRounded(Span<int> interleaved, int frames, int channels)
        {
            Span<float> piece = stackalloc float[256 * Math.Max(1, channels)];
            for (int done = 0; done < frames;)
            {
                int n = Math.Min(256, frames - done);
                RenderFloat(piece[..(n * channels)], n, channels);
                for (int i = 0; i < n * channels; i++) interleaved[(done * channels) + i] = FloatTake.Round(piece[i]);
                done += n;
            }
        }

        public bool NoteOn(int pitch, int velocity)
        {
            if (PrepareLive(pitch, velocity) is not { } made) return false;
            StartLive(made);
            return true;
        }

        public object? PrepareLive(int pitch, int velocity)
        {
            if (live is null || floats) return null;
            ulong count = (ulong)Interlocked.Increment(ref asked);
            int note = Math.Clamp(pitch, 0, 127);
            return live(note, Math.Clamp(velocity, 1, 127), count) is { Length: > 0 } made ? new ToneLiveEvent(made, note, hitGain) : null;   // not on the audio thread
        }

        public void StartLive(object made) => events.Enqueue((ToneLiveEvent)made);

        public void NoteOff(int pitch) => events.Enqueue(ToneOffs[Math.Clamp(pitch, 0, 127)]);

        public void Bend(double semitones) => bend.Set(semitones);

        public void Render(Span<int> interleaved, int frames, int channels)
        {
            if (floats)
            {
                RenderRounded(interleaved, frames, channels);
                return;
            }

            TakeLive();
            bend.Begin(frames, 48000);   // the smoothing only needs the rate roughly
            if (BlockMix && !bend.Active && carriedAll == 0 && Array.TrueForAll(played, p => p is null))
            {
                RenderBlocks(interleaved, frames, channels);
                return;
            }

            for (int f = 0; f < frames; f++, Position++)
            {
                int first = 0;
                for (int c = 0; c < hits.Length; c++)
                {
                    double levelled = 0;
                    int sample = Take(c, Position);
                    if (carriedAll > 0) sample = Carried(c, sample, beforeGain: true);
                    for (int k = 0; k < MaxLive; k++)
                    {
                        if (played[k] is not { } note) continue;
                        ToneHit hit = note[Math.Min(c, note.Length - 1)];
                        if (hit.Steps >= hit.Total) continue;
                        int place = (k * hits.Length) + c;
                        int v;
                        if (bend.Active)
                        {
                            v = bentLive[place].Next(bend.Ratio(f), StepTone, hit);   // the wheel: the live hit steps faster or slower
                        }
                        else
                        {
                            v = hit.Step();
                            bentLive[place].Plain(v);
                        }

                        if (fading[k] > 0) v = (int)((long)v * fading[k] / Fade);
                        if (ownLevel[k]) levelled += v * level[k];
                        else sample = FixedAudio.Clip(sample + v);
                    }

                    if (gain != 0) sample = FixedAudio.Clip((long)sample * gain / 32768);
                    if (levelled != 0) sample = FixedAudio.Clip(sample + (long)Math.Round(levelled));
                    if (carriedAll > 0) sample = Carried(c, sample, beforeGain: false);
                    if (c == 0) first = sample;
                    if (c < channels) interleaved[(f * channels) + c] = sample;
                }

                for (int ch = hits.Length; ch < channels; ch++) interleaved[(f * channels) + ch] = first;   // a mono take on every channel
                EndLive();
                EndCarried();
            }
        }

        // the take with no live note and no wheel: a stretch at a time, hit by hit in the renderer's order, so every frame gets the same adds and clips as frame by frame
        private void RenderBlocks(Span<int> interleaved, int frames, int channels)
        {
            Span<int> sum = stackalloc int[512];
            for (int done = 0; done < frames;)
            {
                int n = Math.Min(sum.Length, frames - done);
                for (int c = 0; c < hits.Length; c++)
                {
                    Span<int> mix = sum[..n];
                    TakeBlock(c, Position, mix);
                    for (int f = 0; f < n; f++)
                    {
                        int sample = gain != 0 ? FixedAudio.Clip((long)mix[f] * gain / 32768) : mix[f];
                        int at = (done + f) * channels;
                        if (c < channels) interleaved[at + c] = sample;
                        if (c == 0)
                        {
                            for (int ch = hits.Length; ch < channels; ch++) interleaved[at + ch] = sample;   // a mono take on every channel
                        }
                    }
                }

                Position += n;
                done += n;
            }
        }

        private void TakeBlock(int c, long at, Span<int> mix)
        {
            mix.Clear();
            ToneHit[] all = hits[c];
            int[] order = byStart[c], on = active[c];
            while (next[c] < order.Length && all[order[next[c]]].Start < at + mix.Length)
            {
                int k = order[next[c]++];
                ToneHit v = all[k];
                if (v.Start + v.Total <= at) continue;
                while (v.Start + v.Steps < at && v.Steps < v.Total) v.Step();
                if (v.Steps >= v.Total) continue;
                int place = activeCount[c]++;
                while (place > 0 && on[place - 1] > k)
                {
                    on[place] = on[place - 1];
                    place--;
                }

                on[place] = k;
            }

            int kept = 0;
            for (int i = 0; i < activeCount[c]; i++)
            {
                ToneHit v = all[on[i]];
                int from = (int)Math.Max(0, v.Start + v.Steps - at);   // a hit that starts inside the stretch
                int count = Math.Min(mix.Length - from, v.Total - v.Steps);
                if (count > 0) v.AddTo(mix.Slice(from, count));
                if (v.Steps < v.Total) on[kept++] = on[i];
            }

            activeCount[c] = kept;
        }

        // the take's sum at a frame on one channel without the clip of the 16-bit take (ample 3)
        private double TakeWide(int c, long at)
        {
            Activate(c, at);
            ToneHit[] all = hits[c];
            int[] on = active[c];
            double sum = 0;
            int kept = 0;
            for (int i = 0; i < activeCount[c]; i++)
            {
                ToneHit v = all[on[i]];
                sum += v.StepWide();
                if (v.Steps < v.Total) on[kept++] = on[i];
            }

            activeCount[c] = kept;
            return sum;
        }

        // the take's sum at a frame on one channel: the hits that start now join the ones that sound, kept in the renderer's order
        private int Take(int c, long at)
        {
            Activate(c, at);
            ToneHit[] all = hits[c];
            int[] on = active[c];
            int sample = 0;
            int kept = 0;
            for (int i = 0; i < activeCount[c]; i++)
            {
                ToneHit v = all[on[i]];
                sample = FixedAudio.Clip(sample + v.Step());
                if (v.Steps < v.Total) on[kept++] = on[i];   // a hit that is done leaves; the others keep their order
            }

            activeCount[c] = kept;
            return sample;
        }

        // the hits that start now join the ones that sound
        private void Activate(int c, long at)
        {
            ToneHit[] all = hits[c];
            int[] order = byStart[c], on = active[c];
            while (next[c] < order.Length && all[order[next[c]]].Start <= at)
            {
                int k = order[next[c]++];
                ToneHit v = all[k];
                if (v.Start + v.Total <= at) continue;   // ended before now: nothing to step (a jump into the take, phase 3)
                while (v.Start + v.Steps < at && v.Steps < v.Total) v.Step();   // a hit that began before the take: silent steps up to now
                if (v.Steps >= v.Total) continue;
                int place = activeCount[c]++;
                while (place > 0 && on[place - 1] > k)
                {
                    on[place] = on[place - 1];
                    place--;
                }

                on[place] = k;
            }
        }

        // after a frame: a let-go note fades, a note that is done leaves its place
        private void EndLive()
        {
            for (int k = 0; k < MaxLive; k++)
            {
                if (played[k] is not { } note) continue;
                bool done = true;
                foreach (ToneHit h in note) done &= h.Steps >= h.Total;
                if (fading[k] > 0 && --fading[k] == 0) done = true;
                if (levelLeft[k] > 0)
                {
                    level[k] += (levelTo[k] - level[k]) / levelLeft[k];
                    if (--levelLeft[k] == 0) (level[k], ownLevel[k]) = (levelTo[k], madeWith[k] != hitGain);
                }

                if (done) played[k] = null;
            }
        }

        // the live notes asked for since the last buffer: new ones take a free place or the oldest one's, a let-go note starts to fade
        private void TakeLive()
        {
            while (events.TryDequeue(out ToneLiveEvent? e))
            {
                if (e.Hits is { } hits)
                {
                    int slot = FreeSlot();
                    if (slot < 0) slot = (int)(liveCount % MaxLive);   // the oldest place goes
                    played[slot] = hits;
                    for (int c = 0; c < this.hits.Length; c++) bentLive[(slot * this.hits.Length) + c].Reset(0);
                    pitches[slot] = e.Pitch;
                    fading[slot] = 0;
                    (madeWith[slot], ownLevel[slot], levelLeft[slot]) = (e.Gain, e.Gain != hitGain, 0);
                    level[slot] = levelTo[slot] = LevelOf(e.Gain);
                    liveCount++;
                    continue;
                }

                for (int k = 0; k < MaxLive; k++)
                {
                    if (played[k] is not null && pitches[k] == e.Pitch && fading[k] == 0) fading[k] = Fade;
                }
            }
        }

        // the first free place for a live note (a loop, not a lambda: no allocation on the audio thread)
        private int FreeSlot()
        {
            for (int k = 0; k < MaxLive; k++)
            {
                if (played[k] is null) return k;
            }

            return -1;
        }

        public void Restart()
        {
            Position = 0;
            Array.Clear(next);
            Array.Clear(activeCount);
            Array.Clear(carriedCount);   // the hits of the twin taken over from belong to its lap
            carriedAll = 0;
            foreach (ToneHit[] channel in hits)
            {
                foreach (ToneHit v in channel) v.Reset();
            }
        }

        // every hit steps on its own and the sum is made again at every frame: the hits come back from their age, exactly
        public bool SkipTo(long frame)
        {
            Restart();
            Position = frame;
            return true;
        }

        public long LongestHitFrames => hits.SelectMany(c => c).Select(h => (long)h.Total).DefaultIfEmpty(0).Max();

        public bool HasNoState => true;

        public long[] SaveState() => [];

        public void RestoreState(long[] values)
        {
        }
    }
}
