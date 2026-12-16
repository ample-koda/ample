using System.Buffers.Binary;
using System.Text;

namespace Ample.Audio.Engine;

/// <summary>
/// Reads a WAV file at full depth for the float path of import-audio (ample 3): PCM of 16, 24 or 32 bits and 32-bit float, one or two channels, also the
/// extensible header. A 24-bit sample is divided by 8388608, a 16-bit by 32768, a 32-bit integer by 2147483648, so every depth lands on the same scale as a float
/// take. JavaScript twin: <c>web/lib/float-wav.mjs</c>.
/// </summary>
internal static class FloatWavReader
{
    /// <summary>Reads a WAV file, or gives null when it is not a WAV this reader handles (the 16-bit path then reads it).</summary>
    /// <param name="wav">The file.</param>
    /// <returns>The channels (the second is null for a mono file), the sample rate and the bits per sample of the file.</returns>
    internal static (float[] Left, float[]? Right, int Rate, int Bits)? Read(byte[] wav)
    {
        if (wav.Length < 44 || Encoding.ASCII.GetString(wav, 0, 4) != "RIFF" || Encoding.ASCII.GetString(wav, 8, 4) != "WAVE") return null;
        long at = 12;
        int format = 0, channels = 0, rate = 0, bits = 0, dataAt = -1, dataLength = 0;
        while (at + 8 <= wav.Length)
        {
            string id = Encoding.ASCII.GetString(wav, (int)at, 4);
            int size = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan((int)at + 4));
            if (size < 0) return null;
            if (id == "fmt " && at + 8 + 16 <= wav.Length)
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan((int)at + 8));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan((int)at + 10));
                rate = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan((int)at + 12));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan((int)at + 22));
                // the sub-format of the extensible header, only when the chunk holds it
                if (format == 0xFFFE && size >= 26 && at + 8 + 26 <= wav.Length)
                {
                    format = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan((int)at + 8 + 24));
                }
            }
            else if (id == "data")
            {
                dataAt = (int)at + 8;
                dataLength = (int)Math.Min(size, wav.Length - dataAt);
                break;
            }

            at += 8L + size + (size & 1);
        }

        bool isFloat = format == 3 && bits == 32, isPcm = format == 1 && bits is 16 or 24 or 32;
        if (dataAt < 0 || channels is < 1 or > 2 || rate <= 0 || (!isFloat && !isPcm)) return null;
        int width = bits / 8, frames = dataLength / (width * channels);
        float[] left = new float[frames], right = channels == 2 ? new float[frames] : [];
        for (int i = 0; i < frames; i++)
        {
            for (int c = 0; c < channels; c++)
            {
                int p = dataAt + (((i * channels) + c) * width);
                float v = bits switch
                {
                    16 => BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(p)) / 32768f,
                    24 => (((wav[p + 2] << 24) | (wav[p + 1] << 16) | (wav[p] << 8)) >> 8) / 8388608f,
                    _ when isFloat => BinaryPrimitives.ReadSingleLittleEndian(wav.AsSpan(p)),
                    _ => BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(p)) / 2147483648f,
                };
                (c == 0 ? left : right)[i] = v;
            }
        }

        return (left, channels == 2 ? right : null, rate, isFloat ? 33 : bits);
    }
}
