using System.Collections.Concurrent;
using System.Globalization;
using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

public static partial class StreamingEffects
{
    // the values of a ring mod as its twins share them (one text per value; the curves are read from it)
    private sealed record RingValues(string Frequency, string WobbleRate, string WobbleDepth, StreamTiming Timing, string Notes, string Ratio);

    private static readonly ConcurrentDictionary<RingValues, Places<RingPlace>> RingPlaces = new();

    /// <summary>The name a reader gives the held notes of a tone that follows notes under (<see cref="HeldNotes"/>); without them such a ring mod has no twin.</summary>
    public const string RingNotes = "follow:notes";

    /// <summary>The held notes of a ring mod that follows notes and gets none.</summary>
    public const string NoHeldNotes = "-";

    // where the tone and its wobble are, in turns
    private readonly record struct RingPlace(double Phase, double Wobble);

    /// <summary>
    /// The ring mod as the build plays it (<see cref="RingmodRenderer"/>): the tone's phase is added up sample by sample, from the start of the take for a steady tone
    /// and from bar 1 for one that moves or wobbles, and the places on the way are kept (<see cref="Places{T}"/>), so a jump gives the phase of the build bit for bit.
    /// </summary>
    /// <returns>The twin, or null for a tone that follows notes the reader does not give and for a value that moves in a way that is not read live.</returns>
    private static RingmodStream? Ringmod(Func<string, string> T, int channels, StreamTiming timing)
    {
        string preset = T("preset");
        string S(string name, string fallback)
        {
            string written = T(name);
            if (written.Length > 0) return written;
            return RingmodRenderer.Presets.TryGetValue(preset, out IReadOnlyDictionary<string, string>? values) && values.TryGetValue(name, out string? value)
                ? value : fallback;
        }

        string frequency = S("frequency", "440 Hz"), mix = S("mix", "100 %"), rate = S("wobble_rate", "0 Hz"), depth = S("wobble_depth", "0 %");
        string held = string.Empty, ratio = string.Empty;
        if (S("follow", "off") == "notes")
        {
            (held, ratio) = (T(RingNotes), S("ratio", "1"));
            if (held.Length == 0) return null;
        }

        if (!Moving(mix, timing, 0, 100, centi => centi / 100.0 / 100, out MovingValue? mixes)) return null;
        double share = Math.Clamp(ExtraEffect.NumberOf(mix, 100), 0, 100) / 100;
        if (RingStep(frequency, rate, depth, timing, held, ratio) is not { } made) return null;
        if (RingPlaces.Count > 32) RingPlaces.Clear();   // a knob that is dragged gives new values at each step; a twin keeps the places it holds
        Places<RingPlace> places = RingPlaces.GetOrAdd(new RingValues(frequency, rate, depth, timing, held, ratio), _ => new Places<RingPlace>(
            () => RingStep(frequency, rate, depth, timing, held, ratio)!.Value.Step, made.Start, made.Stretch));
        return new RingmodStream(new Running<RingPlace>(places, timing), S("shape", "sine") == "square", share, mixes, timing, made.First, channels) { Floats = FloatsOf("ringmod", timing) };
    }

    /// <summary>The note a tone follows at each place of a song, as text: the frame of each change and the note held from there (-1 for none), counted from bar 1.</summary>
    /// <param name="song">The block over the whole song from bar 1, with its notes: what the build reads them from.</param>
    /// <returns>The text for <see cref="RingNotes"/>.</returns>
    public static string HeldNotes(RenderRequest song)
    {
        ArgumentNullException.ThrowIfNull(song);
        System.Text.StringBuilder text = new();
        List<int> down = [];
        List<(int At, bool On, int Note, int Velocity)> events = NoteEvents.Of(song, (int)Math.Min(int.MaxValue, (long)song.BarCount * song.SamplesPerBar));
        int now = -1;
        for (int i = 0; i < events.Count; i++)
        {
            if (events[i].On) down.Add(events[i].Note);
            else down.Remove(events[i].Note);
            if (i + 1 < events.Count && events[i + 1].At == events[i].At) continue;   // the build reads all the events of a frame before it plays it
            int top = down.Count > 0 ? down[^1] : -1;
            if (top == now) continue;
            now = top;
            text.Append(CultureInfo.InvariantCulture, $"{events[i].At}:{top} ");
        }

        return text.Length == 0 ? NoHeldNotes : text.ToString();
    }

    // the note that is held at a frame, asked for frames that go up (a frame before the last one starts the search again)
    private static Func<long, int>? HeldAt(string held)
    {
        if (held.Length == 0) return null;
        string[] changes = held == NoHeldNotes ? [] : held.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        long[] at = [.. changes.Select(c => long.Parse(c[..c.IndexOf(':', StringComparison.Ordinal)], CultureInfo.InvariantCulture))];
        int[] note = [.. changes.Select(c => int.Parse(c[(c.IndexOf(':', StringComparison.Ordinal) + 1)..], CultureInfo.InvariantCulture))];
        int next = 0;
        return frame =>
        {
            if (next > 0 && at[next - 1] > frame) next = 0;
            while (next < at.Length && at[next] <= frame) next++;
            return next == 0 ? -1 : note[next - 1];
        };
    }

