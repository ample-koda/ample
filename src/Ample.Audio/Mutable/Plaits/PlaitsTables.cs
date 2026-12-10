// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/resources.h, plaits/resources.cc, plaits/dsp/speech/lpc_speech_synth_words.cc.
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

using System.Reflection;

namespace Ample.Audio.Mutable.Plaits;

/// <summary>
/// The tables of plaits/resources.cc and the LPC word banks, converted by <c>tools/gen-mutable-tables.mjs</c> into the embedded
/// <c>PlaitsTables.bin</c> (the values unchanged; floats rounded from the C literals as the C++ compiler does).
/// </summary>
internal static class PlaitsTables
{
    private static readonly Dictionary<string, Array> All = Load();

    /// <summary>lut_sine: 5/4 of a sine period in 640 steps (plus one).</summary>
    public static readonly float[] Sine = F("lut_sine");

    /// <summary>lut_fm_frequency_quantizer: the ratios of the 2-op FM engine.</summary>
    public static readonly float[] FmFrequencyQuantizer = F("lut_fm_frequency_quantizer");

    /// <summary>lut_fold.</summary>
    public static readonly float[] Fold = F("lut_fold");

    /// <summary>lut_fold_2.</summary>
    public static readonly float[] Fold2 = F("lut_fold_2");

    /// <summary>lut_stiffness.</summary>
    public static readonly float[] Stiffness = F("lut_stiffness");

    /// <summary>lut_svf_shift: the delay compensation of the string damping filter.</summary>
    public static readonly float[] SvfShift = F("lut_svf_shift");

    /// <summary>lut_4x_downsampler_fir.</summary>
    public static readonly float[] Downsampler4xFir = F("lut_4x_downsampler_fir");

    /// <summary>lut_lpc_excitation_pulse.</summary>
    public static readonly sbyte[] LpcExcitationPulse = (sbyte[])All["lut_lpc_excitation_pulse"];

    /// <summary>The waveshaper tables in the order of lookup_table_i16_table (the last one twice, as the source's sentinel).</summary>
    public static readonly short[][] Waveshapers =
    [
        S("lut_ws_inverse_tan"), S("lut_ws_inverse_sin"), S("lut_ws_linear"), S("lut_ws_bump"), S("lut_ws_double_bump"), S("lut_ws_double_bump"),
    ];

    /// <summary>wav_integrated_waves: the wavetables.</summary>
    public static readonly short[] IntegratedWaves = S("wav_integrated_waves");

    /// <summary>The three banks of 32 DX7 voices (fm_patches_table).</summary>
    public static readonly byte[][] FmPatches = [B("syx_bank_0"), B("syx_bank_1"), B("syx_bank_2")];

    /// <summary>The five LPC word banks.</summary>
    public static readonly byte[][] LpcWordBanks = [B("bank_0"), B("bank_1"), B("bank_2"), B("bank_3"), B("bank_4")];

    private static float[] F(string name) => (float[])All[name];

    private static short[] S(string name) => (short[])All[name];

    private static byte[] B(string name) => (byte[])All[name];

    private static Dictionary<string, Array> Load()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PlaitsTables.bin")!;
        using BinaryReader reader = new(stream);
        if (new string(reader.ReadChars(4)) != "MUTB") throw new InvalidDataException("PlaitsTables.bin: not a table file");
        int count = reader.ReadInt32();
        Dictionary<string, Array> tables = new(StringComparer.Ordinal);
        for (int t = 0; t < count; t++)
        {
            string name = new(reader.ReadChars(reader.ReadByte()));
            byte type = reader.ReadByte();
            int length = reader.ReadInt32();
            Array values = type switch
            {
                0 => Read(length, reader.ReadSingle),
                1 => reader.ReadBytes(length),
                2 => Read(length, reader.ReadInt16),
                3 => Read(length, reader.ReadSByte),
                4 => Read(length, reader.ReadUInt16),
                _ => Read(length, reader.ReadInt32),
            };
            tables[name] = values;
        }

        return tables;
    }

    private static T[] Read<T>(int length, Func<T> read)
    {
        T[] values = new T[length];
        for (int i = 0; i < length; i++) values[i] = read();
        return values;
    }
}
