// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/speech/lpc_speech_synth.h, plaits/dsp/speech/lpc_speech_synth.cc,
// plaits/dsp/speech/lpc_speech_synth_controller.h, plaits/dsp/speech/lpc_speech_synth_controller.cc,
// plaits/dsp/speech/lpc_speech_synth_phonemes.cc.
// A modification; not endorsed by the author.
//
// Copyright 2016 Emilie Gillet.
//
// Author: Emilie Gillet (emilie.o.gillet@gmail.com)
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.
//
// See http://creativecommons.org/licenses/MIT/ for more information.

using Ample.Audio.Mutable.Stmlib;

namespace Ample.Audio.Mutable.Plaits;

/// <summary>One LPC-10 frame: energy, pitch period and ten reflection coefficients.</summary>
internal readonly record struct LpcFrame(
    byte Energy, byte Period, short K0, short K1, sbyte K2, sbyte K3, sbyte K4, sbyte K5, sbyte K6, sbyte K7, sbyte K8, sbyte K9);

/// <summary>An LPC-10 speech synth running at 8 kHz.</summary>
internal sealed class LpcSpeechSynth
{
    /// <summary>The order of the filter.</summary>
    public const int Order = 10;

    /// <summary>The f0 all utterances were normalised to.</summary>
    public const float DefaultF0 = 100.0f;

    private readonly float[] k = new float[Order];
    private readonly float[] s = new float[Order + 1];
    private readonly float[] e = new float[11];
    private readonly StmRandom random;
    private float phase, frequency, noiseEnergy, pulseEnergy, nextSample;
    private int excitationPulseSampleIndex;

