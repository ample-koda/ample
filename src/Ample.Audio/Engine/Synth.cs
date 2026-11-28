using System.Text.Json.Nodes;
using Ample.Audio.Instruments;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// A small subtractive synthesizer: one oscillator per note (sine, triangle, saw, square or a chip-style noise channel), an ADSR envelope, an optional second detuned oscillator and a low-pass filter.
/// Everything is integer arithmetic (a 32 bit phase accumulator, a table of the twelve semitone ratios, Q15 gains), so the same notes give the same bytes everywhere.
/// </summary>
internal sealed class SynthRenderer : IBlockRenderer
{
    // 2^(k/12) in Q16 for k = 0 to 11
    private static readonly int[] SemitoneQ16 = [65536, 69433, 73562, 77936, 82570, 87480, 92682, 98193, 104032, 110218, 116772, 123715];

    public string BlockType => "synth";

    public string Id => "builtin.synth";

    public string Version => "4";

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
    {
        string Text(string name) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v ? v : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        int rate = r.SampleRate;
        int length = r.BarCount * r.SamplesPerBar;
        if (Text("enabled") == "off")
        {
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", Wav.Encode(new short[length], rate, cancellationToken))]);
        }

        int[] mix = ScratchPool.Rent<int>(length, clear: true);   // scratch: the voices are added here, then it is turned into samples and gone (it may be longer than length)
        int[]? rightRented = null;
        int[]? mixRented = mix;
        try
        {

            SynthSettings settings = SettingsOf(Text, rate);
            (List<SynthNote> voices, Dictionary<int, List<(int Start, int End, int Pitch)>> slidePaths) = VoicesOf(
                r.Inputs.GetValueOrDefault("notes"), r.FirstBar, r.BarCount, r.SamplesPerBar, r.BeatsPerBarDecimal, rate);
            int[]? right = voices.Any(n => n.Pan != 0) ? (rightRented = ScratchPool.Rent<int>(length, clear: true)) : null;
            for (int i = 0; i < voices.Count; i++)
            {
                SynthVoice voice = new(voices[i], slidePaths.GetValueOrDefault(i), settings, rate);
                for (int step = 0; step < voice.Total; step++)
                {
                    long sampleAt = voice.Start + step;
                    if (sampleAt >= length) break;
                    int voiced = voice.Step();
                    if (sampleAt < 0) continue;
                    if (right is null)
                    {
                        mix[sampleAt] += voiced;
                    }
                    else
                    {
                        mix[sampleAt] += (int)((long)voiced * PanTable.LeftGain(voice.Position) >> 15);
                        right[sampleAt] += (int)((long)voiced * PanTable.RightGain(voice.Position) >> 15);
                    }
                }
            }

            int cutoff = settings.Cutoff;
            if (cutoff < (rate / 2 - 1) * 100 && cutoff < 1900000)
            {
                mix = AudioEffects.LowPassFirst(mix, length, cutoff, rate);   // only the first length samples count; the result is exactly that long
                if (right is not null) right = AudioEffects.LowPassFirst(right, length, cutoff, rate);
            }

            short[] pcm = new short[length];
            for (int i = 0; i < length; i++) pcm[i] = FixedAudio.Clip(mix[i]);
            byte[] audio;
            if (right is null)
            {
                audio = Wav.Encode(pcm, rate, cancellationToken);
            }
            else
            {
                short[] pcmRight = new short[length];
                for (int i = 0; i < length; i++) pcmRight[i] = FixedAudio.Clip(right[i]);
                audio = StereoWav.Encode(new StereoBuffer(pcm, pcmRight), rate);
            }
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", audio)]);
        }
        finally
        {
            ScratchPool.Return(mixRented);
            ScratchPool.Return(rightRented);
        }
    }

    private static uint DetunedIncrement(int pitch, int centiCents, int rate)
    {
        uint low = Increment(pitch, centiCents / 100, rate);
        int part = centiCents % 100;
        return part == 0 ? low : (uint)(low + (((long)Increment(pitch, (centiCents / 100) + 1, rate) - low) * part / 100));
    }

    private static uint Increment(int pitch, int cents, int rate)
    {
        long milliHz = 27500L;
        int octaves = Math.DivRem(pitch - 21, 12, out int semitone);
        if (semitone < 0)
        {
            semitone += 12;
            octaves--;
        }

        milliHz = octaves >= 0 ? milliHz << octaves : milliHz >> -octaves;
        milliHz = milliHz * SemitoneQ16[semitone] >> 16;
        if (cents != 0)
        {
            milliHz += milliHz * cents * 578 / 1_000_000;      // one cent is about 0.0578 percent
        }

        return (uint)(milliHz * 4294967296L / (rate * 1000L));
    }

