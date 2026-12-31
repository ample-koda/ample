using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Audio.Live;

/// <summary>One voice of a live kit: its hits at a few velocities, soft to loud.</summary>
/// <param name="Name">The voice (kick, open, hat).</param>
/// <param name="Velocities">The velocity of each hit, rising.</param>
/// <param name="Hits">The samples of each hit, left and right (the same array for a mono one).</param>
public sealed record LiveKitVoice(string Name, IReadOnlyList<int> Velocities, IReadOnlyList<(short[] Left, short[] Right)> Hits)
{
    /// <summary>
    /// Gets the gain (Q15) of each hit, left and right; empty when the samples are at their level. The samples can be shared with other kits: a level or a pan is only here.
    /// </summary>
    public IReadOnlyList<(int Left, int Right)> Gains { get; init; } = [];

    /// <summary>Gets a value indicating whether a hit louder than full scale keeps its peaks (a synthesized voice, <see cref="VoicePeaks"/>); else they are cut.</summary>
    public bool Wide { get; init; }

    /// <summary>Gets the group of an SFZ kit each hit is in and the group it closes (0 for none); empty for a kit without groups.</summary>
    public IReadOnlyList<(int Group, int OffBy)> Regions { get; init; } = [];

    /// <summary>Gets the choke group of the voice in the song, or an empty text.</summary>
    public string Group { get; init; } = string.Empty;

    /// <summary>Gets the choke group a hit of the voice cuts, or an empty text.</summary>
    public string Cuts { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether a hit cuts the hit of the same voice before it.</summary>
    public bool Self { get; init; }

    /// <summary>
    /// Gets what comes after the loudest hit when it is longer than what is held in memory, or null. The kit that gets the voice owns one hold on it and lets go of it.
    /// </summary>
    public LiveKitTail? Tail { get; init; }
}

/// <summary>
/// The drum block of the song played live (plan M25, LK3): every voice was rendered before by the live hits of the block, so a pad starts a sample on its own frame. A
/// hit rings to its end whatever the pad does; the choke rules of the block, the choke groups of its voices and the groups of an SFZ kit cut what they name, with the
/// fade of the block. Between two rendered velocities the louder one plays, turned down. A changed block goes on in the same kit (<see cref="Become"/>).
/// </summary>
public sealed class LiveKit : LiveEngine, IDisposable
{
    private const int Places = 64;
    private const int Streams = 16;   // long hits that sound at once; one more ends where its part in memory does
    private const int FillMs = 50;   // the part in memory lasts seconds and a ring one: there is no hurry
    private const double RestSeconds = 0.01;   // the fade of all notes off

    private const int Unity = 32768;

    private readonly Hit[] hits = new Hit[Places];
    private volatile Sounds sounds;   // the whole of what the block says: another one comes in its place at once

    // the audio thread takes neither of these two
    private readonly object changing = new();   // what the kit owns: its sounds, its reader and whether it is over
    private readonly object filling = new();   // one thread reads ahead at a time
    private volatile LiveKitStream[] streams = [];   // made with the first long hit, and there before the sounds that need them
    private Thread? reader;
    private int failed;   // 1 when a fault of a long hit was told
    private bool reads;   // StartReading was asked
    private bool given;   // another kit owns the sounds now
    private volatile bool over;
    private long struck;

