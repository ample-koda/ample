using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>
/// The pan block with <c>model mda-roundpan</c> as a stream (the twin of the build's <see cref="MdaRoundPanCore"/>): the frames go through the same panner as
/// the offline render, and the state (the kept and the running angle, the step, the place in the host block, the frame of the take) is saved and restored
/// as longs. A stream that is asked for a frame other than the next one starts the panner again and turns it on to that frame.
/// </summary>
public static partial class StreamingEffects
{
    /// <summary>The mda RoundPan stream (see the class summary).</summary>
    private sealed class RoundPanStream(bool off, int rate, float angle, float turn, int channels) : IStatefulEffect, IFloatStreamingEffect, IFloatable
    {
        private readonly bool off = off;
        private readonly int rate = rate;
        private readonly float angle = angle, turn = turn;
        private readonly int channels = channels;
        private MdaRoundPanCore core = new(rate, angle, turn);
        private long at;

        public string BlockType => "pan";

        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the floats of the original, nothing rounded or clipped.</summary>
        public bool Floats { get; set; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (takeFrame >= 0 && takeFrame != at)
            {
                core = new MdaRoundPanCore(rate, angle, turn);
                core.StartAt(takeFrame);
                at = takeFrame;
            }

            if (!off && channels >= 2)
            {
                for (int f = 0; f < frames; f++)
                {
                    int i = f * 2;
                    core.Step(interleaved[i], interleaved[i + 1], out float l, out float r);
                    interleaved[i] = l;
                    interleaved[i + 1] = r;
                }
            }

            at += frames;
        }

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            if (takeFrame != at)
            {
                core = new MdaRoundPanCore(rate, angle, turn);
                core.StartAt(takeFrame);
                at = takeFrame;
            }

            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            if (!off && channels >= 2)
            {
                for (int f = 0; f < frames; f++)
                {
                    int i = f * 2;
                    core.Step(interleaved[i] / 32768f, interleaved[i + 1] / 32768f, out float l, out float r);
                    interleaved[i] = MdaRoundPanCore.ToSample(l);
                    interleaved[i + 1] = MdaRoundPanCore.ToSample(r);
                }
            }

            at += frames;
        }

        public void Reset()
        {
            core = new MdaRoundPanCore(rate, angle, turn);
            at = 0;
        }

        /// <summary>The state: the core's <see cref="MdaRoundPanCore.StateLength"/> values, then the frame of the take.</summary>
        public long[] SaveState()
        {
            long[] state = new long[MdaRoundPanCore.StateLength + 1];
            core.Save(state.AsSpan(0, MdaRoundPanCore.StateLength));
            state[MdaRoundPanCore.StateLength] = at;
            return state;
        }

        /// <summary>Puts back a state of <see cref="SaveState"/>.</summary>
        /// <param name="state">The saved values.</param>
        /// <exception cref="ArgumentException">The length is not that of this stream.</exception>
        public void RestoreState(long[] state)
        {
            ArgumentNullException.ThrowIfNull(state);
            if (state.Length != MdaRoundPanCore.StateLength + 1) throw new ArgumentException($"the state has {state.Length} values, this twin needs {MdaRoundPanCore.StateLength + 1}", nameof(state));
            core = new MdaRoundPanCore(rate, angle, turn);
            core.Load(state.AsSpan(0, MdaRoundPanCore.StateLength));
            at = state[MdaRoundPanCore.StateLength];
        }
    }
}
