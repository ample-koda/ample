namespace Ample.Serendipity.Playback;

/// <summary>How a block can take part in playback (plan/pulse/README.md 4): one of several strategies, each with its own accuracy, latency and needs.</summary>
public enum StrategyKind
{
    /// <summary>The offline render of Build (every block has it).</summary>
    OfflineRender,

    /// <summary>Streaming, buffer by buffer, with state; no lookahead.</summary>
    Streaming,

    /// <summary>Streaming with a lookahead (a latency).</summary>
    StreamingWithLookahead,

    /// <summary>Data only: notes, control or structure, compiled without audio.</summary>
    CompiledData,

    /// <summary>Random access to audio that exists (a file, a take).</summary>
    IndexedRead,

    /// <summary>The block's cached take plays (the newest compatible one).</summary>
    CachedTake,

    /// <summary>A cached analysis of the whole signal (a peak, a loudness) stands in for the future.</summary>
    CachedAnalysis,

    /// <summary>A real-time approximation of the algorithm.</summary>
    Approximation,
}

/// <summary>How close a strategy is to Build.</summary>
public enum StrategyAccuracy
{
    /// <summary>The same samples as Build (same input, same rate).</summary>
    Exact,

    /// <summary>Within a measured small residual of Build.</summary>
    NearExact,

    /// <summary>Audibly close but not the same: always disclosed.</summary>
    Approximate,
}

/// <summary>One way a block can play.</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Accuracy">How close to Build.</param>
/// <param name="LatencyMs">The latency it adds (0 for none).</param>
/// <param name="Built">Whether it exists in the native Studio now (false: planned in plan/pulse).</param>
/// <param name="Note">A line for a person.</param>
public sealed record PlaybackStrategy(StrategyKind Kind, StrategyAccuracy Accuracy, int LatencyMs, bool Built, string Note);

/// <summary>A block template's place in the compatibility matrix and its strategies.</summary>
/// <param name="Type">The template id.</param>
/// <param name="Class">The class of plan/pulse/README.md 4 (1 supported ... 8 needs investigation).</param>
/// <param name="Strategies">From the most accurate live strategy to the fallback; the offline render is always last.</param>
public sealed record BlockCapability(string Type, int Class, IReadOnlyList<PlaybackStrategy> Strategies)
{
    /// <summary>Gets whether Fuse can run the block live now (a built streaming strategy; the parameters still decide, see Ample.Audio.Streaming).</summary>
    public bool LiveInFuse => Strategies.Any(s => s.Built && s.Kind is StrategyKind.Streaming or StrategyKind.CompiledData);
}

/// <summary>
/// The capability of every block template (plan/native-studio-fuse.md 5, plan/pulse W3): data, not a flag. Not static truth about the future: the strategies marked
/// not built are the plan; a test keeps every template of spec/templates in this table.
/// </summary>
public static class PlaybackCapabilities
{
    private static readonly PlaybackStrategy Offline = new(StrategyKind.OfflineRender, StrategyAccuracy.Exact, 0, true, "Build renders it.");
    private static readonly PlaybackStrategy Take = new(StrategyKind.CachedTake, StrategyAccuracy.Exact, 0, true, "Its last take plays; a change is heard after its build.");

    private static readonly Dictionary<string, BlockCapability> Table = Build();

    /// <summary>Gets the template ids in the table.</summary>
    public static IReadOnlyCollection<string> Types => Table.Keys;

    /// <summary>The capability of a template; an unknown one (a plugin, a new template) plays from its take.</summary>
    /// <param name="type">The template id.</param>
    /// <returns>The capability.</returns>
    public static BlockCapability For(string type) => Table.TryGetValue(type ?? string.Empty, out BlockCapability? c) ? c : new BlockCapability(type ?? string.Empty, 8, [Take, Offline]);