    /// <summary>Initializes a new instance of the <see cref="LiveKit"/> class.</summary>
    /// <param name="voices">The voices.</param>
    /// <param name="voiceOf">The voice of each pitch (128 indexes, -1 for a pitch with none).</param>
    /// <param name="choke">The choke rules as the block has them (<c>open: hat, pedal</c>).</param>
    /// <param name="chokeMs">The fade of a cut hit.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="ticksPerSecond">The ticks of a second; 0 for the clock of the machine.</param>
    /// <param name="gain">What every hit is multiplied by.</param>
    public LiveKit(
        IReadOnlyList<LiveKitVoice> voices, IReadOnlyList<int> voiceOf, string? choke, double chokeMs, int rate, long ticksPerSecond = 0, double gain = 1)
        : base(rate, ticksPerSecond)
    {
        ArgumentNullException.ThrowIfNull(voices);
        ArgumentNullException.ThrowIfNull(voiceOf);
        if (voiceOf.Count != 128) throw new ArgumentException("a voice for each of the 128 pitches", nameof(voiceOf));
        int chokeFrames = Math.Max(1, (int)(Math.Clamp(chokeMs, 0, DrumChoke.MaxFadeMs) * Rate / 1000));
        bool[] cuts = new bool[voices.Count * voices.Count];
        foreach (DrumChoke.Rule rule in DrumChoke.Rules(choke).Where(r => r.HasColon))
        {
            for (int sounding = 0; sounding < voices.Count; sounding++)
            {
                if (voices[sounding].Name != rule.Voice) continue;
                for (int hit = 0; hit < voices.Count; hit++) cuts[(hit * voices.Count) + sounding] |= rule.Closers.Contains(voices[hit].Name, StringComparer.Ordinal);
            }
        }

        for (int hit = 0; hit < voices.Count; hit++)
        {
            for (int sounding = 0; sounding < voices.Count; sounding++)
            {
                bool group = voices[hit].Cuts.Length > 0 && voices[hit].Cuts == voices[sounding].Group && hit != sounding;
                cuts[(hit * voices.Count) + sounding] |= group || (hit == sounding && voices[hit].Self);
            }
        }

        sounds = new Sounds([.. voices], [.. voiceOf.Select(v => v >= 0 && v < voices.Count ? v : -1)], cuts, chokeFrames, gain);
        for (int i = 0; i < hits.Length; i++) hits[i] = new Hit(sounds);
        if (sounds.IsLong) streams = NewStreams();
    }

    /// <summary>Gets the voices.</summary>
    public IReadOnlyList<LiveKitVoice> Voices => sounds.Voices;

    /// <summary>
    /// Plays another kit from the next hit on: the same block with other values. The hits that sound ring on as they were struck, a long one from its file. Off the audio thread;
    /// <see cref="Mono"/> can change with it.
    /// </summary>
    /// <param name="next">The kit as it is made from the block now. This one owns its sounds from here on: it is not played itself, and letting go of it lets go of nothing that is heard.</param>
    /// <returns>False when it is made for another rate, is this kit, or when one of the two is over or was given away: nothing changes.</returns>
    public bool Become(LiveKit next)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (next.Rate != Rate || ReferenceEquals(next, this)) return false;
        lock (changing)
        {
            if (over || given || next.Give() is not { } taken) return false;
            Sounds before = sounds;
            if (taken.IsLong && streams.Length == 0) streams = NewStreams();
            sounds = taken;
            before.LetGo();   // a long hit that sounds holds its file itself
            Read();
        }

        return true;
    }

    /// <summary>Starts the thread that reads long hits ahead; a kit without them gets it with its first one.</summary>
    public void StartReading()
    {
        lock (changing)
        {
            reads = true;
            Read();
        }
    }

    /// <summary>Reads every long hit ahead once; never called by the audio thread.</summary>
    internal void ReadAhead()
    {
        lock (filling)
        {
            foreach (LiveKitStream stream in streams) Each(stream, s => s.Fill());
        }
    }

    /// <summary>Lets go of the files; a second time does nothing. A hit that still sounds is silent after what was read. Never called by the audio thread.</summary>
    public void Dispose()
    {
        lock (changing)
        {
            if (over) return;
            over = true;
            if (!given) sounds.LetGo();
            if (reader is not null) return;   // it sees that and closes the streams
        }

        Close();
    }

    // hands the sounds to another kit, once
    private Sounds? Give()
    {
        lock (changing)
        {
            if (over || given) return null;
            given = true;
            return sounds;
        }
    }

    // under the lock: a thread when there is something to read
    private void Read()
    {
        if (!reads || over || reader is not null || streams.Length == 0) return;
        reader = new Thread(() =>
        {
            while (!over)
            {
                ReadAhead();
                Thread.Sleep(FillMs);
            }

            Close();
        })
        {
            IsBackground = true,
            Name = "pad sounds",
        };
        reader.Start();
    }

    private void Close()
    {
        lock (filling)
        {
            foreach (LiveKitStream stream in streams) Each(stream, s => s.Close());
        }
    }

    // one long hit: whatever goes wrong with it, the others are read and closed, and the thread of the kit goes on
    private void Each(LiveKitStream stream, Action<LiveKitStream> work)
    {
        try
        {
            work(stream);
        }
#pragma warning disable CA1031 // the thread of the kit has nobody above it: an exception that leaves it ends the program
        catch (Exception ex)
#pragma warning restore CA1031
        {
            if (Interlocked.Exchange(ref failed, 1) == 0) LiveFault.Tell("A long hit of a pad is silent or its file stays open", ex);
        }
    }

