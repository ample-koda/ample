using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>The bars a block plays in a song with later tempos or meters, as the song counts them.</summary>
/// <param name="Clock">The clock of the song from the bar where the block starts: bar 1 is that bar and frame 0 its first frame.</param>
/// <param name="Bars">How many bars the block has.</param>
/// <param name="Active">The bars in which the block sounds, from 1.</param>
/// <param name="Inputs">The inputs as they came in, with notes in bars and beats.</param>
/// <param name="AsOneBar">Whether the request that holds this span shows it as one long bar (<see cref="RenderClock.Prepare"/>).</param>
public sealed record SongSpan(SongClock Clock, int Bars, IReadOnlySet<int> Active, IReadOnlyDictionary<string, byte[]> Inputs, bool AsOneBar = false)
{
    /// <summary>Gets the frames of all the bars.</summary>
    public long Frames => Clock.Frames(1, Bars);
}

/// <summary>
/// How a block plays in a song with later tempos or meters. Its bars have no one length, so a renderer that asks for it (<see cref="RenderRequest.SamplesPerBar"/>) is
/// refused with AMP5820 instead of playing out of time. Two groups of blocks need no such number:
/// <list type="bullet">
/// <item>Blocks that make or change sound see the whole block as <b>one bar</b>: its length is the length of all the bars together, the notes stand in it at the frames
/// of the clock (<see cref="ClockNotes"/>) and the curves are written in seconds (<see cref="ClockText"/>). What a renderer counts from a bar line itself (the steps of a drum
/// pattern, a synced phase) it asks <see cref="RenderRequest.Span"/>.</item>
/// <item>Blocks that make or change notes keep the bars and ask <see cref="RenderRequest.BeatsOf"/> how long each is.</item>
/// </list>
/// A block on neither list is refused: a new block type is read through once before it is put on one (tools/check-song-clock.mjs). A song with one tempo and one meter
/// never comes here, so its requests are what they always were.
/// </summary>
public static class RenderClock
{
    /// <summary>Gets the blocks that make or change notes: they work in bars and beats.</summary>
    public static IReadOnlySet<string> NoteTypes { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "arpeggiator", "chord", "fire", "marbles", "midi-clip", "midi-humanize", "quantize", "strum", "transpose",
    };

    /// <summary>Gets the blocks that see their bars as one.</summary>
    public static IReadOnlySet<string> SoundTypes { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "ace-music", "ai-voice", "ambience", "autotune", "bass", "basskit", "bitcrusher", "bus", "choir", "chop", "chorus", "click", "compressor", "convolution",
        "crossfade", "curve", "cut", "deesser", "delay", "delay-llama", "denoise", "distortion", "drum-voice", "drums", "duck", "eq", "fade", "filter", "flanger", "follow",
        "galactic", "gate", "gm", "granular", "group", "guitar", "import-amplet", "import-audio", "join", "limiter", "lyrics", "macro", "map", "master", "mda-dx10",
        "mda-epiano", "mda-leslie", "mda-loudness", "mda-piano", "mda-subsynth", "meter", "miauw", "midi", "midi-render", "mixer", "modal", "mood-scene", "normalize", "opl",
        "orbitkick", "pan", "peq", "phaser", "physical", "piano", "pitch", "plugin-effect", "plugin-instrument", "region-merge", "reverb", "reverse", "rewind", "ringmod",
        "sampler", "scorer", "scratch", "send", "sequencer", "shift", "silence", "speech", "splitter", "stretch", "synth", "talkbox", "tape", "tracker", "tremolo", "trim",
        "variants", "vocoder", "voice-clone", "volume", "width",
    };

    /// <summary>Gets the instruments and sources whose live twin makes its plan from the request Build renders, so it follows the clock of the song as the take does.</summary>
    public static IReadOnlySet<string> Instruments { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "ambience", "bass", "click", "delay-llama", "drum-voice", "drums", "gm", "guitar", "import-audio", "macro", "mda-dx10", "mda-epiano", "mda-piano", "miauw", "midi",
        "midi-render", "modal", "opl", "physical", "piano", "sampler", "sequencer", "silence", "synth", "tracker",
    };

    // the effects and sums whose twin gives the build's sound on the clock: they count nothing in bars, or they ask the clock (StreamingEffects.OnClock); what cuts, moves or
    // joins bars (cut, trim, shift, reverse, rewind, scratch, chop, stretch, join) and what the build works out over its whole input plays its take
    private static readonly HashSet<string> LiveEffects = new(StringComparer.Ordinal)
    {
        "basskit", "bitcrusher", "bus", "chorus", "compressor", "deesser", "delay", "distortion", "duck", "eq", "fade", "filter", "flanger", "galactic", "gate", "limiter", "master",
        "mda-leslie", "mda-loudness", "mda-subsynth", "meter", "mixer", "orbitkick", "pan", "peq", "phaser", "reverb", "ringmod", "send", "splitter", "tape", "tremolo", "volume", "width",
    };