    private static Dictionary<string, BlockCapability> Build()
    {
        Dictionary<string, BlockCapability> t = new(StringComparer.Ordinal);
        void Add(int cls, string ids, params PlaybackStrategy[] live)
        {
            foreach (string id in ids.Split(' ', StringSplitOptions.RemoveEmptyEntries)) t[id] = new BlockCapability(id, cls, [.. live, Take, Offline]);
        }

        PlaybackStrategy Stream(bool built, string note, StrategyAccuracy a = StrategyAccuracy.Exact) => new(StrategyKind.Streaming, a, 0, built, note);
        Add(1, "volume eq peq delay", Stream(true, "Exact streaming twin (Ample.Audio.Streaming); a value the engine reads once and that is automated plays from the take."));
        Add(1, "pan width", Stream(true, "Exact twin: the gain laws of the engine (the mono or the balance table), buffer by buffer."));
        Add(1, "mixer bus send", Stream(true, "A live sum of live branches with the engine's gains, pans, mutes and solos (FuseInputs); placed inputs wait for their bar."));
        Add(
            1,
            "filter tremolo mda-leslie mda-loudness mda-subsynth chorus flanger phaser bitcrusher distortion",
            Stream(true, "Exact twin: the integer recurrences with their state, the LFO from the song sample; the distortion saturation and bitcrusher lo-fi models (Airwindows) run their own twin."));
        Add(1, "compressor gate deesser duck", Stream(true, "Exact twin: envelope followers with state; a key is its own branch, delayed by the look-ahead before it."));
        Add(3, "limiter", new PlaybackStrategy(StrategyKind.StreamingWithLookahead, StrategyAccuracy.Exact, 5, true, "Exact twin; its lookahead is its latency (5 ms default, 1 to 20 ms)."));
        Add(3, "master", new PlaybackStrategy(
            StrategyKind.StreamingWithLookahead, StrategyAccuracy.Exact, 5, true, "Exact twin of the master's limiter (5 ms look-ahead); a slice of the song plays from its take."));
        Add(4, "reverb", Stream(true, "Exact twin: the comb network with its state; a 2.0 Freeverb room (model freeverb) in floats, or in doubles with "
            + "flavour stk, and a kcybercity room in doubles, knobs live; a 2.0 AlienSpaceship room (model alien-spaceship) in doubles, knobs live; a 2.0 nectar room plays from its take."));
        Add(4, "convolution", new PlaybackStrategy(
            StrategyKind.StreamingWithLookahead, StrategyAccuracy.Exact, 3, true, "Exact twin with the engine's FFT blocks, one block of look-ahead; a long IR plays from its take."));
        Add(2, "synth bass piano guitar sampler drums", Stream(
            true,
            "Voices from compiled notes, exact, with a curve on the gain and the cuts of a choke group; a missing kit plays from its take. "
            + "A knob while it plays (P2): the next notes; the synth also glides gain and cutoff into the sounding notes."));
        Add(2, "drum-voice", Stream(true, "Voices from compiled notes, exact."));
        Add(2, "sequencer", Stream(true, FuseCapabilities.SequencerNote));
        Add(2, "tracker", Stream(true, FuseCapabilities.TrackerNote));
        Add(2, "modal", Stream(true, "Elements stepped a module block at a time from compiled notes, machine-exact as Build; an audio input plays its take."));
        Add(2, "macro", Stream(true, "The Plaits voices of the sequence and the build's resampler, exact; an audio or CV input or a user data file plays its take."));
        Add(2, "mda-piano", Stream(true, "The mda Piano stepped a frame at a time from compiled notes, exact as Build; a knob reaches the next notes."));
        Add(6, "gm midi-render midi", Stream(
            true,
            "SoundFont voices, exact (SF3: machine-exact); the level of level auto is learned once from the take. "
            + "A knob while it plays (P2): a new twin fades in over 10 ms, the level kept."));
        Add(2, "delay-llama", Stream(true, "The streaming FOF voice of the sequence, exact."));
        Add(2, "physical", Stream(true, "The player of the take (PhysicalPlayer), sample for sample; a jump restores its walked state."));
        Add(2, "mda-dx10", Stream(true, "The engine of the build plays the notes of the sequence, exact; a saved state starts it inside the take; live notes."));
        Add(2, "opl", Stream(true, "The FM chip of the build plays the notes of the sequence, exact; a saved state starts it inside the take; live notes."));
        Add(2, "mda-epiano", Stream(true, "The engine of the build plays the notes of the sequence, exact; a saved state starts it inside the take; live notes."));
        Add(1, "midi-clip transpose chord quantize midi-humanize arpeggiator strum marbles fire curve map",
            new PlaybackStrategy(StrategyKind.CompiledData, StrategyAccuracy.Exact, 0, true, "Notes and curves are compiled, never rendered."));
        Add(3, "follow", new PlaybackStrategy(StrategyKind.StreamingWithLookahead, StrategyAccuracy.NearExact, 10, false, "An envelope over its window."));
        Add(2, "import-audio ambience click silence", Stream(true, "Build's own frame function, frame by frame; an import-audio body or loop region plays its take."));
        Add(2, "cut shift fade crossfade splitter region-merge", Stream(true, "Exact twin; a cut loop, a shift of more than 4 s earlier or 2 s later, a region plays from its take."));
        Add(2, "join", new PlaybackStrategy(StrategyKind.IndexedRead, StrategyAccuracy.Exact, 0, false, "An indexed read of the takes before it."));
        Add(3, "scratch", new PlaybackStrategy(StrategyKind.StreamingWithLookahead, StrategyAccuracy.Exact, 0, true, "Exact twin with a look-ahead of its depth."));
        Add(7, "reverse rewind chop trim", new PlaybackStrategy(StrategyKind.IndexedRead, StrategyAccuracy.Exact, 0, false, "Needs the future of its input: only over a take or a file."));
        Add(4, "pitch", new PlaybackStrategy(StrategyKind.Approximation, StrategyAccuracy.Approximate, 50, true, "0 semitones exact; another shift as an approximation, disclosed."));
        Add(4, "stretch", Stream(true, "Exact at speed 100; another speed plays from its take (an approximation in the segment modes)."));
        Add(4, "granular autotune", new PlaybackStrategy(StrategyKind.Approximation, StrategyAccuracy.Approximate, 50, false, "A windowed real-time algorithm; disclosed."));
        Add(4, "vocoder", Stream(true, "Exact twin with the modulator as a second input and the scales measured on the takes of its inputs."));
        Add(4, "talkbox", Stream(false, "The voice level measured on the modulator's take, the modulator as a second input (plan/pulse-live P5)."));
        Add(4, "tape", Stream(true, "Exact twin: the engine's own ToTape9 and TapeDust cores with their state; a knob retunes them and keeps the flutter and the grain."));
        Add(4, "galactic", Stream(true, "Exact twin: the engine's own core (twelve delay lines, the pre-delay, the drift) with its state; a knob retunes it and keeps the tail."));
        Add(2, "ringmod", Stream(true, "Exact twin: the phase of the tone is kept at places through the song, so a jump goes on as the build; with follow notes it follows them live."));
        Add(4, "basskit", Stream(true, "The engine's own BassKit core (22-stage low-pass, head bump, sub-octave) one frame at a time with its state, exact."));
        Add(4, "orbitkick", Stream(true, "The engine's own OrbitKick core (a kick that falls from each loud peak) one frame at a time with its state, exact."));
        Add(5, "denoise", Stream(true, "Exact with the noise floor measured on its input's take, 2047 frames of look-ahead."));
        Add(5, "normalize", Stream(true, "Exact with one gain measured on its input's take; a live change below it keeps that gain."));
        Add(1, "meter", Stream(true, "Passes its input on, exact."));
        Add(7, "scorer", new PlaybackStrategy(StrategyKind.CachedAnalysis, StrategyAccuracy.Approximate, 0, false, "The whole signal is needed: a cached analysis."));
        Add(5, "speech choir ai-voice voice-clone ace-music miauw plugin-instrument plugin-effect", []);
        Add(5, "import-amplet", []);   // another song built offline: its baked take plays
        Add(1, "variants group mood-scene lyrics", new PlaybackStrategy(StrategyKind.CompiledData, StrategyAccuracy.Exact, 0, true, "Structure or data only."));
        return t;
    }
}
