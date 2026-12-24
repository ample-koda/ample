using System.Buffers.Binary;

namespace Ample.Tracker.Playing;

/// <summary>Numbers in the state of a plugin, which are written with the low byte first.</summary>
internal static class DataWords
{
    //js-import: int32BitsToSingle base.mjs
    //js: export function dataWordsInt(data, at) {
    //js:   return data[at] | (data[at + 1] << 8) | (data[at + 2] << 16) | (data[at + 3] << 24);
    //js: }
    //js:
    //js: export function dataWordsFloat(data, at) {
    //js:   return int32BitsToSingle(dataWordsInt(data, at));
    //js: }
    //js-skip
    internal static int Int(byte[] data, int at) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at, 4));

    //js-skip
    internal static double Float(byte[] data, int at) => BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(at, 4));

    /// <summary>A number with its high byte first.</summary>
    internal static int Big(byte[] data, int at) => (data[at] << 24) | (data[at + 1] << 16) | (data[at + 2] << 8) | data[at + 3];

    /// <summary>Writes a number, low byte first.</summary>
    internal static void Put(byte[] data, int at, int value)
    {
        data[at] = (byte)(value & 255);
        data[at + 1] = (byte)((value >> 8) & 255);
        data[at + 2] = (byte)((value >> 16) & 255);
        data[at + 3] = (byte)((value >> 24) & 255);
    }
}