    private static int Oscillator(string wave, uint phase)
    {
        int ramp = (int)(phase >> 16) - 32768;      // -32768 .. 32767
        return wave switch
        {
            "square" => phase < 0x80000000u ? 20000 : -20000,
            "triangle" => (Math.Abs(ramp) * 2) - 32768,
            "sine" => Sine(ramp),
            _ => ramp,
        };
    }

    // a parabola refined once: close to a sine, integer only
    private static int Sine(int ramp)
    {
        long x = ramp;                                                  // -32768 .. 32767 is one turn
        long half = x < 0 ? x + 32768 : x;                              // 0 .. 32767 is half a turn
        long parabola = half * (32768 - half) * 4 / 32768;              // 0 .. 32768 at the top
        long value = (parabola * 7 / 10) + (parabola * parabola / 32768 * 3 / 10);
        return (int)(x < 0 ? -value : value);
    }

    private static long Envelope(int i, int held, int attack, int decay, int sustain, int release)
    {
        static long Held(int n, int attack, int decay, int sustain) => n < attack ? 32768L * n / attack : n < attack + decay ? 32768 - ((32768L - sustain) * (n - attack) / decay) : sustain;
        return i < held ? Held(i, attack, decay, sustain) : Held(held, attack, decay, sustain) * (release - (i - held)) / release;
    }

    /// <summary>The settings of a synth block as the renderer reads them (also for its streaming twin).</summary>
    internal static SynthSettings SettingsOf(Func<string, string> text, int rate)
    {
        string wave = text("wave");
        int attack = Math.Max(1, Fine.Samples(Math.Clamp(Decibels.Hundredths(text("attack"), 1000), 100, 500000), rate)),
            decay = Math.Max(1, Fine.Samples(Math.Clamp(Decibels.Hundredths(text("decay"), 20000), 100, 500000), rate));
        int sustain = (int)(Math.Clamp(Decibels.Hundredths(text("sustain"), 7000), 0, 10000) * 32768L / 10000);
        int release = Math.Max(1, Fine.Samples(Math.Clamp(Decibels.Hundredths(text("release"), 25000), 100, 800000), rate));
        int detuneCents = Math.Clamp(Decibels.Hundredths(text("detune"), 0), 0, 5000);   // hundredths of a cent
        int gain = FixedAudio.GainFromCentiDb(Math.Clamp(Decibels.Hundredths(text("gain"), -600), -3600, FixedAudio.WideMaxDb * 100));
        return new SynthSettings(wave, attack, decay, sustain, release, detuneCents, gain, Math.Clamp(Decibels.Hundredths(text("cutoff"), 800000), 4000, 2000000));   // hundredths of a hertz
    }