    /// <summary>Makes a synth with the voice's random generator.</summary>
    public LpcSpeechSynth(StmRandom random) => this.random = random;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        phase = 0.0f;
        frequency = 0.0125f;
        noiseEnergy = 0.0f;
        pulseEnergy = 0.0f;
        nextSample = 0.0f;
        excitationPulseSampleIndex = 0;
        Array.Clear(k);
        Array.Clear(s);
    }

    /// <summary>Renders samples at 8 kHz.</summary>
    public void Render(float prosodyAmount, float pitchShift, Span<float> excitation, Span<float> output)
    {
        const float baseF0 = DefaultF0 / 8000.0f;
        float d = frequency - baseF0;
        float f = (baseF0 + (d * prosodyAmount)) * pitchShift;
        f = StmDsp.Constrain(f, 0.0f, 0.5f);
        sbyte[] pulse = PlaitsTables.LpcExcitationPulse;
        float next = nextSample;
        for (int n = 0; n < output.Length; n++)
        {
            phase += f;
            float thisSample = next;
            next = 0.0f;
            if (phase >= 1.0f)
            {
                phase -= 1.0f;
                float resetTime = phase / f;
                int resetSample = (int)(32.0f * resetTime);
                float discontinuity = 0.0f;
                if (excitationPulseSampleIndex < pulse.Length)
                {
                    excitationPulseSampleIndex -= resetSample;
                    discontinuity = pulse[excitationPulseSampleIndex] / 128.0f * pulseEnergy;
                }

                thisSample += -discontinuity * Polyblep.ThisBlepSample(resetTime);
                next += -discontinuity * Polyblep.NextBlepSample(resetTime);
                excitationPulseSampleIndex = resetSample;
            }

            e[10] = random.GetSample() > 0 ? noiseEnergy : -noiseEnergy;
            if (excitationPulseSampleIndex < pulse.Length)
            {
                next += pulse[excitationPulseSampleIndex] / 128.0f * pulseEnergy;
                excitationPulseSampleIndex += 32;
            }

            e[10] += thisSample;
            e[10] *= 1.5f;
            for (int i = 9; i >= 0; i--) e[i] = e[i + 1] - (k[i] * s[i]);
            e[0] = StmDsp.Constrain(e[0], -2.0f, 2.0f);
            for (int i = 9; i >= 1; i--) s[i] = s[i - 1] + (k[i - 1] * e[i - 1]);
            s[0] = e[0];
            excitation[n] = e[10];
            output[n] = e[0];
        }

        nextSample = next;
    }

    /// <summary>Plays a frame of a list at a fractional position (interpolated or not).</summary>
    public void PlayFrame(LpcFrame[] frames, float frame, bool interpolate)
    {
        int integral = (int)frame;
        float fractional = frame - integral;
        if (!interpolate) fractional = 0.0f;
        // the source reads one past the last consonant here (with a blend of 0, so the value does not count); stay inside the list
        PlayFrame(frames[integral], frames[Math.Min(integral + 1, frames.Length - 1)], fractional);
    }

    private static float Blend(int scale, int a, int b, float blend)
    {
        float aF = (float)a / scale;
        float bF = (float)b / scale;
        return aF + ((bF - aF) * blend);
    }

    private void PlayFrame(LpcFrame f1, LpcFrame f2, float blend)
    {
        float frequency1 = f1.Period == 0 ? frequency : 1.0f / f1.Period;
        float frequency2 = f2.Period == 0 ? frequency : 1.0f / f2.Period;
        frequency = frequency1 + ((frequency2 - frequency1) * blend);
        float energy1 = f1.Energy / 256.0f;
        float energy2 = f2.Energy / 256.0f;
        float noiseEnergy1 = f1.Period == 0 ? energy1 : 0.0f;
        float noiseEnergy2 = f2.Period == 0 ? energy2 : 0.0f;
        noiseEnergy = noiseEnergy1 + ((noiseEnergy2 - noiseEnergy1) * blend);
        float pulseEnergy1 = f1.Period != 0 ? energy1 : 0;
        float pulseEnergy2 = f2.Period != 0 ? energy2 : 0;
        pulseEnergy = pulseEnergy1 + ((pulseEnergy2 - pulseEnergy1) * blend);
        k[0] = Blend(32768, f1.K0, f2.K0, blend);
        k[1] = Blend(32768, f1.K1, f2.K1, blend);
        k[2] = Blend(128, f1.K2, f2.K2, blend);
        k[3] = Blend(128, f1.K3, f2.K3, blend);
        k[4] = Blend(128, f1.K4, f2.K4, blend);
        k[5] = Blend(128, f1.K5, f2.K5, blend);
        k[6] = Blend(128, f1.K6, f2.K6, blend);
        k[7] = Blend(128, f1.K7, f2.K7, blend);
        k[8] = Blend(128, f1.K8, f2.K8, blend);
        k[9] = Blend(128, f1.K9, f2.K9, blend);
    }
}

/// <summary>The word banks: bit streams of LPC frames, decoded into frames and word boundaries when a bank is chosen.</summary>
internal sealed class LpcSpeechSynthWordBank
{
    private const int MaxWords = 32;
    private const int MaxFrames = 1024;

    private static readonly byte[] EnergyLut = [0x00, 0x02, 0x03, 0x04, 0x05, 0x07, 0x0a, 0x0f, 0x14, 0x20, 0x29, 0x39, 0x51, 0x72, 0xa1, 0xff];

    private static readonly byte[] PeriodLut =
    [
        0, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 45, 47, 49, 51, 53,
        54, 57, 59, 61, 63, 66, 69, 71, 73, 77, 79, 81, 85, 87, 92, 95, 99, 102, 106, 110, 115, 119, 123, 128, 133, 138, 143, 149, 154, 160,
    ];

    private static readonly short[] K0Lut =
    [
        -32064, -31872, -31808, -31680, -31552, -31424, -31232, -30848, -30592, -30336, -30016, -29696, -29376, -28928, -28480, -27968,
        -26368, -24256, -21632, -18368, -14528, -10048, -5184, 0, 5184, 10048, 14528, 18368, 21632, 24256, 26368, 27968,
    ];

    private static readonly short[] K1Lut =
    [
        -20992, -19328, -17536, -15552, -13440, -11200, -8768, -6272, -3712, -1088, 1536, 4160, 6720, 9216, 11584, 13824,
        15936, 17856, 19648, 21248, 22656, 24000, 25152, 26176, 27072, 27840, 28544, 29120, 29632, 30080, 30464, 32384,
    ];

