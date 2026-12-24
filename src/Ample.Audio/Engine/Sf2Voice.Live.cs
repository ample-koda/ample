using Ample.Audio.Instruments;
using Ample.Audio.Midi;

namespace Ample.Audio.Engine;

internal static partial class SampledInstruments
{
    /// <summary>
    /// The live half of the voice (plan M25, LK1): a voice made once and armed again for every note a key plays, on the audio thread, without allocating. The sound
    /// is the sound of the take: the same steps, the same envelopes; only the moment the key goes up comes from the keyboard instead of from the plan.
    /// </summary>
    internal sealed partial class Sf2Voice
    {
        private readonly Sf2NoteScratch? scratch;
        private Sf2LiveChannel? liveFrom;
        private long liveRatioQ16 = 65536;

        /// <summary>Makes a voice of the pool of a live instrument; it is silent until <see cref="Arm"/>.</summary>
        /// <param name="plan">The font and its zones, warmed (<see cref="Warm"/>).</param>
        /// <param name="room">Arrays big enough for every zone of the plan, shared by the voices of one instrument (one thread plays them all).</param>
        public Sf2Voice(Sf2Plan plan, Sf2NoteScratch room)
            : this(plan, new Sf2Note(plan.Regions[0], Middle(plan.Regions[0]), 100, 0, int.MaxValue / 4, null, 0, 100, 0, -1, null), int.MaxValue)
        {
            scratch = room;
            done = true;
        }

        /// <summary>Gets the zone the voice plays.</summary>
        public Sf2PlayableRegion Region => region;

        /// <summary>Reads every sample a key can reach, with the smoothed copies of the high keys (off the audio thread; nothing is read after it).</summary>
        /// <param name="plan">The plan.</param>
        /// <param name="mostSmoothed">The most frames of smoothed copies that are made; past it a high key reads its sample as it is.</param>
        public static void Warm(Sf2Plan plan, long mostSmoothed)
        {
            foreach (Sf2PlayableRegion zone in plan.Regions)
            {
                if (!plan.Samples.ContainsKey(zone.Sample)) plan.Samples[zone.Sample] = plan.Bank.ReadSampleFrames(zone.Sample);
            }

            long made = 0;
            foreach (Sf2PlayableRegion zone in plan.Regions)
            {
                int[] source = plan.Samples[zone.Sample];
                Sf2Voice? probe = null;
                for (int key = Math.Max(0, zone.KeyLo); key <= Math.Min(127, zone.KeyHi); key++)
                {
                    if (made + source.Length > mostSmoothed) return;
                    int copies = plan.Smoothed.Count;
                    int velocity = Math.Clamp((zone.VelocityLo + zone.VelocityHi) / 2, 1, 127);
                    if (probe is null)
                    {
                        probe = new Sf2Voice(plan, new Sf2Note(zone, key, velocity, 0, 1, null, 0, 100, 0, -1, null), int.MaxValue);
                    }
                    else
                    {
                        probe.basePitch = key;
                        probe.Low(plan, source, probe.StepOf(null), make: true);
                    }

                    if (plan.Smoothed.Count > copies) made += source.Length;
                }
            }
        }

        /// <summary>Starts a note (the audio thread): the voice is as a new one for this zone, key and velocity, with the controllers of its channel as they stand.</summary>
        /// <param name="plan">The plan the voice was made with; its gain can be another one.</param>
        /// <param name="zone">The zone.</param>
        /// <param name="key">The key.</param>
        /// <param name="velocityNow">The velocity.</param>
        /// <param name="from">The channel.</param>
        /// <returns>False when the sample of the zone was not read before: nothing sounds.</returns>
        public bool Arm(Sf2Plan plan, Sf2PlayableRegion zone, int key, int velocityNow, Sf2LiveChannel from)
        {
            if (!plan.Samples.TryGetValue(zone.Sample, out int[]? source))
            {
                done = true;
                return false;
            }

            region = zone;
            gainQ15 = plan.GainQ15;
            header = plan.Bank.Samples[zone.Sample];
            basePitch = key;
            baseVelocity = velocityNow;
            chokeAt = int.MaxValue;
            liveFrom = from;
            liveRatioQ16 = 65536;
            Place();
            read = Low(plan, source, StepOf(scratch), make: false);
            Reset();
            return true;
        }