    private static LiveKitStream[] NewStreams() => [.. Enumerable.Range(0, Streams).Select(_ => new LiveKitStream())];

    /// <summary>The frames of a hit up to the last one that is heard at its gain.</summary>
    /// <param name="hit">The samples.</param>
    /// <param name="gain">The gain (Q15) of each side.</param>
    /// <returns>The frames; 0 for a silent one.</returns>
    internal static int LengthOf((short[] Left, short[] Right) hit, (int Left, int Right) gain)
    {
        static int Of(short[] side, int q15)
        {
            int n = side.Length;
            while (n > 0 && ((long)side[n - 1] * q15) >> 15 == 0) n--;
            return n;
        }

        int left = Of(hit.Left, gain.Left);
        return ReferenceEquals(hit.Left, hit.Right) && gain.Left == gain.Right ? left : Math.Max(left, Of(hit.Right, gain.Right));
    }

    /// <summary>The voice a pitch plays.</summary>
    /// <param name="pitch">The pitch, 0 to 127.</param>
    /// <returns>Its name, or null when it is silent.</returns>
    public string? VoiceAt(int pitch)
    {
        Sounds now = sounds;
        return pitch is >= 0 and < 128 && now.VoiceOf[pitch] is >= 0 and int voice ? now.Voices[voice].Name : null;
    }

    /// <inheritdoc/>
    public override bool Mono => sounds.Mono;

    /// <inheritdoc/>
    protected override void Start(int channel, int pitch, int velocity)
    {
        Sounds now = sounds;
        int voice = now.VoiceOf[pitch];
        if (voice < 0) return;
        LiveKitVoice v = now.Voices[voice];
        int layer = 0;
        while (layer < v.Velocities.Count - 1 && v.Velocities[layer] < velocity) layer++;
        int closes = v.Regions.Count > layer ? v.Regions[layer].OffBy : 0;
        foreach (Hit h in hits)
        {
            if (!h.On || h.FadeLeft != 0) continue;
            // an SFZ kit cuts region by region: the hit that sounds must itself be in the group (as the build)
            int sounding = now.PlaceOf(h.Of, h.Voice);   // a hit from before the block changed: the voice of that name
            IReadOnlyList<(int Group, int OffBy)> regions = h.Of.Voices[h.Voice].Regions;
            bool region = closes != 0 && sounding != voice && regions.Count > h.Layer && regions[h.Layer].Group == closes;
            if (region || (sounding >= 0 && now.Cuts[(voice * now.Voices.Length) + sounding])) h.Fade(now.ChokeFrames);
        }

        Hit place = Free();
        place.Of = now;
        (place.On, place.Voice, place.Layer, place.At, place.FadeLeft, place.Order) = (true, voice, layer, 0, 0, ++struck);
        (place.Channel, place.Pitch, place.Gain, place.Level, place.Low) = (channel, pitch, 1, now.GainAt(voice, layer, velocity) * now.Gain, (0, 0));
        if (v.Tail is not { } tail || layer != v.Velocities.Count - 1) return;
        foreach (LiveKitStream stream in streams)
        {
            if (!stream.Take(tail)) continue;
            place.Stream = stream;
            break;
        }
    }

    /// <inheritdoc/>
    protected override void LetGo(int channel, int pitch)
    {
        // a drum rings out
    }

    /// <inheritdoc/>
    protected override void Moved(int channel, int controller, int value)
    {
        if (controller is 120 or 123) Rest();
    }

    /// <inheritdoc/>
    protected override void PressedSound(int channel, int pitch, int value)
    {
        // a rendered hit has nothing of its own that pressure moves
    }

    /// <inheritdoc/>
    protected override void Rest()
    {
        int fade = (int)(RestSeconds * Rate);
        foreach (Hit h in hits)
        {
            if (h.On && h.FadeLeft == 0) h.Fade(fade);   // one that is cut already ends by itself
        }
    }

    /// <inheritdoc/>
    protected override void Mix(Span<float> interleaved, int frames, int channels)
    {
        LivePressure mode = Pressure;
        foreach (Hit h in hits)
        {
            if (h.On) Add(h, interleaved, frames, channels, mode);
        }
    }