    // the effects with a note value whose twin counts it in quarter notes on the clock, when they have no sections
    private static readonly HashSet<string> Synced = new(StringComparer.Ordinal) { "delay", "duck", "fade", "filter", "tremolo" };

    /// <summary>
    /// Whether a block can run live in a song with later tempos or meters: an instrument whose plan is Build's (<see cref="Instruments"/>), or an effect that counts nothing in
    /// bars or beats but what its twin reads on the clock of the song. Every other block plays what the build made of it, which follows the clock.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <returns>True when its live twin is the build's sound there too.</returns>
    public static bool PlaysLive(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (Instruments.Contains(block.Type)) return block.ControlRefs.Count == 0;
        return LiveEffects.Contains(block.Type) && block.ControlRefs.Count == 0
            && ((block.Sections.Count == 0 && Synced.Contains(block.Type)) || !block.Parameters.Any(p => Counts(p.Name, p.Value)))
            && !block.Sections.SelectMany(s => s.All().Prepend(s)).Any(s => s.Parameters.Any(o => Counts(o.Name, o.Value)));
    }

    // a value that is, or may be, a number of bars, beats or steps: a rate that is on the beat, a note value
    private static bool Counts(string name, string value)
    {
        string v = value.Trim().Trim('"');
        if (name is "sync" || name.Contains("lfo", StringComparison.Ordinal)) return v is not ("off" or "0" or "");
        if (name == "follow") return v is not "off";
        return !v.Contains('(', StringComparison.Ordinal)
            && (v.Contains('/', StringComparison.Ordinal) || v.Contains("bar", StringComparison.Ordinal) || v.Contains("beat", StringComparison.Ordinal)
                || v.Contains("step", StringComparison.Ordinal));
    }

