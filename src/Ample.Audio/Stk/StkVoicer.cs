// Ported to C# for AMPLE from the Synthesis ToolKit in C++ (STK), https://github.com/thestk/stk, commit 6aacd35:
// Voicer.h, Voicer.cpp.
// A modification; see THIRD-PARTY-NOTICES.md.
//
// The Synthesis ToolKit in C++ (STK)
// Copyright (c) 1995-2023 Perry R. Cook and Gary P. Scavone
//
// Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files
// (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge,
// publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so,
// subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.
//
// Any person wishing to distribute modifications to the Software is asked to send the modifications to the original developer so that
// they can be incorporated into the canonical version. This is, however, not a binding provision of this license.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
// MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR
// ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH
// THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

namespace Ample.Audio.Stk;

/// <summary>The notes of a physical model: a Voicer, or an instrument that hands notes to its own strings (STK Guitar).</summary>
internal interface IStkPoly
{
    int Count { get; }

    /// <summary>Starts a note (velocity 0..128) at a frequency and returns its tag.</summary>
    long NoteOn(double noteNumber, double frequency, double amplitude);

    /// <summary>Starts a note (velocity 0..128) at the frequency of its number and returns its tag.</summary>
    long NoteOn(double noteNumber, double amplitude);

    /// <summary>Ends the note of a tag (velocity 0..128); a tag no voice plays any more is ignored.</summary>
    void NoteOff(long tag, double amplitude);

    /// <summary>Gets whether a voice holds a note that has not been released.</summary>
    bool IsHeld(int voice);

    /// <summary>Gets the instrument of a voice, or null when the voices are not instruments of their own.</summary>
    IStkInstrument? Voice(int voice);

    /// <summary>Gets the tag of the note a voice plays.</summary>
    long Tag(int voice);

    double Tick();
}

/// <summary>
/// Voicer: hands each note to a free voice, or takes the one that was given its note longest ago; after a note-off a voice is still
/// computed for the mute time (0.2 s), then it is free and silent.
/// </summary>
internal sealed class StkVoicer : IStkPoly
{
    private readonly IStkInstrument[] instruments;
    private readonly long[] tags;
    private readonly double[] noteNumbers;
    private readonly int[] sounding;
    private readonly int muteTime;
    private long nextTag = 23456;

    public StkVoicer(IStkInstrument[] instruments, int sampleRate, double decayTime = 0.2)
    {
        this.instruments = instruments;
        tags = new long[instruments.Length];
        noteNumbers = new double[instruments.Length];
        sounding = new int[instruments.Length];
        Array.Fill(noteNumbers, -1);
        muteTime = (int)(decayTime * sampleRate);
    }

    /// <summary>The frequency of a note number as Voicer computes it: 220 x 2^((note - 57) / 12).</summary>
    public static double Frequency(double noteNumber) => 220.0 * StkMath.Pow(2.0, (noteNumber - 57.0) / 12.0);

    /// <summary>Gets whether a voice is computed (sounding, or in its mute time).</summary>
    public bool IsSounding(int voice) => sounding[voice] != 0;

    /// <summary>Gets whether a voice holds a note that has not been released.</summary>
    public bool IsHeld(int voice) => sounding[voice] > 0;

    /// <summary>Gets the instrument of a voice.</summary>
    public IStkInstrument Voice(int voice) => instruments[voice];

    public int Count => instruments.Length;

    /// <summary>Gets the tag of the note a voice plays.</summary>
    public long Tag(int voice) => tags[voice];

    /// <summary>Starts a note (velocity 0..128) and returns its tag.</summary>
    public long NoteOn(double noteNumber, double amplitude) => NoteOn(noteNumber, Frequency(noteNumber), amplitude);

    /// <summary>Starts a note at a given frequency (the note number is kept for <see cref="NoteOff(double, double)"/>).</summary>
    public long NoteOn(double noteNumber, double frequency, double amplitude)
    {
        int voice = -1;
        for (int i = 0; i < instruments.Length; i++)
        {
            if (noteNumbers[i] < 0)
            {
                voice = i;
                break;
            }
        }

        if (voice < 0)
        {
            for (int i = 0; i < instruments.Length; i++)
            {
                if (voice == -1 || tags[i] < tags[voice]) voice = i;
            }
        }

        if (voice < 0) return -1;
        tags[voice] = nextTag++;
        noteNumbers[voice] = noteNumber;
        instruments[voice].NoteOn(frequency, amplitude * StkMath.OneOver128);
        sounding[voice] = 1;
        return tags[voice];
    }

    public void NoteOff(double noteNumber, double amplitude)
    {
        for (int i = 0; i < instruments.Length; i++)
        {
            if (noteNumbers[i] == noteNumber)
            {
                instruments[i].NoteOff(amplitude * StkMath.OneOver128);
                sounding[i] = -muteTime;
            }
        }
    }

    public void NoteOff(long tag, double amplitude)
    {
        for (int i = 0; i < instruments.Length; i++)
        {
            if (tags[i] == tag)
            {
                instruments[i].NoteOff(amplitude * StkMath.OneOver128);
                sounding[i] = -muteTime;
                break;
            }
        }
    }

    public void ControlChange(int number, double value)
    {
        foreach (IStkInstrument instrument in instruments) instrument.ControlChange(number, value);
    }

    public double Tick()
    {
        double sum = 0.0;
        for (int i = 0; i < instruments.Length; i++)
        {
            if (sounding[i] != 0) sum += instruments[i].Tick();
            if (sounding[i] < 0) sounding[i]++;
            if (sounding[i] == 0) noteNumbers[i] = -1;
        }

        return sum;
    }
}