    /// <inheritdoc/>
    protected override int Count()
    {
        int n = 0;
        foreach (Hit h in hits)
        {
            if (h.On && h.FadeLeft == 0) n++;
        }

        return n;
    }

    private Hit Free()
    {
        Hit oldest = hits[0];
        foreach (Hit h in hits)
        {
            if (!h.On) return h;
            if (h.Order < oldest.Order) oldest = h;
        }

        return oldest;
    }

    private void Add(Hit h, Span<float> interleaved, int frames, int channels, LivePressure mode)
    {
        (short[] left, short[] right) = h.Of.Voices[h.Voice].Hits[h.Layer];
        (int leftGain, int rightGain) = h.Of.GainOf(h.Voice, h.Layer);
        bool wide = h.Of.Voices[h.Voice].Wide;
        int length = h.Of.Lengths[h.Voice][h.Layer];
        int pressed = mode is LivePressure.Volume or LivePressure.Filter or LivePressure.Pitch ? PressureOf(h.Channel, h.Pitch) : 0;
        double step = RatioOf(h.Channel);
        if (mode == LivePressure.Pitch && pressed > 0) step *= LiveExpression.Ratio(LiveExpression.PressureBend(pressed));
        double from = h.Gain, gain = mode == LivePressure.Volume ? LiveExpression.PressureGain(pressed) : 1, slope = (gain - from) / frames;
        h.Gain = gain;
        double open = mode == LivePressure.Filter ? LiveExpression.PressureLowPass(pressed) : 1;
        (double lowLeft, double lowRight) = h.Low;
        for (int i = 0; i < frames; i++)
        {
            int at = (int)h.At;
            if (at >= length && (h.Stream is null || at >= h.Stream.Frames))
            {
                h.On = false;
                return;
            }

            double part = h.At - at;
            (double l, double r) = at < length ? (At(left, at, leftGain, wide), At(right, at, rightGain, wide)) : h.Stream!.At(at, leftGain, rightGain);
            if (part > 0 && (at + 1 < length || (h.Stream is not null && at + 1 < h.Stream.Frames)))
            {
                (double nextLeft, double nextRight) = at + 1 < length
                    ? (At(left, at + 1, leftGain, wide), At(right, at + 1, rightGain, wide))
                    : h.Stream!.At(at + 1, leftGain, rightGain);
                l += (nextLeft - l) * part;
                r += (nextRight - r) * part;
            }

            lowLeft += (l - lowLeft) * open;
            lowRight += (r - lowRight) * open;
            double g = (from + (slope * (i + 1))) * h.Level / 32768;
            if (h.FadeLeft > 0) g *= h.FadeLeft / (double)h.FadeOf;
            int o = i * channels;
            if (channels == 1)
            {
                interleaved[o] += (float)((lowLeft + lowRight) * 0.5 * g);
            }
            else
            {
                interleaved[o] += (float)(lowLeft * g);
                interleaved[o + 1] += (float)(lowRight * g);
            }

            h.At += step;
            if (h.FadeLeft > 0 && --h.FadeLeft == 0)
            {
                h.On = false;
                return;
            }
        }

        h.Low = (lowLeft, lowRight);
        h.Stream?.Passed((int)h.At);
    }

    // the sample as the pattern of the block plays it: the gain in whole steps, then the one clip
    private static int At(short[] side, int at, int gain, bool wide) => at >= side.Length ? 0 : wide ? (int)(((long)side[at] * gain) >> 15) : AtGain(side[at], gain);

    /// <summary>A sample at a gain (Q15), as a pattern adds it.</summary>
    internal static int AtGain(short sample, int gain) => (int)Math.Clamp(((long)sample * gain) >> 15, short.MinValue, short.MaxValue);

    /// <summary>What a block says, whole: the audio thread reads one of these at a time.</summary>
    private sealed class Sounds
    {
        private readonly double[][] peaks;