    /// <summary>
    /// An instrument of a song with later tempos or meters as its live twin reads it: the block, its notes and its timing in the form of <see cref="Prepare"/>, which is what
    /// Build renders, so the plan of the twin is the plan of the take.
    /// </summary>
    /// <param name="block">The block as the song has it.</param>
    /// <param name="template">Its template.</param>
    /// <param name="notes">The notes it gets, or null.</param>
    /// <param name="chokes">The notes that cut it, by input name, or null.</param>
    /// <param name="timing">The timing with the clock of the block (<see cref="Streaming.StreamTiming.Song"/>).</param>
    /// <param name="bars">The bars of the block.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The block as one bar, or null when it plays its take: a type whose twin is not made from Build's request, or a device at another rate than the song.</returns>
    internal static (BlockNode Block, byte[]? Notes, IReadOnlyDictionary<string, byte[]>? Chokes, Streaming.StreamTiming Timing)? Live(
        BlockNode block, TemplateSpec template, byte[]? notes, IReadOnlyDictionary<string, byte[]>? chokes, Streaming.StreamTiming timing, int bars, string projectRoot)
    {
        if (timing.Song is not { } clock || timing.DeviceRate != timing.SongRate || !Instruments.Contains(block.Type)) return null;
        Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal);
        if (notes is not null) inputs["notes"] = notes;
        foreach ((string name, byte[] cut) in chokes ?? new Dictionary<string, byte[]>()) inputs[name] = cut;
        int count = Math.Max(1, bars);
        SongSpan span = new(clock, count, PlayedBars(block, 1, count), inputs);
        BlockNode read = ClockText.Rewrite(UnitValues.Normalize(FromBarOne(block), template.Sections), template, clock);
        RenderRequest whole = Prepare(new RenderRequest(read, template, clock.Rate, 0, 1, count, span.Active, inputs, 0, projectRoot) { Span = span, BeatsPerBar = 0 });
        return (whole.Block, whole.Inputs.GetValueOrDefault("notes"), chokes?.Keys.ToDictionary(n => n, n => whole.Inputs[n], StringComparer.Ordinal), timing with
        {
            FirstBar = 1,
            Song = null,
            SamplesPerBar = whole.SamplesPerBar,
            BeatsPerBar = whole.BeatsPerBar,
            TempoMilli = 0,
            Span = whole.Span,
        });
    }

    /// <summary>The bars a block sounds in, as Build gives them to its renderer: those of its parts, seen from the first one; every bar of a block that is not placed.</summary>
    /// <param name="block">The block.</param>
    /// <param name="first">The bar its take starts at.</param>
    /// <param name="count">The bars of the take of a block without parts.</param>
    /// <returns>The bars.</returns>
    internal static HashSet<int> PlayedBars(BlockNode block, int first, int count)
    {
        if (block.Parts.Count == 0) return [.. Enumerable.Range(first, count)];
        int origin = block.Parts.Min(p => p.At);
        return [.. block.Parts.SelectMany(p => Enumerable.Range(first + p.At - origin, p.Length))];
    }

    /// <summary>The block with its first part at bar 1, as Build renders it (<c>BlockTiming.Local</c>); the take is placed in the song afterwards.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The same block when it starts there.</returns>
    internal static BlockNode FromBarOne(BlockNode block)
    {
        int offset = block.Parts.Count == 0 ? 0 : block.Parts.Min(p => p.At) - 1;
        if (offset == 0) return block;
        BlockNode copy = block.CopyHeader();
        copy.Parts.AddRange(block.Parts.Select(p => p with { At = p.At - offset }));
        copy.Flags.AddRange(block.Flags);
        copy.Froms.AddRange(block.Froms);
        copy.ControlRefs.AddRange(block.ControlRefs);
        copy.Parameters.AddRange(block.Parameters);
        return copy;
    }

    /// <summary>The request in the form its block reads.</summary>
    /// <param name="request">The request with its <see cref="RenderRequest.Span"/>, or one of a song with one tempo and one meter.</param>
    /// <returns>The same request when there is nothing to do.</returns>
    /// <exception cref="AmpleException">AMP5820 when the block follows no tempo map, AMP5531 when the block is too long.</exception>
    public static RenderRequest Prepare(RenderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Span is not { AsOneBar: false } span || NoteTypes.Contains(request.Block.Type)) return request;
        if (!SoundTypes.Contains(request.Block.Type)) throw Refused(request.Block);
        int frames = FramesOf(span);
        int beats = BeatsOf(span);
        Dictionary<string, byte[]> inputs = new(request.Inputs, StringComparer.Ordinal);
        foreach (string name in request.Template.Inputs.Where(p => p.Type == "midi").Select(p => p.Name))
        {
            if (inputs.TryGetValue(name, out byte[]? notes) && notes.Length > 0 && notes[0] == '{') inputs[name] = ClockNotes.Rewrite(notes, span, frames, beats);
        }

        return request with
        {
            Block = ClockText.Rewrite(request.Block, request.Template, span.Clock),
            SamplesPerBar = frames,
            FirstBar = 1,
            BarCount = 1,
            ActiveBars = new HashSet<int> { 1 },
            BeatsPerBar = beats,
            ExactSamplesPerBar = frames,
            Inputs = inputs,
            Span = span with { AsOneBar = true, Inputs = request.Inputs },
        };
    }

    /// <summary>The frames of a span as one bar.</summary>
    /// <param name="span">The span.</param>
    /// <returns>The frames.</returns>
    public static int FramesOf(SongSpan span)
    {
        ArgumentNullException.ThrowIfNull(span);
        long frames = span.Frames;
        RenderLimits.Check(frames > int.MaxValue ? int.MaxValue : (int)frames, 1);
        return (int)frames;
    }

    /// <summary>The beats a span has as one bar: a whole number, so that one beat is as good as a quarter note at the tempo the block starts in.</summary>
    /// <param name="span">The span.</param>
    /// <returns>At least 1.</returns>
    public static int BeatsOf(SongSpan span)
    {
        ArgumentNullException.ThrowIfNull(span);
        return Math.Max(1, (int)Math.Round(span.Frames / span.Clock.FramesPerQuarterAt(0)));
    }

    /// <summary>LFOs that count a synced rate on the clock of the song (<see cref="LfoSpec.Clock"/>).</summary>
    /// <param name="lfos">The LFOs of a patch.</param>
    /// <param name="span">The bars of the block, or null in a song with one tempo and one meter.</param>
    /// <param name="onSong">Whether a free LFO counts from bar 1 of the song and not from the start of the block (<see cref="FreePhase"/>): its clock is the one of the whole song.</param>
    /// <returns>The same LFOs when no clock is needed.</returns>
    internal static LfoSpec?[] OnClock(IReadOnlyList<LfoSpec?> lfos, SongSpan? span, bool onSong = false) =>
        [.. lfos.Select(l => l is null || span is null || l.Sync.Length == 0 ? l : l with { Clock = onSong && l.Retrigger == "free" ? span.Clock.Root() : span.Clock })];

    /// <summary>The error of a block that asks for one bar length or one meter in a song that has several.</summary>
    /// <param name="block">The block.</param>
    /// <returns>AMP5820.</returns>
    internal static AmpleException Refused(BlockNode block) => new("AMP5820", $"The {block.Type} block '{block.Name}' does not follow a tempo map.");
}
