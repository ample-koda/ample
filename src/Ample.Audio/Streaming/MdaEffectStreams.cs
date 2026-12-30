using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>The streaming twins of the mda effects: the engine's own core, fed in place.</summary>
public static partial class StreamingEffects
{
    // the mda Leslie (MdaLeslieCore): stereo only; the host blocks of 64 frames are counted from frame 0 of the take, as the build counts them
    private static MdaLeslieStream? MdaLeslie(Func<string, string> text, bool off, int sampleRate, int channels, bool valuesOnly)
    {
        if (channels != 2) return null;   // it always writes stereo
        string? Written(string name) => text(name);
        return new MdaLeslieStream(off, MdaLeslieRenderer.KnobsOf(Written), sampleRate, valuesOnly);
    }

    private sealed class MdaLeslieStream(bool off, float[] knobs, int rate, bool valuesOnly) : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        private const int Chunk = 256;
        private readonly bool isOff = off;
        private readonly float[] knobs = knobs;
        private readonly float[] inL = valuesOnly ? [] : new float[Chunk];
        private readonly float[] inR = valuesOnly ? [] : new float[Chunk];
        private readonly float[] outL = valuesOnly ? [] : new float[Chunk];
        private readonly float[] outR = valuesOnly ? [] : new float[Chunk];
        private MdaLeslieCore core = new(rate, knobs);
        private TakePlace place;   // the rotors follow the frame, also after a jump and at a new lap