        public Sounds(LiveKitVoice[] voices, int[] voiceOf, bool[] cuts, int chokeFrames, double gain)
        {
            (Voices, VoiceOf, Cuts, ChokeFrames, Gain) = (voices, voiceOf, cuts, chokeFrames, gain);
            Dictionary<short[], (int Low, int High)> extremes = new(ReferenceEqualityComparer.Instance);
            peaks = [.. voices.Select((v, i) => v.Hits.Select((hit, layer) => PeakOf(hit, GainOf(i, layer), v.Wide, extremes)).ToArray())];
            // a hit that goes on in a file is read to the end of its part in memory, also when that part ends in silence
            Lengths = [.. voices.Select((v, i) => v.Hits.Select((hit, layer) =>
                v.Tail is not null && layer == v.Hits.Count - 1 ? hit.Left.Length : LengthOf(hit, GainOf(i, layer))).ToArray())];
            IsLong = voices.Any(v => v.Tail is not null);
            Mono = Enumerable.Range(0, voices.Length).All(i => voices[i].Hits.Select((h, layer) => ReferenceEquals(h.Left, h.Right) && GainOf(i, layer) is var g && g.Left == g.Right).All(m => m));
        }

        public LiveKitVoice[] Voices { get; }

        public int[] VoiceOf { get; }

        public bool[] Cuts { get; }   // [the voice that is struck x voices + the voice that sounds]

        public int ChokeFrames { get; }

        public double Gain { get; }   // of the whole kit under the keys

        public int[][] Lengths { get; }

        public bool Mono { get; }

        public bool IsLong { get; }   // a voice of it goes on in a file

        // its owner has no use for it any more: once, and never on the audio thread
        public void LetGo()
        {
            foreach (LiveKitVoice voice in Voices) voice.Tail?.LetGo();
        }

        public (int Left, int Right) GainOf(int voice, int layer) => Voices[voice].Gains is { Count: > 0 } gains ? gains[layer] : (Unity, Unity);

        // where a voice of another one is here, by its name; -1 when this one has it not
        public int PlaceOf(Sounds other, int voice)
        {
            if (ReferenceEquals(other, this)) return voice;
            string name = other.Voices[voice].Name;
            for (int i = 0; i < Voices.Length; i++)
            {
                if (Voices[i].Name == name) return i;
            }

            return -1;
        }

        // the velocity lies between two rendered ones: the louder one plays at the level the line between their peaks gives
        public double GainAt(int voice, int layer, int velocity)
        {
            IReadOnlyList<int> velocities = Voices[voice].Velocities;
            double high = peaks[voice][layer];
            if (high <= 0 || velocity >= velocities[layer]) return 1;
            int below = layer == 0 ? 0 : velocities[layer - 1];
            double low = layer == 0 ? 0 : peaks[voice][layer - 1];
            double share = (velocity - below) / (double)(velocities[layer] - below);
            return Math.Clamp((low + ((high - low) * share)) / high, 0, 1);
        }

        private static double PeakOf((short[] Left, short[] Right) hit, (int Left, int Right) gain, bool wide, Dictionary<short[], (int Low, int High)> extremes)
        {
            int Of(short[] side, int q15)
            {
                if (side.Length == 0) return 0;
                if (!extremes.TryGetValue(side, out (int Low, int High) found))
                {
                    foreach (short s in side) found = (Math.Min(found.Low, s), Math.Max(found.High, s));
                    extremes[side] = found;
                }

                return Math.Max(Math.Abs(At([(short)found.Low], 0, q15, wide)), Math.Abs(At([(short)found.High], 0, q15, wide)));
            }

            return Math.Max(Of(hit.Left, gain.Left), Of(hit.Right, gain.Right));
        }
    }

    private sealed class Hit(Sounds first)
    {
        public Sounds Of { get; set; } = first;   // the sounds it was struck with

        private bool on;

        // a place that ends, or is taken by another hit, lets go of what it reads
        public bool On
        {
            get => on;
            set
            {
                on = value;
                Stream?.Leave();
                Stream = null;
            }
        }

        public LiveKitStream? Stream { get; set; }

        public int Voice { get; set; }

        public int Layer { get; set; }

        public double At { get; set; }

        public double Level { get; set; }

        public double Gain { get; set; }

        public int FadeLeft { get; set; }

        public int FadeOf { get; private set; } = 1;

        public int Channel { get; set; }

        public int Pitch { get; set; }

        public long Order { get; set; }

        public (double Left, double Right) Low { get; set; }

        public void Fade(int frames)
        {
            FadeLeft = Math.Max(1, frames);
            FadeOf = FadeLeft;
        }
    }
}