    private static readonly sbyte[] K2Lut = [-110, -97, -83, -70, -56, -43, -29, -16, -2, 11, 25, 38, 52, 65, 79, 92];
    private static readonly sbyte[] K3Lut = [-82, -68, -54, -40, -26, -12, 1, 15, 29, 43, 57, 71, 85, 99, 113, 126];
    private static readonly sbyte[] K4Lut = [-82, -70, -59, -47, -35, -24, -12, -1, 11, 23, 34, 46, 57, 69, 81, 92];
    private static readonly sbyte[] K5Lut = [-64, -53, -42, -31, -20, -9, 3, 14, 25, 36, 47, 58, 69, 80, 91, 102];
    private static readonly sbyte[] K6Lut = [-77, -65, -53, -41, -29, -17, -5, 7, 19, 31, 43, 55, 67, 79, 90, 102];
    private static readonly sbyte[] K7Lut = [-64, -40, -16, 7, 31, 55, 79, 102];
    private static readonly sbyte[] K8Lut = [-64, -44, -24, -4, 16, 37, 57, 77];
    private static readonly sbyte[] K9Lut = [-51, -33, -15, 4, 22, 32, 59, 77];

    private readonly int[] wordBoundaries = new int[MaxWords];
    private int loadedBank;
    private int numWords;

    /// <summary>Gets the decoded frames.</summary>
    public LpcFrame[] Frames { get; } = new LpcFrame[MaxFrames];

    /// <summary>Gets the number of decoded frames.</summary>
    public int NumFrames { get; private set; }

    /// <summary>Forgets the loaded bank.</summary>
    public void Reset()
    {
        loadedBank = -1;
        NumFrames = 0;
        numWords = 0;
        Array.Clear(wordBoundaries);
    }

    /// <summary>The first and last frame of the word at an address 0..1, or -1 and -1 without words.</summary>
    public void GetWordBoundaries(float address, out int start, out int end)
    {
        if (numWords == 0)
        {
            start = end = -1;
            return;
        }

        int word = (int)(address * numWords);
        if (word >= numWords) word = numWords - 1;
        start = wordBoundaries[word];
        end = wordBoundaries[word + 1] - 1;
    }

    /// <summary>Decodes a bank; false when it is already loaded or does not exist.</summary>
    public bool Load(int bank)
    {
        if (bank == loadedBank || bank >= PlaitsTables.LpcWordBanks.Length) return false;
        NumFrames = 0;
        numWords = 0;
        byte[] data = PlaitsTables.LpcWordBanks[bank];
        int at = 0;
        while (at < data.Length)
        {
            wordBoundaries[numWords] = NumFrames;
            at += LoadNextWord(data, at);
            ++numWords;
        }

        wordBoundaries[numWords] = NumFrames;
        loadedBank = bank;
        return true;
    }

    private int LoadNextWord(byte[] data, int start)
    {
        BitStream bits = new(data, start);
        byte energy = 0, period = 0;
        short k0 = 0, k1 = 0;
        sbyte k2 = 0, k3 = 0, k4 = 0, k5 = 0, k6 = 0, k7 = 0, k8 = 0, k9 = 0;
        while (true)
        {
            int e = bits.GetBits(4);
            if (e == 0)
            {
                energy = 0;
            }
            else if (e == 0xf)
            {
                bits.Flush();
                break;
            }
            else
            {
                energy = EnergyLut[e];
                bool repeat = bits.GetBits(1) != 0;
                period = PeriodLut[bits.GetBits(6)];
                if (!repeat)
                {
                    k0 = K0Lut[bits.GetBits(5)];
                    k1 = K1Lut[bits.GetBits(5)];
                    k2 = K2Lut[bits.GetBits(4)];
                    k3 = K3Lut[bits.GetBits(4)];
                    if (period != 0)
                    {
                        k4 = K4Lut[bits.GetBits(4)];
                        k5 = K5Lut[bits.GetBits(4)];
                        k6 = K6Lut[bits.GetBits(4)];
                        k7 = K7Lut[bits.GetBits(3)];
                        k8 = K8Lut[bits.GetBits(3)];
                        k9 = K9Lut[bits.GetBits(3)];
                    }
                }
            }

            Frames[NumFrames++] = new LpcFrame(energy, period, k0, k1, k2, k3, k4, k5, k6, k7, k8, k9);
        }

        return bits.Position - start;
    }

