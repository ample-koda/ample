// Ported to C# for AMPLE from the Synthesis ToolKit in C++ (STK), https://github.com/thestk/stk, commit 6aacd35: Phonemes.h, Phonemes.cpp.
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

/// <summary>Phonemes: the 32 phonemes of STK (names, voiced and noise gains, four formants of frequency, radius and gain in dB).</summary>
internal static class StkPhonemes
{
    /// <summary>The names, in STK's order.</summary>
    public static readonly string[] Names =
    [
        "eee", "ihh", "ehh", "aaa", "ahh", "aww", "ohh", "uhh",
        "uuu", "ooo", "rrr", "lll", "mmm", "nnn", "nng", "ngg",
        "fff", "sss", "thh", "shh", "xxx", "hee", "hoo", "hah",
        "bbb", "ddd", "jjj", "ggg", "vvv", "zzz", "thz", "zhh",
    ];

    // voiced gain, noise gain
    private static readonly double[] Gains =
    [
        1.0, 0.0, 1.0, 0.0, 1.0, 0.0, 1.0, 0.0,
        1.0, 0.0, 1.0, 0.0, 1.0, 0.0, 1.0, 0.0,
        1.0, 0.0, 1.0, 0.0, 1.0, 0.0, 1.0, 0.0,
        1.0, 0.0, 1.0, 0.0, 1.0, 0.0, 1.0, 0.0,
        0.0, 0.7, 0.0, 0.7, 0.0, 0.7, 0.0, 0.7,
        0.0, 0.7, 0.0, 0.1, 0.0, 0.1, 0.0, 0.1,
        1.0, 0.1, 1.0, 0.1, 1.0, 0.1, 1.0, 0.1,
        1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0,
    ];

    // per phoneme, per formant: frequency, radius, gain (dB)
    private static readonly double[] Parameters =
    [
        273.0, 0.996, 10.0, 2086.0, 0.945, -16.0, 2754.0, 0.979, -12.0, 3270.0, 0.440, -17.0,
        385.0, 0.987, 10.0, 2056.0, 0.930, -20.0, 2587.0, 0.890, -20.0, 3150.0, 0.400, -20.0,
        515.0, 0.977, 10.0, 1805.0, 0.810, -10.0, 2526.0, 0.875, -10.0, 3103.0, 0.400, -13.0,
        773.0, 0.950, 10.0, 1676.0, 0.830, -6.0, 2380.0, 0.880, -20.0, 3027.0, 0.600, -20.0,
        770.0, 0.950, 0.0, 1153.0, 0.970, -9.0, 2450.0, 0.780, -29.0, 3140.0, 0.800, -39.0,
        637.0, 0.910, 0.0, 895.0, 0.900, -3.0, 2556.0, 0.950, -17.0, 3070.0, 0.910, -20.0,
        637.0, 0.910, 0.0, 895.0, 0.900, -3.0, 2556.0, 0.950, -17.0, 3070.0, 0.910, -20.0,
        561.0, 0.965, 0.0, 1084.0, 0.930, -10.0, 2541.0, 0.930, -15.0, 3345.0, 0.900, -20.0,
        515.0, 0.976, 0.0, 1031.0, 0.950, -3.0, 2572.0, 0.960, -11.0, 3345.0, 0.960, -20.0,
        349.0, 0.986, -10.0, 918.0, 0.940, -20.0, 2350.0, 0.960, -27.0, 2731.0, 0.950, -33.0,
        394.0, 0.959, -10.0, 1297.0, 0.780, -16.0, 1441.0, 0.980, -16.0, 2754.0, 0.950, -40.0,
        462.0, 0.990, 5.0, 1200.0, 0.640, -10.0, 2500.0, 0.200, -20.0, 3000.0, 0.100, -30.0,
        265.0, 0.987, -10.0, 1176.0, 0.940, -22.0, 2352.0, 0.970, -20.0, 3277.0, 0.940, -31.0,
        204.0, 0.980, -10.0, 1570.0, 0.940, -15.0, 2481.0, 0.980, -12.0, 3133.0, 0.800, -30.0,
        204.0, 0.980, -10.0, 1570.0, 0.940, -15.0, 2481.0, 0.980, -12.0, 3133.0, 0.800, -30.0,
        204.0, 0.980, -10.0, 1570.0, 0.940, -15.0, 2481.0, 0.980, -12.0, 3133.0, 0.800, -30.0,
        1000.0, 0.300, 0.0, 2800.0, 0.860, -10.0, 7425.0, 0.740, 0.0, 8140.0, 0.860, 0.0,
        0.0, 0.000, 0.0, 2000.0, 0.700, -15.0, 5257.0, 0.750, -3.0, 7171.0, 0.840, 0.0,
        100.0, 0.900, 0.0, 4000.0, 0.500, -20.0, 5500.0, 0.500, -15.0, 8000.0, 0.400, -20.0,
        2693.0, 0.940, 0.0, 4000.0, 0.720, -10.0, 6123.0, 0.870, -10.0, 7755.0, 0.750, -18.0,
        1000.0, 0.300, -10.0, 2800.0, 0.860, -10.0, 7425.0, 0.740, 0.0, 8140.0, 0.860, 0.0,
        273.0, 0.996, -40.0, 2086.0, 0.945, -16.0, 2754.0, 0.979, -12.0, 3270.0, 0.440, -17.0,
        349.0, 0.986, -40.0, 918.0, 0.940, -10.0, 2350.0, 0.960, -17.0, 2731.0, 0.950, -23.0,
        770.0, 0.950, -40.0, 1153.0, 0.970, -3.0, 2450.0, 0.780, -20.0, 3140.0, 0.800, -32.0,
        2000.0, 0.700, -20.0, 5257.0, 0.750, -15.0, 7171.0, 0.840, -3.0, 9000.0, 0.900, 0.0,
        100.0, 0.900, 0.0, 4000.0, 0.500, -20.0, 5500.0, 0.500, -15.0, 8000.0, 0.400, -20.0,
        2693.0, 0.940, 0.0, 4000.0, 0.720, -10.0, 6123.0, 0.870, -10.0, 7755.0, 0.750, -18.0,
        2693.0, 0.940, 0.0, 4000.0, 0.720, -10.0, 6123.0, 0.870, -10.0, 7755.0, 0.750, -18.0,
        2000.0, 0.700, -20.0, 5257.0, 0.750, -15.0, 7171.0, 0.840, -3.0, 9000.0, 0.900, 0.0,
        100.0, 0.900, 0.0, 4000.0, 0.500, -20.0, 5500.0, 0.500, -15.0, 8000.0, 0.400, -20.0,
        2693.0, 0.940, 0.0, 4000.0, 0.720, -10.0, 6123.0, 0.870, -10.0, 7755.0, 0.750, -18.0,
        2693.0, 0.940, 0.0, 4000.0, 0.720, -10.0, 6123.0, 0.870, -10.0, 7755.0, 0.750, -18.0,
    ];

    public static double VoiceGain(int index) => Gains[index * 2];

    public static double NoiseGain(int index) => Gains[(index * 2) + 1];

    public static double FormantFrequency(int index, int partial) => Parameters[(index * 12) + (partial * 3)];

    public static double FormantRadius(int index, int partial) => Parameters[(index * 12) + (partial * 3) + 1];

    public static double FormantGain(int index, int partial) => Parameters[(index * 12) + (partial * 3) + 2];
}