    /// <summary>What the preset of a block sets for a parameter that the block does not write, or null: the build reads it before the template's default.</summary>
    /// <param name="block">The block.</param>
    /// <param name="name">The parameter.</param>
    /// <param name="preset">The preset that is being tried, or null for the block's own.</param>
    /// <returns>The value, or null.</returns>
    public static string? PresetText(Ample.Language.BlockNode block, string name, string? preset = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "ringmod" || name == "preset") return null;
        string? Own(string what) => block.Parameters.FirstOrDefault(p => p.Name == what)?.Value.Trim().Trim('"');
        if (Own(name) is { Length: > 0 }) return null;
        return RingmodRenderer.Presets.GetValueOrDefault(preset ?? Own("preset") ?? string.Empty)?.GetValueOrDefault(name);
    }

    // the step of the tone from one sample to the next, the sample it counts from and where it is there; null when a value is not read live
    private static (Func<RingPlace, long, RingPlace> Step, long First, RingPlace Start, Func<RingPlace, long, RingPlace>? Stretch)? RingStep(
        string frequency, string wobbleRate, string wobbleDepth, StreamTiming timing, string held, string ratio)
    {
        LiveCurve? hzCurve = null;
        if (Automation.Is(frequency))
        {
            // as the build: also a control, in whole hundredths
            hzCurve = LiveCurve.Of(frequency, timing, v => Math.Clamp(v, (int)(RingmodRenderer.MinHz * 100), (int)(RingmodRenderer.MaxHz * 100)), fades: false, scale: 100);
            if (hzCurve is null) return null;
        }

        if (!Following(wobbleRate, timing, 0, 20, out LiveCurve? rates) || !Following(wobbleDepth, timing, 0, 100, out LiveCurve? depths)) return null;
        if (!Following(ratio, timing, 0.125, 8, out LiveCurve? ratios)) return null;
        double times = Math.Clamp(ExtraEffect.NumberOf(ratio, 1), 0.125, 8);
        Func<long, int>? noteAt = HeldAt(held);
        double hz = Math.Clamp(ExtraEffect.NumberOf(frequency, 440), RingmodRenderer.MinHz, RingmodRenderer.MaxHz);
        double turns = Math.Clamp(ExtraEffect.NumberOf(wobbleRate, 0), 0, 20), share = Math.Clamp(ExtraEffect.NumberOf(wobbleDepth, 0), 0, 100) / 100;
        int rate = timing.SongRate;
        bool wobbling = (turns > 0 && share > 0) || rates is not null || depths is not null;
        RingPlace Next(RingPlace at, double now, double wobble)
        {
            double phase = at.Phase + (Math.Max(0, now) / rate);
            return new RingPlace(phase - Math.Floor(phase), wobble);
        }

        if (hzCurve is null && !wobbling && noteAt is null)
        {
            double start = timing.FirstSample * hz / rate;
            double turn = Math.Max(0, hz) / rate;
            RingPlace Stretch(RingPlace at, long samples)
            {
                double phase = at.Phase;
                for (long i = 0; i < samples; i++)
                {
                    phase += turn;
                    phase -= Math.Floor(phase);
                }

                return new RingPlace(phase, 0);
            }

            return ((at, _) => Next(at, hz, 0), timing.FirstSample, new RingPlace(start - Math.Floor(start), 0), Stretch);
        }

        return ((at, frame) =>
        {
            int note = noteAt?.Invoke(frame) ?? -1;
            double now = note >= 0 ? RingmodRenderer.NoteHz(note) * (ratios is null ? times : ratios.At(frame) / 100.0)
                : hzCurve is null ? hz : hzCurve.At(frame) / 100.0;
            double wobble = at.Wobble;
            if (wobbling)
            {
                double depthNow = depths is null ? share : depths.At(frame) / 100.0 / 100;
                double w = rates is null ? frame * turns / rate : wobble;
                if (rates is not null) wobble += rates.At(frame) / 100.0 / rate;
                now *= 1 + (depthNow * EngineMath.Sin(2 * Math.PI * (w - Math.Floor(w))));
            }

            return Next(at, now, wobble);
        }, 0, default, null);
    }

    // the tone is a function of the frame: nothing to save, and a seek needs no warm-up
    private sealed class RingmodStream(
        Running<RingPlace> tone, bool square, double mix, MovingValue? mixes, StreamTiming timing, long first, int channels) : IFloatStreamingEffect
    {
        private long next;

        public bool Floats { get; init; }

        public string BlockType => "ringmod";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void Process(Span<int> interleaved, int frames) => Process(interleaved, frames, next);

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            next = takeFrame + frames;
            for (int f = 0; f < frames; f++)
            {
                double gain = Gain(takeFrame + f);
                for (int ch = 0; ch < channels; ch++) interleaved[(f * channels) + ch] = FixedAudio.Clip((long)Math.Round(interleaved[(f * channels) + ch] * gain));
            }
        }

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            next = takeFrame + frames;
            for (int f = 0; f < frames; f++)
            {
                double gain = Gain(takeFrame + f);
                for (int ch = 0; ch < channels; ch++) interleaved[(f * channels) + ch] = (float)(interleaved[(f * channels) + ch] * 32768.0 * gain / 32768.0);
            }
        }

        public void Reset() => next = 0;

        private double Gain(long frame)
        {
            double phase = tone.At(Math.Max(0, timing.SongSample(Math.Max(0, frame)) - first)).Phase;
            double wave = square ? (phase < 0.5 ? 1 : -1) : EngineMath.Sin(2 * Math.PI * phase);
            return Voice.RingMod.Gain(wave, mixes is null ? mix : mixes.At(frame));
        }
    }
}
