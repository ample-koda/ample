using Ample.Audio.Engine;
using Ample.Audio.Voice;

namespace Ample.Audio.Streaming;

public static partial class StreamingEffects
{
    // the measured reverb (room { model nectar }) live: the build's own rooms (one per side, ReverbNectar.Room) one frame at a time with their lines and filters
    // kept between buffers, then the dry and wet levels and the rounding of the build, so the frames are the take's frames bit for bit. The lines move on the song
    // clock: a jump in the take (a seek) starts new rooms at that frame, as a render of that part would.
    private sealed class NectarTwoStream : IRetunableEffect, IStatefulEffect
    {
        private readonly NectarKnobs knobs;
        private readonly int rate;
        private readonly long songStart;
        private readonly bool tank;
        private ReverbNectar.Room left, right;
        private long next;

        public NectarTwoStream(NectarKnobs knobs, int rate, long songStart)
        {
            this.knobs = knobs;
            this.rate = rate;
            this.songStart = songStart;
            tank = knobs.Shape == "tank";
            left = ReverbNectar.Room.Create(knobs, rate, false, songStart);
            right = ReverbNectar.Room.Create(knobs, rate, true, songStart);
        }

        public string BlockType => "reverb";

        public bool Exact => true;

        public int LatencyFrames => 0;

        // the knobs are the block's own sections: a retune to the same knobs keeps the tail, a changed knob makes the room again
        public bool TryRetune(IStreamingEffect fresh) => fresh is NectarTwoStream other && other.knobs == knobs && other.rate == rate && other.songStart == songStart;

        public long[] SaveState() => StateWalk.Save(this);

        public void RestoreState(long[] state) => StateWalk.Restore(this, state);

        public void Reset() => Start(0);

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            if (takeFrame != next) Start(takeFrame);
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                double dryL = interleaved[i], dryR = interleaved[i + 1];
                double intoL = dryL, intoR = dryR;
                if (tank)
                {
                    intoL = (dryL + dryR) / 2;
                    intoR = intoL;
                }

                double wetL = left.Next(intoL), wetR = right.Next(intoR);
                interleaved[i] = FixedAudio.Clip((long)Math.Round((dryL * knobs.Dry) + (wetL * knobs.Wet)));
                interleaved[i + 1] = FixedAudio.Clip((long)Math.Round((dryR * knobs.Dry) + (wetR * knobs.Wet)));
            }

            next += frames;
        }

        private void Start(long frame)
        {
            left = ReverbNectar.Room.Create(knobs, rate, false, songStart + frame);
            right = ReverbNectar.Room.Create(knobs, rate, true, songStart + frame);
            next = frame;
        }
    }
}