    /// <summary>The voices of the notes in the bars of a take (ties joined, slides and portamento as paths of the voice they glide from), as the renderer plays them.</summary>
    internal static (List<SynthNote> Voices, Dictionary<int, List<(int Start, int End, int Pitch)>> Paths) VoicesOf(
        byte[]? bytes, int firstBar, int barCount, int samplesPerBar, decimal beatsPerBar, int rate)
    {
        JsonObject root = bytes is not null && JsonNode.Parse(bytes) is JsonObject parsed ? parsed : [];
        List<SynthNote> notes = [];
        foreach (JsonObject note in (root["notes"] as JsonArray ?? []).OfType<JsonObject>())
        {
            int bar = note["bar"]?.GetValue<int>() ?? 1;
            if (bar < firstBar || bar >= firstBar + barCount)
            {
                continue;
            }

            int pitch = Math.Clamp(note["pitch"]?.GetValue<int>() ?? 60, 0, 127);
            int velocity = Math.Clamp(note["velocity"]?.GetValue<int>() ?? 96, 1, 127);
            decimal beat = note["beat"] is JsonValue b && b.TryGetValue(out decimal bd) ? bd : 0m;
            decimal beats = note["beats"] is JsonValue l && l.TryGetValue(out decimal ld) ? ld : 1m;
            long start = ((long)(bar - firstBar) * samplesPerBar) + (long)(beat * samplesPerBar / beatsPerBar);
            int held = Math.Max(1, (int)(beats * samplesPerBar / beatsPerBar));
            int Int(string name, int fallback) => note[name]?.GetValue<int>() ?? fallback;
            bool Flag(string name) => note[name]?.GetValue<bool>() ?? false;
            notes.Add(new SynthNote(start, held, pitch, velocity, Int("channel", 0), Int("pan", 0), Int("fine", 0), Int("rel", -1), Int("cut", 100), Flag("slide"), Flag("tie"), Int("port", 0)));
        }

        // a note that was cut at a bar line (a long note, or one made longer by stretch) comes as pieces;
        // a piece with the tie flag goes on with the voice that sounds up to its start, it is not struck again
        List<SynthNote> voices = [];
        foreach (SynthNote piece in notes.Where(n => !n.Slide && n.Port == 0))
        {
            int sounding = piece.Tied ? voices.FindLastIndex(v => v.Channel == piece.Channel && v.Pitch == piece.Pitch && v.Start + v.Held == piece.Start) : -1;
            if (sounding >= 0) voices[sounding] = voices[sounding] with { Held = voices[sounding].Held + piece.Held };
            else voices.Add(piece);
        }

        Dictionary<int, List<(int Start, int End, int Pitch)>> slidePaths = [];
        foreach (SynthNote slide in notes.Where(n => n.Slide).OrderBy(n => n.Start))
        {
            bool Sounds(int i) => voices[i].Channel == slide.Channel && voices[i].Start <= slide.Start && voices[i].Start + voices[i].Held >= slide.Start;
            int previous = Enumerable.Range(0, voices.Count).Where(Sounds).OrderByDescending(i => voices[i].Start).DefaultIfEmpty(-1).First();
            if (previous < 0) continue;
            if (!slidePaths.TryGetValue(previous, out List<(int Start, int End, int Pitch)>? path)) slidePaths[previous] = path = [];
            int slideStart = checked((int)slide.Start), slideEnd = checked((int)(slide.Start + slide.Held));
            if (slide.Tied && path.Count > 0 && path[^1].End == slideStart && path[^1].Pitch == slide.Pitch) path[^1] = (path[^1].Start, slideEnd, slide.Pitch);
            else path.Add((slideStart, slideEnd, slide.Pitch));
            voices[previous] = voices[previous] with { Held = Math.Max(voices[previous].Held, slideEnd - checked((int)voices[previous].Start)) };
        }
        foreach (SynthNote port in notes.Where(n => !n.Slide && n.Port > 0).OrderBy(n => n.Start))
        {
            bool Before(int i) => voices[i].Channel == port.Channel && voices[i].Start < port.Start;
            int previous = Enumerable.Range(0, voices.Count).Where(Before).OrderByDescending(i => voices[i].Start).DefaultIfEmpty(-1).First();
            if (previous < 0) { voices.Add(port with { Port = 0 }); continue; }
            int start = checked((int)port.Start), end = checked(start + Math.Max(1, port.Port * rate / 1000));
            if (!slidePaths.TryGetValue(previous, out List<(int Start, int End, int Pitch)>? path)) slidePaths[previous] = path = [];
            path.Add((start, end, port.Pitch));
            voices[previous] = voices[previous] with { Held = Math.Max(voices[previous].Held, end - checked((int)voices[previous].Start)) };
        }
        foreach (List<(int Start, int End, int Pitch)> path in slidePaths.Values) path.Sort((a, b) => a.Start.CompareTo(b.Start));
        return (voices, slidePaths);
    }

    /// <summary>The settings of a synth (sample counts at its rate, Q15 levels).</summary>
    internal sealed record SynthSettings(string Wave, int Attack, int Decay, int Sustain, int Release, int Detune, int Gain, int Cutoff);

    /// <summary>A note as the synth voices it.</summary>
    internal sealed record SynthNote(long Start, int Held, int Pitch, int Velocity, int Channel, int Pan, int Fine, int Release, int Cut, bool Slide, bool Tied, int Port);

    /// <summary>
    /// One sounding note, one sample at a time: the phase accumulators, the chip noise register, the glide and fine tune, the note's own low pass and the ADSR envelope,
    /// times its level. Build adds the steps into the take; the streaming twin adds them into the buffer; both get the same integers.
    /// </summary>
    internal sealed class SynthVoice
    {
        private int held;
        private readonly int pitch;
        private readonly int fine;
        private readonly int cut;
        private readonly IReadOnlyList<(int Start, int End, int Pitch)>? slidePath;
        private readonly string wave;
        private readonly int attack;
        private readonly int decay;
        private readonly int sustain;
        private readonly int release;
        private readonly bool noise;
        private readonly long level;
        private readonly int filterAlpha;
        private readonly uint baseIncrement;
        private readonly uint baseIncrement2;
        private uint increment;
        private uint increment2;
        private uint phase;
        private uint phase2;
        private uint previousPhase;
        private uint lfsr = 0x7FFF;
        private int appliedCents;
        private long filterState;
        private int i;