    /// <summary>Reads bits from bytes whose bit order is reversed.</summary>
    private sealed class BitStream(byte[] data, int position)
    {
        private int available;
        private int bits;

        public int Position => position;

        public void Flush()
        {
            while (available != 0) GetBits(1);
        }

        public byte GetBits(int numBits)
        {
            int shift = numBits;
            if (numBits > available)
            {
                bits = (bits << available) & 0xffff;
                shift -= available;
                bits |= Reverse(data[position++]);
                available += 8;
            }

            bits = (bits << shift) & 0xffff;
            byte result = (byte)(bits >> 8);
            bits &= 0xff;
            available -= numBits;
            return result;
        }

        private static byte Reverse(byte b)
        {
            int x = b;
            x = ((x >> 4) | (x << 4)) & 0xff;
            x = ((x & 0xcc) >> 2) | ((x & 0x33) << 2);
            x = ((x & 0xaa) >> 1) | ((x & 0x55) << 1);
            return (byte)x;
        }
    }
}

/// <summary>Feeds frames (a vowel scan, a consonant, or a word) to the LPC synth and resamples its 8 kHz output.</summary>
internal sealed class LpcSpeechSynthController
{
    private const int NumVowels = 5;
    private const int NumConsonants = 10;
    private const float FramesPerSecond = 40.0f;

    private static readonly LpcFrame[] Phonemes =
    [
        new(192, 80, -18368, 11584, 52, 29, 23, 14, -17, 79, 37, 4),
        new(192, 80, -14528, 1536, 38, 29, 11, 14, -41, 79, 57, 4),
        new(192, 80, 14528, 9216, 25, -54, -70, 36, 19, 79, 57, 22),
        new(192, 80, -14528, -13440, 38, 57, 57, 14, -53, 7, 37, 77),
        new(192, 80, -26368, 4160, 11, 15, -1, 36, -41, 31, 77, 22),
        new(15, 0, 5184, 9216, -29, -12, 0, 0, 0, 0, 0, 0),
        new(10, 0, 27968, 17856, 25, 43, -24, -20, -53, 55, -4, -51),
        new(128, 160, 14528, -3712, -43, -26, -24, -20, -53, 55, -4, -51),
        new(128, 160, 10048, 11584, -16, 15, 0, 0, 0, 0, 0, 0),
        new(224, 100, 18368, -13440, -97, -26, -12, -53, -41, 7, 57, 32),
        new(192, 80, -10048, 9216, -70, 15, 34, -20, -17, 31, -24, 22),
        new(96, 160, -18368, 17856, -29, -12, -35, 3, -5, 7, 37, 22),
        new(64, 80, -21632, -6272, -83, 29, 57, 3, -5, 7, 16, 32),
        new(192, 80, 0, -1088, 11, -26, -24, -9, -5, 55, 37, 22),
        new(64, 80, 21632, -17536, -97, 85, 57, -20, -17, 31, -4, 59),
    ];

    private readonly LpcSpeechSynth synth;
    private readonly LpcSpeechSynthWordBank wordBank;
    private readonly float[] sample = new float[2];
    private readonly float[] nextSample = new float[2];
    private readonly float[] newSample = new float[2];
    private float clockPhase;
    private float gainState;
    private int playbackFrame;
    private int lastPlaybackFrame;
    private int remainingFrameSamples;