        /// <summary>Lets go of the note at the frame it is at now: its release sounds, as in a take whose note ends here.</summary>
        public void LetGo()
        {
            if (done || Frame >= duration) return;
            duration = Math.Max(1, Frame);
            frames = Math.Min(frames, duration + release);
        }

        /// <summary>Cuts the note at the frame it is at now with the short fade of a choked note (5 ms).</summary>
        public void Cut()
        {
            if (done || chokeAt != int.MaxValue) return;
            chokeAt = Frame;
            frames = Math.Min(frames, chokeAt + chokeFade);
        }

        /// <summary>Stops the note at once (its place is needed).</summary>
        public void Drop() => done = true;

        /// <summary>Plays the note at another speed (the wheel): 1 is its own pitch.</summary>
        /// <param name="ratio">The pitch ratio.</param>
        public void Speed(double ratio) => liveRatioQ16 = (long)Math.Round(Math.Clamp(ratio, 1.0 / 256, 256) * 65536);

        /// <summary>A controller of the channel moved.</summary>
        /// <param name="controller">The controller.</param>
        /// <param name="value">0 to 127.</param>
        public void Move(int controller, int value) => Hear(SmfEventKind.ControlChange, controller, value);

        /// <summary>The pressure on the channel (<paramref name="own"/> false) or on this key changed: it goes to the modulators of the font.</summary>
        /// <param name="value">0 to 127.</param>
        /// <param name="own">Whether it is this key's own.</param>
        public void Press(int value, bool own)
        {
            if (own) Hear(SmfEventKind.PolyphonicPressure, pitch, value);
            else Hear(SmfEventKind.ChannelPressure, value, 0);
        }

        /// <summary>Closes the low pass of the note (the pressure of a pad on the filter).</summary>
        /// <param name="value">64 is open, 0 the darkest (as controller 74).</param>
        public void Darken(int value) => brightness = Math.Clamp(value, 0, 64);

        private static int Middle(Sf2PlayableRegion zone) => Math.Clamp((zone.KeyLo + zone.KeyHi) / 2, 0, 127);

        // the controllers of the channel at the start of a live note
        private void StartFrom(Sf2LiveChannel from)
        {
            Array.Copy(from.Cc, channel.Cc, channel.Cc.Length);
            channel.ChannelPressure = from.Pressure;
            volume = from.Cc[7];
            expression = from.Cc[11];
            modulation = from.Cc[1];
            brightness = from.Brightness;
            panController = from.Cc[10];
        }
    }

    /// <summary>The controllers of one channel of a live SoundFont player (the audio thread's).</summary>
    internal sealed class Sf2LiveChannel
    {
        public Sf2LiveChannel() => Clear();

        /// <summary>Gets the controllers; volume (7) and expression (11) rest at 127, pan (10) in the middle.</summary>
        public int[] Cc { get; } = new int[128];

        /// <summary>Gets or sets the pressure of the channel.</summary>
        public int Pressure { get; set; }

        /// <summary>Gets controller 74 as the voice reads it: 64 (open) until it is moved.</summary>
        public int Brightness { get; private set; } = 64;

        /// <summary>Takes a controller.</summary>
        /// <param name="controller">The controller.</param>
        /// <param name="value">0 to 127.</param>
        public void Move(int controller, int value)
        {
            Cc[controller] = value;
            if (controller == 74) Brightness = value;
        }

        /// <summary>Puts everything back to rest.</summary>
        public void Clear()
        {
            Array.Clear(Cc);
            Cc[7] = 127;
            Cc[11] = 127;
            Cc[10] = 64;
            Pressure = 0;
            Brightness = 64;
        }
    }
}