        public SynthVoice(SynthNote note, IReadOnlyList<(int Start, int End, int Pitch)>? slidePath, SynthSettings settings, int rate)
        {
            Start = note.Start;
            held = note.Held;
            pitch = note.Pitch;
            fine = note.Fine;
            cut = note.Cut;
            this.slidePath = slidePath;
            wave = settings.Wave;
            attack = settings.Attack;
            decay = settings.Decay;
            sustain = settings.Sustain;
            release = note.Release < 0 ? settings.Release : Math.Max(1, note.Release * rate / 1000);
            baseIncrement = Increment(pitch, 0, rate);
            baseIncrement2 = settings.Detune > 0 ? DetunedIncrement(pitch, settings.Detune, rate) : 0;
            increment = baseIncrement;
            increment2 = baseIncrement2;
            noise = wave == "noise";
            level = (long)note.Velocity * settings.Gain / 127;      // Q15 gain scaled by the velocity
            Position = Math.Clamp(note.Pan, -100, 100) * PanTable.Range / 100;
            int open = Math.Clamp(cut, 0, 100);
            filterAlpha = 512 + open * open * (32768 - 512) / 10000;
        }

        /// <summary>Gets the sample of the take the voice starts at.</summary>
        public long Start { get; }

        /// <summary>Gets the samples the voice sounds (held and released).</summary>
        public int Total => held + release;

        /// <summary>Gets the pitch.</summary>
        public int Pitch => pitch;

        /// <summary>Lets go of a live note now (W16): the release starts at the next sample; a note already in its release keeps going.</summary>
        public void ReleaseNow()
        {
            if (i < held) held = Math.Max(1, i);
        }

        /// <summary>Gets the pan position (-Range to Range).</summary>
        public int Position { get; }

        /// <summary>Gets how many samples the voice has given.</summary>
        public int Steps => i;

        /// <summary>Puts the voice back to before its first sample (a loop of the streaming twin).</summary>
        public void Reset()
        {
            increment = baseIncrement;
            increment2 = baseIncrement2;
            phase = phase2 = previousPhase = 0;
            lfsr = 0x7FFF;
            appliedCents = 0;
            filterState = 0;
            i = 0;
        }

        /// <summary>The next sample of the voice (computed also before the take's start, where nothing is heard).</summary>
        /// <returns>The voiced sample.</returns>
        public int Step()
        {
            long at = Start + i;
            int cents = Math.Clamp(fine, -100, 100) + (slidePath is null ? 0 : NoteGlide.Cents(pitch, checked((int)at), slidePath));
            if (cents != appliedCents)
            {
                long ratio = InstrumentMath.CentsToRatioQ16(cents);
                increment = (uint)Math.Max(1, (long)baseIncrement * ratio >> 16);
                increment2 = baseIncrement2 == 0 ? 0 : (uint)Math.Max(1, (long)baseIncrement2 * ratio >> 16);
                appliedCents = cents;
            }

            int voiced = 0;
            if (at >= 0)
            {
                long sample;
                if (noise)
                {
                    // NES-style noise: a 15-bit shift register clocked once per cycle of the note's pitch, so a high note is bright hiss and a low note a dull rumble
                    if (phase < previousPhase)
                    {
                        lfsr = (lfsr >> 1) | (((lfsr ^ (lfsr >> 1)) & 1u) << 14);
                    }

                    previousPhase = phase;
                    sample = (lfsr & 1u) != 0 ? 20000 : -20000;
                }
                else
                {
                    sample = Oscillator(wave, phase);
                }

                if (increment2 != 0 && !noise)
                {
                    sample = (sample + Oscillator(wave, phase2)) / 2;
                }

                if (cut < 100)
                {
                    filterState += (sample - filterState) * filterAlpha >> 15;
                    sample = filterState;
                }

                voiced = (int)((sample * Envelope(i, held, attack, decay, sustain, release) >> 15) * level >> 15);
            }

            phase += increment;
            phase2 += increment2;
            i++;
            return voiced;
        }
    }

}