    /// <summary>Makes a controller for a word bank.</summary>
    public LpcSpeechSynthController(LpcSpeechSynthWordBank wordBank, StmRandom random)
    {
        this.wordBank = wordBank;
        synth = new LpcSpeechSynth(random);
    }

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        clockPhase = 0.0f;
        playbackFrame = -1;
        lastPlaybackFrame = -1;
        remainingFrameSamples = 0;
        Array.Clear(sample);
        Array.Clear(nextSample);
        gainState = 0.0f;
        synth.Init();
    }

    /// <summary>Renders a block.</summary>
    public void Render(
        bool freeRunning, bool trigger, int bank, float frequency, float prosodyAmount, float speed, float address, float formantShift, float gain,
        Span<float> excitation, Span<float> output)
    {
        int size = output.Length;
        float rateRatio = Units.SemitonesToRatio((formantShift - 0.5f) * 36.0f);
        float rate = rateRatio / 6.0f;

        // all utterances are normalised to an average f0 of 100 Hz
        float pitchShift = frequency / (rateRatio * LpcSpeechSynth.DefaultF0 / PlaitsDsp.CorrectedSampleRate);
        float formantStretch = formantShift < 0.4f ? (formantShift - 0.4f) * -45.0f : formantShift > 0.6f ? (formantShift - 0.6f) * -45.0f : 0.0f;
        float timeStretch = Units.SemitonesToRatio((-speed * 24.0f) + formantStretch);
        if (bank != -1 && wordBank.Load(bank))
        {
            playbackFrame = -1;
            lastPlaybackFrame = -1;
        }

        int numFrames = bank == -1 ? NumVowels : wordBank.NumFrames;
        LpcFrame[] frames = bank == -1 ? Phonemes : wordBank.Frames;
        if (trigger)
        {
            if (bank == -1)
            {
                // a pseudo-random consonant, for the duration of a frame
                int r = (int)((address + (3.0f * formantShift) + (7.0f * frequency)) * 8.0f);
                playbackFrame = r % NumConsonants;
                playbackFrame += NumVowels;
                lastPlaybackFrame = playbackFrame + 1;
            }
            else
            {
                wordBank.GetWordBoundaries(address, out playbackFrame, out lastPlaybackFrame);
            }

            remainingFrameSamples = 0;
        }

        if (playbackFrame == -1 && remainingFrameSamples == 0)
        {
            synth.PlayFrame(frames, address * (numFrames - 1.0001f), true);
        }
        else
        {
            if (remainingFrameSamples == 0)
            {
                synth.PlayFrame(frames, playbackFrame, false);
                remainingFrameSamples = (int)(PlaitsDsp.SampleRate / FramesPerSecond * timeStretch);
                ++playbackFrame;
                if (playbackFrame >= lastPlaybackFrame)
                {
                    bool backToScanMode = bank == -1 || freeRunning;
                    playbackFrame = backToScanMode ? -1 : lastPlaybackFrame;
                }
            }

            remainingFrameSamples -= Math.Min(size, remainingFrameSamples);
        }

        ParameterInterpolator gainModulation = new(ref gainState, gain, size);
        for (int n = 0; n < size; n++)
        {
            float this0 = nextSample[0], this1 = nextSample[1];
            nextSample[0] = nextSample[1] = 0.0f;
            clockPhase += rate;
            if (clockPhase >= 1.0f)
            {
                clockPhase -= 1.0f;
                float resetTime = clockPhase / rate;
                synth.Render(prosodyAmount, pitchShift, newSample.AsSpan(0, 1), newSample.AsSpan(1, 1));
                float discontinuity0 = newSample[0] - sample[0];
                float discontinuity1 = newSample[1] - sample[1];
                this0 += discontinuity0 * Polyblep.ThisBlepSample(resetTime);
                nextSample[0] += discontinuity0 * Polyblep.NextBlepSample(resetTime);
                this1 += discontinuity1 * Polyblep.ThisBlepSample(resetTime);
                nextSample[1] += discontinuity1 * Polyblep.NextBlepSample(resetTime);
                sample[0] = newSample[0];
                sample[1] = newSample[1];
            }

            nextSample[0] += sample[0];
            nextSample[1] += sample[1];
            float g = gainModulation.Next();
            excitation[n] = this0 * g;
            output[n] = this1 * g;
        }
    }
}
