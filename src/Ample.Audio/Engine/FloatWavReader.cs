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
        if (HeadOf(wav) is not { Unfinished: false } head) return null;
        (int channels, int bits) = (head.Channels, head.Bits);
        if (channels is < 1 or > 2 || head.Rate <= 0 || (!head.IsFloat && !(head.Format == 1 && bits is 16 or 24 or 32))) return null;
        int width = bits / 8, frames = head.DataLength / (width * channels);
        float[] left = new float[frames], right = channels == 2 ? new float[frames] : [];
        for (int i = 0; i < frames; i++)
        {
            for (int c = 0; c < channels; c++) (c == 0 ? left : right)[i] = Sample(wav, head.DataAt + (((i * channels) + c) * width), bits, head.IsFloat);
        }

        return (left, channels == 2 ? right : null, head.Rate, head.IsFloat ? 33 : bits);
    }

    /// <summary>One sample of a WAV on the scale of a float take.</summary>
    /// <param name="wav">The file.</param>
    /// <param name="p">The place of its first byte.</param>
    /// <param name="bits">The bits of a sample: 8, 16, 24 or 32.</param>
    /// <param name="isFloat">Whether 32 bits are a float.</param>
    /// <returns>The sample.</returns>
    internal static float Sample(byte[] wav, int p, int bits, bool isFloat) => bits switch
    {
        8 => (wav[p] - 128) / 128f,
        16 => BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(p)) / 32768f,
        24 => (((wav[p + 2] << 24) | (wav[p + 1] << 16) | (wav[p] << 8)) >> 8) / 8388608f,
        _ when isFloat => BinaryPrimitives.ReadSingleLittleEndian(wav.AsSpan(p)),
        _ => BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(p)) / 2147483648f,
    };

    /// <summary>What the head of a WAV says.</summary>
    /// <param name="Format">The format: 1 for whole numbers, 3 for floats (of an extensible header the one inside it).</param>
    /// <param name="Channels">The channels.</param>
    /// <param name="Rate">The sample rate.</param>
    /// <param name="Bits">The bits of a sample.</param>
    /// <param name="DataAt">Where the samples begin.</param>
    /// <param name="DataLength">Their bytes, as far as the file goes.</param>
    /// <param name="Unfinished">Whether the file gives no length of its samples (a program that wrote it as a stream): they go on to the end of the file.</param>
    internal readonly record struct Head(int Format, int Channels, int Rate, int Bits, int DataAt, int DataLength, bool Unfinished)
    {
        /// <summary>Gets a value indicating whether the samples are floats of 32 bits.</summary>
        public bool IsFloat => Format == 3 && Bits == 32;
    }

    /// <summary>Reads the head of a WAV file, without a word about what can be played.</summary>
    /// <param name="wav">The file.</param>
    /// <returns>The head, or null when it is not a WAV with samples.</returns>
    internal static Head? HeadOf(byte[] wav)
    {
        if (wav.Length < 44 || Encoding.ASCII.GetString(wav, 0, 4) != "RIFF" || Encoding.ASCII.GetString(wav, 8, 4) != "WAVE") return null;
        long at = 12;
        int format = 0, channels = 0, rate = 0, bits = 0, dataAt = -1, dataLength = 0;
        bool unfinished = false;
        while (at + 8 <= wav.Length)
        {
            string id = Encoding.ASCII.GetString(wav, (int)at, 4);
            int size = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan((int)at + 4));
            if (size < 0 && id != "data") return null;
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
                unfinished = size < 0;
                dataLength = unfinished ? wav.Length - dataAt : Math.Min(size, wav.Length - dataAt);
                break;
            }

            at += 8L + size + (size & 1);
        }

        return dataAt < 0 ? null : new Head(format, channels, rate, bits, dataAt, dataLength, unfinished);
    }
}