        public string BlockType => MdaLeslieRenderer.Type;

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            if (isOff) return;
            int before = place.Next(takeFrame, frames, out long to);
            if (before > 0) Run(interleaved, before);
            if (to < 0) return;
            core.PlaceAt(to, place.Rang);
            Run(interleaved[(before * 2)..], frames - before);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            if (isOff) return;
            place.GoOn(frames);
            Run(interleaved, frames);
        }

        private void Run(Span<int> interleaved, int frames)
        {
            for (int at = 0; at < frames; at += Chunk)
            {
                int n = Math.Min(Chunk, frames - at);
                for (int i = 0; i < n; i++)
                {
                    int j = 2 * (at + i);
                    inL[i] = interleaved[j] / 32768f;
                    inR[i] = interleaved[j + 1] / 32768f;
                }

                core.Process(inL.AsSpan(0, n), inR.AsSpan(0, n), outL.AsSpan(0, n), outR.AsSpan(0, n));
                for (int i = 0; i < n; i++)
                {
                    int j = 2 * (at + i);
                    interleaved[j] = MdaLeslieRenderer.ToSample(outL[i]);
                    interleaved[j + 1] = MdaLeslieRenderer.ToSample(outR[i]);
                }
            }
        }

        /// <summary>Gets or sets a value indicating whether the effect reads and gives floats (ample 3): the core runs on the floats as they are, no 16-bit step.</summary>
        public bool Floats { get; set; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (isOff) return;
            int before = place.Next(takeFrame, frames, out long to);
            if (before > 0) Run(interleaved, before);
            if (to < 0) return;
            core.PlaceAt(to, place.Rang);
            Run(interleaved[(before * 2)..], frames - before);
        }

        private void Run(Span<float> interleaved, int frames)
        {
            for (int at = 0; at < frames; at += Chunk)
            {
                int n = Math.Min(Chunk, frames - at);
                for (int i = 0; i < n; i++)
                {
                    int j = 2 * (at + i);
                    inL[i] = interleaved[j];
                    inR[i] = interleaved[j + 1];
                }

                core.Process(inL.AsSpan(0, n), inR.AsSpan(0, n), outL.AsSpan(0, n), outR.AsSpan(0, n));
                for (int i = 0; i < n; i++)
                {
                    int j = 2 * (at + i);
                    interleaved[j] = outL[i];
                    interleaved[j + 1] = outR[i];
                }
            }
        }

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not MdaLeslieStream other || other.isOff != isOff) return false;
            other.knobs.CopyTo(knobs, 0);
            core.Set(knobs);
            return true;
        }

        public long[] SaveState()
        {
            long[] state = new long[MdaLeslieCore.StateLength + 1];
            core.Save(state);
            state[^1] = place.Expected;
            return state;
        }

        public void RestoreState(long[] state)
        {
            ArgumentNullException.ThrowIfNull(state);
            if (state.Length != MdaLeslieCore.StateLength + 1) throw new ArgumentException("not a state of the mda Leslie", nameof(state));
            core.Load(state);
            place.Expected = state[^1];
        }

        public void Reset()
        {
            core = new MdaLeslieCore(rate, knobs);
            place = default;
        }
    }

    // the mda Loudness (MdaLoudnessCore): stereo only; the host blocks of 64 frames are counted from frame 0 of the take, as the build counts them
    private static MdaLoudnessStream? MdaLoudness(Func<string, string> text, bool off, int sampleRate, int channels, bool valuesOnly, bool floats = false)
    {
        if (channels != 2) return null;   // it always writes stereo (the cut mode feeds the left into the right)
        string? Written(string name) => text(name);
        return new MdaLoudnessStream(off, MdaLoudnessRenderer.KnobsOf(Written), sampleRate, valuesOnly) { Floats = floats };
    }

    private sealed class MdaLoudnessStream(bool off, float[] knobs, int rate, bool valuesOnly) : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        private const int Chunk = 256;
        private readonly bool isOff = off;
        private readonly float[] knobs = knobs;
        private readonly float[] inL = valuesOnly ? [] : new float[Chunk];
        private readonly float[] inR = valuesOnly ? [] : new float[Chunk];
        private readonly float[] outL = valuesOnly ? [] : new float[Chunk];
        private readonly float[] outR = valuesOnly ? [] : new float[Chunk];
        private MdaLoudnessCore core = new(rate, knobs);
        private long take;
        private bool started;

        public string BlockType => MdaLoudnessRenderer.Type;

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            if (!started) core.StartAt(take);   // a twin made in the middle of a take: its host blocks end where the build's do
            started = true;
            take += frames;
            if (isOff) return;
            for (int at = 0; at < frames; at += Chunk)
            {
                int n = Math.Min(Chunk, frames - at);
                for (int i = 0; i < n; i++)
                {
                    int j = 2 * (at + i);
                    inL[i] = interleaved[j] / 32768f;
                    inR[i] = interleaved[j + 1] / 32768f;
                }

                core.Process(inL.AsSpan(0, n), inR.AsSpan(0, n), outL.AsSpan(0, n), outR.AsSpan(0, n));
                for (int i = 0; i < n; i++)
                {
                    int j = 2 * (at + i);
                    interleaved[j] = MdaLoudnessRenderer.ToSample(outL[i]);
                    interleaved[j + 1] = MdaLoudnessRenderer.ToSample(outR[i]);
                }
            }
        }

        /// <summary>Gets or sets a value indicating whether the effect reads and gives floats (ample 3): the core runs on the floats as they are, no 16-bit step.</summary>
        public bool Floats { get; set; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (takeFrame >= 0) take = takeFrame;
            if (!started) core.StartAt(take);
            started = true;
            take += frames;
            if (isOff) return;
            for (int at = 0; at < frames; at += Chunk)
            {
                int n = Math.Min(Chunk, frames - at);
                for (int i = 0; i < n; i++)
                {
                    int j = 2 * (at + i);
                    inL[i] = interleaved[j];
                    inR[i] = interleaved[j + 1];
                }

                core.Process(inL.AsSpan(0, n), inR.AsSpan(0, n), outL.AsSpan(0, n), outR.AsSpan(0, n));
                for (int i = 0; i < n; i++)
                {
                    int j = 2 * (at + i);
                    interleaved[j] = outL[i];
                    interleaved[j + 1] = outR[i];
                }
            }
        }

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not MdaLoudnessStream other || other.isOff != isOff || other.Floats != Floats) return false;
            other.knobs.CopyTo(knobs, 0);
            core.Set(knobs);
            return true;
        }

        public long[] SaveState()
        {
            long[] state = new long[MdaLoudnessCore.StateLength + 2];
            core.Save(state);
            state[^2] = take;
            state[^1] = started ? 1 : 0;
            return state;
        }

        public void RestoreState(long[] state)
        {
            ArgumentNullException.ThrowIfNull(state);
            if (state.Length != MdaLoudnessCore.StateLength + 2) throw new ArgumentException("not a state of the mda Loudness", nameof(state));
            core.Load(state);
            take = state[^2];
            started = state[^1] != 0;
        }

        public void Reset()
        {
            core = new MdaLoudnessCore(rate, knobs);
            take = 0;
            started = false;
        }
    }

    // the mda SubSynth (MdaSubSynthCore): stereo only; the host blocks of 64 frames are counted from frame 0 of the take, as the build counts them
    private static MdaSubSynthStream? MdaSubSynth(Func<string, string> text, bool off, int sampleRate, int channels, bool valuesOnly)
    {
        if (channels != 2) return null;   // it always writes stereo
        string? Written(string name) => text(name);
        return new MdaSubSynthStream(off, MdaSubSynthRenderer.KnobsOf(Written, sampleRate), valuesOnly);
    }

    private sealed class MdaSubSynthStream(bool off, float[] knobs, bool valuesOnly) : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        private const int Chunk = 256;
        private readonly bool isOff = off;
        private readonly float[] knobs = knobs;
        private readonly float[] inL = valuesOnly ? [] : new float[Chunk];
        private readonly float[] inR = valuesOnly ? [] : new float[Chunk];
        private readonly float[] outL = valuesOnly ? [] : new float[Chunk];
        private readonly float[] outR = valuesOnly ? [] : new float[Chunk];
        private MdaSubSynthCore core = new(knobs);
        private long take;
        private bool started;

        public string BlockType => MdaSubSynthRenderer.Type;

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            if (!started) core.StartAt(take);   // a twin made in the middle of a take: its host blocks end where the build's do
            started = true;
            take += frames;
            if (isOff) return;
            for (int at = 0; at < frames; at += Chunk)
            {
                int n = Math.Min(Chunk, frames - at);
                for (int i = 0; i < n; i++)
                {
                    int j = 2 * (at + i);
                    inL[i] = interleaved[j] / 32768f;
                    inR[i] = interleaved[j + 1] / 32768f;
                }

                core.Process(inL.AsSpan(0, n), inR.AsSpan(0, n), outL.AsSpan(0, n), outR.AsSpan(0, n));
                for (int i = 0; i < n; i++)
                {
                    int j = 2 * (at + i);
                    interleaved[j] = MdaSubSynthRenderer.ToSample(outL[i]);
                    interleaved[j + 1] = MdaSubSynthRenderer.ToSample(outR[i]);
                }
            }
        }

        /// <summary>Gets or sets a value indicating whether the effect reads and gives floats (ample 3): the core runs on the floats as they are, no 16-bit step.</summary>
        public bool Floats { get; set; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (takeFrame >= 0) take = takeFrame;
            if (!started) core.StartAt(take);
            started = true;
            take += frames;
            if (isOff) return;
            for (int at = 0; at < frames; at += Chunk)
            {
                int n = Math.Min(Chunk, frames - at);
                for (int i = 0; i < n; i++)
                {
                    int j = 2 * (at + i);
                    inL[i] = interleaved[j];
                    inR[i] = interleaved[j + 1];
                }

                core.Process(inL.AsSpan(0, n), inR.AsSpan(0, n), outL.AsSpan(0, n), outR.AsSpan(0, n));
                for (int i = 0; i < n; i++)
                {
                    int j = 2 * (at + i);
                    interleaved[j] = outL[i];
                    interleaved[j + 1] = outR[i];
                }
            }
        }

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not MdaSubSynthStream other || other.isOff != isOff) return false;
            other.knobs.CopyTo(knobs, 0);
            core.Set(knobs);
            return true;
        }

        public long[] SaveState()
        {
            long[] state = new long[MdaSubSynthCore.StateLength + 2];
            core.Save(state);
            state[^2] = take;
            state[^1] = started ? 1 : 0;
            return state;
        }

        public void RestoreState(long[] state)
        {
            ArgumentNullException.ThrowIfNull(state);
            if (state.Length != MdaSubSynthCore.StateLength + 2) throw new ArgumentException("not a state of the mda SubSynth", nameof(state));
            core.Load(state);
            take = state[^2];
            started = state[^1] != 0;
        }

        public void Reset()
        {
            core = new MdaSubSynthCore(knobs);
            take = 0;
            started = false;
        }
    }
}
