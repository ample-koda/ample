using System.Globalization;

namespace Ample.Tracker.Playing;

/// <summary>The bits of numbers, for a saved state: a word of a state is a whole number below 2^53, so a double takes two.</summary>
internal static class Bits
{
    //js: const wide = new Float64Array(1), halves = new Uint32Array(wide.buffer), single = new Float32Array(1), whole = new Uint32Array(single.buffer);
    //js: wide[0] = 1;
    //js: const top = halves[1] !== 0 ? 1 : 0;
    //js: export const bitsHigh = (value) => { wide[0] = value; return halves[top]; };
    //js: export const bitsLow = (value) => { wide[0] = value; return halves[1 - top]; };
    //js: export const bitsJoin = (high, low) => { halves[top] = high; halves[1 - top] = low; return wide[0]; };
    //js: export const bitsOfFloat = (value) => { single[0] = value; return whole[0]; };
    //js: export const bitsToFloat = (bits) => { whole[0] = bits; return single[0]; };
    //js: export const bitsOfHex = (text, at) => Number.parseInt(text.slice(at, at + 8), 16);
    //js: export function bitsSum(words, count) {
    //js:   let sum = 2166136261 | 0;
    //js:   for (let i = 0; i < count; i++) {
    //js:     sum = Math.imul(sum ^ (words[i] | 0), 16777619);
    //js:     sum = Math.imul(sum ^ (Math.floor(words[i] / 4294967296) | 0), 16777619);
    //js:   }
    //js:   return sum >>> 0;
    //js: }
    //js-skip
    /// <summary>The high 32 bits of a double, 0 to 2^32 - 1.</summary>
    internal static long High(double value) => (uint)(BitConverter.DoubleToInt64Bits(value) >> 32);

    //js-skip
    /// <summary>The low 32 bits.</summary>
    internal static long Low(double value) => (uint)BitConverter.DoubleToInt64Bits(value);

    //js-skip
    /// <summary>The double of two halves.</summary>
    internal static double Join(long high, long low) => BitConverter.Int64BitsToDouble((high << 32) | low);

    //js-skip
    /// <summary>The 32 bits of a float.</summary>
    internal static long OfFloat(float value) => (uint)BitConverter.SingleToInt32Bits(value);

    //js-skip
    /// <summary>The float of 32 bits.</summary>
    internal static float ToFloat(long bits) => BitConverter.Int32BitsToSingle((int)(uint)bits);

    //js-skip
    /// <summary>A number of 32 bits as text of eight hex digits.</summary>
    internal static long OfHex(string text, int at) => uint.Parse(text.AsSpan(at, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    //js-skip
    /// <summary>A sum over the words of a state, which a damaged one does not have.</summary>
    internal static long Sum(long[] words, int count)
    {
        uint sum = 2166136261;
        for (int i = 0; i < count; i++)
        {
            sum = unchecked((sum ^ (uint)words[i]) * 16777619);
            sum = unchecked((sum ^ (uint)(words[i] >> 32)) * 16777619);
        }

        return sum;
    }
}
