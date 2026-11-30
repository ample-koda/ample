using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Audio.Streaming;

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

    /// <summary>Gets the block types with a streaming twin.</summary>
    public static IReadOnlyCollection<string> Types { get; } = ["synth", "bass", "piano", "drums", "sampler", "guitar", .. SoundFonts, .. Sources];

    /// <summary>Gets the block types whose twin plays from the block's own text, without notes from another block (W20: the drums; W23: the sources).</summary>
    public static IReadOnlyCollection<string> OwnText { get; } = ["drums", "midi", .. Sources];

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
        _ => output == "audio",
    };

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
    /// <returns>The instrument, or null.</returns>
    public static IStreamingInstrument? Create(
        BlockNode block, TemplateSpec template, byte[]? notes, StreamTiming timing, int bars, ulong seed, string projectRoot, ModuleMidiTwin? midi = null,
        TwinMeasures? measures = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(timing);
        if (block.Type == "synth")
        {
            string Text(string name) => block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v
                ? v
                : template.Parameters.GetValueOrDefault(name) ?? string.Empty;
            return Create("synth", Text, notes, timing, bars);
        }

        if (!Types.Contains(block.Type)) return null;
        // a sample set (W21): the folder Build finds; a set that is named but not found plays from its take
        bool named = block.Parameters.Any(p => SampleSet.Parameters.Contains(p.Name) && p.Value.Contains('/', StringComparison.Ordinal));
        string? folder = named ? SampleSet.FolderOf(projectRoot, block) : null;
        if ((named && folder is null) || (block.Type == "guitar" && folder is null)) return null;
        int rate = timing.DeviceRate;
        int samplesPerBar = timing.DeviceRate == timing.SongRate
            ? timing.SamplesPerBar
            : (int)((long)timing.SamplesPerBar * timing.DeviceRate / timing.SongRate);
        int count = Math.Max(1, bars);
        Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal);
        if (notes is not null) inputs["notes"] = notes;
        HashSet<int> active = [.. Enumerable.Range(timing.FirstBar, count)];
        RenderRequest request = new(block, template, rate, samplesPerBar, timing.FirstBar, count, active, inputs, seed, projectRoot)
        {
            BeatsPerBar = timing.BeatsPerBar,
        };
        long length = (long)count * samplesPerBar;
        if (midi is not null) request = request with { MidiPpq = midi.Ppq, MidiTempoMap = midi.Tempos, PerformanceEvents = midi.Events };
        if (SoundFonts.Contains(block.Type)) return SoundFontOf(request, notes, length, measures);
        if (Sources.Contains(block.Type)) return SourceOf(request);
        if (folder is not null) return SampleSetOf(request, folder, length);
        if (block.Type != "sampler")
        {
            ToneHit[] hits = [.. BuiltInRenderers.ToneHitsOf(request)!];
            return new ToneStream(block.Type, [hits], BuiltInRenderers.ToneGain(request), length, (p, v, n) => [BuiltInRenderers.LiveToneHit(request, p, v, n)]);
        }

        // the sampler: a stereo file is played once per channel, as the renderer does (A02)
        StereoProbe probe = new();
        ToneHit[] left = [.. OneShotSamplerRenderer.HitsOf(request with { SampleChannel = 1, Probe = probe }, out OneShotSamplerRenderer.LiveSample? one)];
        if (!probe.Seen)
        {
            return new ToneStream("sampler", [left], 0, length, one is null ? null : (p, v, _) => [OneShotSamplerRenderer.LiveHit(one, p, v)]);
        }

        ToneHit[] right = [.. OneShotSamplerRenderer.HitsOf(request with { SampleChannel = 2, Probe = probe }, out OneShotSamplerRenderer.LiveSample? two)];
        Func<int, int, ulong, ToneHit[]>? both = one is null || two is null
            ? null
            : (p, v, _) => [OneShotSamplerRenderer.LiveHit(one, p, v), OneShotSamplerRenderer.LiveHit(two, p, v)];
        return new ToneStream("sampler", [left, right], 0, length, both);
    }

    // a source that plays a file or makes sound itself (W23): the frame function of its take; null when Build refuses the block (its take says why)
    private static FrameStream? SourceOf(RenderRequest request)
    {
        try
        {
            IFrameSource take = request.Block.Type switch
            {
                "silence" => SilenceBlock.TakeOf(request),
                "click" => new ClickTake(request),
                "ambience" => AmbienceTake.Of(request, CancellationToken.None),
                _ => ImportAudioRenderer.TakeOf(request),
            };
            return new FrameStream(request.Block.Type, take);
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;
        }
        catch (IOException)
        {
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
            });
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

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
    private static SoundFontStream? SoundFontOf(RenderRequest request, byte[]? notes, long length, TwinMeasures? measures)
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
            if (measures is null || type != "gm") return new SoundFontStream(type, made.Plans, made.Summed, made.SoftLimit, made.Stereo, length, !made.Summed);

            // a gm take measured before (the same block, notes, timing and font): its level and end fade are taken, the dry pass is not run again
            SoundFontStream? first = null;
            IReadOnlyList<TwinMeasure> known = measures.Of(TwinMeasures.KeyOf(request, GmFont(request)), () =>
            {
                first = new SoundFontStream(type, made.Plans, made.Summed, made.SoftLimit, made.Stereo, length, !made.Summed);
                return first.Measured;
            });
            return first ?? new SoundFontStream(type, made.Plans, made.Summed, made.SoftLimit, made.Stereo, length, !made.Summed, known);
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;   // Build refuses the block too (a missing font, an SF3 font without engine float, a bad value): its take shows why
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>Makes the streaming twin of an instrument block, or null when there is none.</summary>
    /// <param name="blockType">The block type.</param>
    /// <param name="text">The text of a parameter as the engine reads it.</param>
    /// <param name="notes">The notes the block gets (the take of the block that makes them), or null for none.</param>
    /// <param name="timing">Where the take sits in the song.</param>
    /// <param name="bars">The bars of the take (the song's length for a block that is not placed).</param>
    /// <returns>The instrument, or null.</returns>
    public static IStreamingInstrument? Create(string blockType, Func<string, string> text, byte[]? notes, StreamTiming timing, int bars)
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
        (List<SynthRenderer.SynthNote> notesOf, Dictionary<int, List<(int Start, int End, int Pitch)>> paths) = SynthRenderer.VoicesOf(
            notes, timing.FirstBar, Math.Max(1, bars), samplesPerBar, (decimal)timing.BeatsPerBar, rate);
        SynthRenderer.SynthVoice[] voices = [.. notesOf.Select((n, i) => new SynthRenderer.SynthVoice(n, paths.GetValueOrDefault(i), settings, rate))];
        long coefficient = settings.Cutoff < ((rate / 2) - 1) * 100 && settings.Cutoff < 1900000 ? AudioEffects.CoefficientCenti(settings.Cutoff, rate) : 0;
        return new SynthStream(voices, settings, length, notesOf.Any(n => n.Pan != 0), coefficient, rate);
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

    private sealed record ToneLiveEvent(ToneHit[]? Hits, int Pitch);

    private sealed class SynthStream : IStreamingInstrument
    {
        private readonly SynthRenderer.SynthVoice[] byStart;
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

        public string BlockType => "synth";

        public int Channels => stereo ? 2 : 1;

        public long LengthFrames { get; }

        public long Position { get; private set; }

        public bool NoteOn(int pitch, int velocity)
        {
            if (settings is null) return false;
            // made here (not on the audio thread): a note held until it is let go, centred, the block's sound
            SynthRenderer.SynthNote note = new(0, int.MaxValue / 4, Math.Clamp(pitch, 0, 127), Math.Clamp(velocity, 1, 127), 0, 0, 0, -1, 100, false, false, 0);
            events.Enqueue(new SynthLiveEvent(new SynthRenderer.SynthVoice(note, null, settings, rate), pitch));
            return true;
        }

        public void NoteOff(int pitch) => events.Enqueue(new SynthLiveEvent(null, pitch));

        public void Bend(double semitones) => bend.Set(semitones);

        public void Render(Span<int> interleaved, int frames, int channels)
        {
            TakeLive();
            bend.Begin(frames, rate);
            for (int f = 0; f < frames; f++, Position++)
            {
                long at = Position;
                while (next < byStart.Length && byStart[next].Start <= at)
                {
                    SynthRenderer.SynthVoice v = byStart[next++];
                    while (v.Start + v.Steps < at && v.Steps < v.Total) v.Step();   // a voice that began before the take: silent steps up to now
                    if (v.Steps < v.Total) active[activeCount++] = v;
                }

                long left = 0, right = 0;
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
                if (coefficient > 0)
                {
                    low[0] += coefficient * (l - low[0]) >> 15;
                    l = (int)low[0];
                    if (stereo)
                    {
                        low[1] += coefficient * (r - low[1]) >> 15;
                        r = (int)low[1];
                    }
                    else
                    {
                        r = l;
                    }
                }

                int i = f * channels;
                interleaved[i] = FixedAudio.Clip(l);
                for (int ch = 1; ch < channels; ch++) interleaved[i + ch] = FixedAudio.Clip(ch == 1 ? r : l);
            }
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
            Array.Clear(low);
            foreach (SynthRenderer.SynthVoice v in byStart) v.Reset();
        }
    }

    /// <summary>
    /// A source that plays a file or makes sound itself (W23): at every frame the sample its take has there, from the very function Build writes the
    /// take with. No live notes; no allocation while it plays.
    /// </summary>
    private sealed class FrameStream(string blockType, IFrameSource source) : IStreamingInstrument
    {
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
                for (int c = 0; c < channels; c++) interleaved[(f * channels) + c] = source.At(Position, Math.Min(c, last));
            }
        }

        public void Restart() => Position = 0;
    }

    /// <summary>
    /// An instrument that adds hits into its take (bass, piano, drums, sampler; W18, W20, W21): the very hits the renderer adds, each starting at its sample.
    /// At every frame the hits that sound are added in the renderer's order with a clip at every add (the take's saturating sum), then the block's gain.
    /// No allocation while it plays (a loop resets the hits).
    /// </summary>
    private sealed class ToneStream : IStreamingInstrument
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
        // one queue in the order the keys were pressed and let go (Z69): a key pressed again in the same buffer must not be let go by the release of the press before it
        private readonly System.Collections.Concurrent.ConcurrentQueue<ToneLiveEvent> events = new();
        private readonly LiveBend bend = new();
        private readonly BentStepper[] bentLive;
        private ulong liveCount;
        private long asked;

        public ToneStream(string blockType, ToneHit[][] hits, int gain, long length, Func<int, int, ulong, ToneHit[]?>? live)
        {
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
        }

        public string BlockType { get; }

        public int Channels => hits.Length;

        public long LengthFrames { get; }

        public long Position { get; private set; }

        public bool NoteOn(int pitch, int velocity)
        {
            if (live is null) return false;
            ulong count = (ulong)Interlocked.Increment(ref asked);
            int note = Math.Clamp(pitch, 0, 127);
            if (live(note, Math.Clamp(velocity, 1, 127), count) is not { Length: > 0 } made) return false;   // made here, not on the audio thread
            events.Enqueue(new ToneLiveEvent(made, note));
            return true;
        }

        public void NoteOff(int pitch) => events.Enqueue(new ToneLiveEvent(null, pitch));

        public void Bend(double semitones) => bend.Set(semitones);

        public void Render(Span<int> interleaved, int frames, int channels)
        {
            TakeLive();
            bend.Begin(frames, 48000);   // the smoothing only needs the rate roughly
            for (int f = 0; f < frames; f++, Position++)
            {
                int first = 0;
                for (int c = 0; c < hits.Length; c++)
                {
                    int sample = Take(c, Position);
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
                        sample = FixedAudio.Clip(sample + v);
                    }

                    if (gain != 0) sample = FixedAudio.Clip((long)sample * gain / 32768);
                    if (c == 0) first = sample;
                    if (c < channels) interleaved[(f * channels) + c] = sample;
                }

                for (int ch = hits.Length; ch < channels; ch++) interleaved[(f * channels) + ch] = first;   // a mono take on every channel
                EndLive();
            }
        }

        // the take's sum at a frame on one channel: the hits that start now join the ones that sound, kept in the renderer's order
        private int Take(int c, long at)
        {
            ToneHit[] all = hits[c];
            int[] order = byStart[c], on = active[c];
            while (next[c] < order.Length && all[order[next[c]]].Start <= at)
            {
                int k = order[next[c]++];
                ToneHit v = all[k];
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

        // after a frame: a let-go note fades, a note that is done leaves its place
        private void EndLive()
        {
            for (int k = 0; k < MaxLive; k++)
            {
                if (played[k] is not { } note) continue;
                bool done = true;
                foreach (ToneHit h in note) done &= h.Steps >= h.Total;
                if (fading[k] > 0 && --fading[k] == 0) done = true;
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
            foreach (ToneHit[] channel in hits)
            {
                foreach (ToneHit v in channel) v.Reset();
            }
        }
    }
}
