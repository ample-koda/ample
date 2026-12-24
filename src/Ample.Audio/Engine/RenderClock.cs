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

    // the effects whose sound does not depend on where a bar or a beat lies, as long as no value of theirs is counted in them
    private static readonly HashSet<string> Clockless = new(StringComparer.Ordinal)
    {
        "bitcrusher", "chorus", "compressor", "deesser", "delay", "distortion", "eq", "filter", "galactic", "gate", "limiter", "pan", "peq", "reverb", "ringmod", "tape",
        "volume", "width",
    };

    /// <summary>
    /// Whether a block can run live in a song with later tempos or meters: an effect that counts nothing in bars or beats but its curves, which its twin reads on the
    /// clock of the song. Every other block plays what the build made of it, which follows the clock.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <returns>True when its live twin is the build's sound there too.</returns>
    public static bool PlaysLive(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return Clockless.Contains(block.Type) && block.ControlRefs.Count == 0
            && !block.Parameters.Any(p => Counts(p.Name, p.Value))
            && !block.Sections.SelectMany(s => s.All().Prepend(s)).Any(s => s.Parameters.Any(o => Counts(o.Name, o.Value) || o.Value.Contains('(', StringComparison.Ordinal)));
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
    /// <returns>The same LFOs when no clock is needed.</returns>
    internal static LfoSpec?[] OnClock(IReadOnlyList<LfoSpec?> lfos, SongSpan? span) =>
        [.. lfos.Select(l => l is null || span is null || l.Sync.Length == 0 ? l : l with { Clock = span.Clock })];

    /// <summary>The error of a block that asks for one bar length or one meter in a song that has several.</summary>
    /// <param name="block">The block.</param>
    /// <returns>AMP5820.</returns>
    internal static AmpleException Refused(BlockNode block) => new("AMP5820", $"The {block.Type} block '{block.Name}' does not follow a tempo map.");
}
