namespace Ample.Stairway.Playback;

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
        Add(1, "filter tremolo chorus flanger phaser bitcrusher distortion", Stream(true, "Exact twin: the integer recurrences with their state, the LFO from the song sample."));
        Add(1, "compressor gate deesser duck", Stream(true, "Exact twin: envelope followers with state; a key is its own branch, delayed by the look-ahead before it."));
        Add(3, "limiter", new PlaybackStrategy(StrategyKind.StreamingWithLookahead, StrategyAccuracy.Exact, 5, true, "Exact twin; its lookahead is its latency (5 ms default, 1 to 20 ms)."));
        Add(3, "master", new PlaybackStrategy(
            StrategyKind.StreamingWithLookahead, StrategyAccuracy.Exact, 5, true, "Exact twin of the master's limiter (5 ms look-ahead); a slice of the song plays from its take."));
        Add(4, "reverb convolution", new PlaybackStrategy(StrategyKind.Streaming, StrategyAccuracy.Exact, 3, false, "Comb network or partitioned convolution (one partition of latency)."));
        Add(2, "synth bass piano guitar sampler drums sequencer", Stream(false, "Voices from compiled notes; samples preloaded."));
        Add(6, "gm midi-render midi", Stream(false, "SoundFont voices; needs a streaming SF2 player and preloading."));
        Add(2, "delay-llama", Stream(false, "The streaming FOF voice (S3, the twin of web/lib/llama-stream.mjs).", StrategyAccuracy.NearExact));
        Add(1, "midi-clip transpose chord quantize midi-humanize arpeggiator strum fire curve map",
            new PlaybackStrategy(StrategyKind.CompiledData, StrategyAccuracy.Exact, 0, true, "Notes and curves are compiled, never rendered."));
        Add(3, "follow", new PlaybackStrategy(StrategyKind.StreamingWithLookahead, StrategyAccuracy.NearExact, 10, false, "An envelope over its window."));
        Add(2, "import-audio ambience click silence", new PlaybackStrategy(StrategyKind.IndexedRead, StrategyAccuracy.Exact, 0, false, "Random access to the file."));
        Add(2, "cut shift fade join crossfade splitter region-merge", new PlaybackStrategy(StrategyKind.IndexedRead, StrategyAccuracy.Exact, 0, false, "An indexed read of the take before it."));
        Add(7, "reverse rewind scratch chop trim", new PlaybackStrategy(StrategyKind.IndexedRead, StrategyAccuracy.Exact, 0, false, "Needs the future of its input: only over a take or a file."));
        Add(4, "pitch stretch granular autotune vocoder", new PlaybackStrategy(StrategyKind.Approximation, StrategyAccuracy.Approximate, 50, false, "A windowed real-time algorithm; disclosed."));
        Add(5, "denoise", new PlaybackStrategy(StrategyKind.CachedAnalysis, StrategyAccuracy.NearExact, 20, false, "A spectral gate with the learned noise profile."));
        Add(7, "normalize meter scorer", new PlaybackStrategy(StrategyKind.CachedAnalysis, StrategyAccuracy.Approximate, 0, false, "The whole signal is needed: a cached peak or a rolling estimate."));
        Add(5, "speech choir ai-voice voice-clone ace-music", []);
        Add(1, "variants group mood-scene lyrics", new PlaybackStrategy(StrategyKind.CompiledData, StrategyAccuracy.Exact, 0, true, "Structure or data only."));
        return t;
    }
}
