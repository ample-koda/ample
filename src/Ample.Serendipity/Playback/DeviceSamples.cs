using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Ample.Serendipity.Playback;

/// <summary>A sample format a device can want in exclusive mode.</summary>
public enum DeviceSampleFormat
{
    /// <summary>32-bit float.</summary>
    Float32,

    /// <summary>32-bit whole numbers.</summary>
    Int32,

    /// <summary>24 bits in the top of 32.</summary>
    Int24In32,

    /// <summary>24 bits in three bytes.</summary>
    Int24,

    /// <summary>16-bit.</summary>
    Int16,
}

/// <summary>The formats of an output in exclusive mode: their description for Windows and the samples of the mix written in them. No allocation in <see cref="Write"/>.</summary>
public static class DeviceSamples
{
    private static readonly Guid Pcm = new("00000001-0000-0010-8000-00aa00389b71");
    private static readonly Guid Float = new("00000003-0000-0010-8000-00aa00389b71");

    /// <summary>Gets the formats in the order they are tried.</summary>
    public static IReadOnlyList<DeviceSampleFormat> Order { get; } =
        [DeviceSampleFormat.Float32, DeviceSampleFormat.Int32, DeviceSampleFormat.Int24In32, DeviceSampleFormat.Int24, DeviceSampleFormat.Int16];

    /// <summary>The bytes of one sample.</summary>
    /// <param name="format">The format.</param>
    /// <returns>2, 3 or 4.</returns>
    public static int BytesOf(DeviceSampleFormat format) => format switch
    {
        DeviceSampleFormat.Int16 => 2,
        DeviceSampleFormat.Int24 => 3,
        _ => 4,
    };

    /// <summary>The format as Windows describes it (WAVEFORMATEXTENSIBLE, 40 bytes).</summary>
    /// <param name="format">The format.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="channels">The channels.</param>
    /// <returns>The bytes.</returns>
    public static byte[] Describe(DeviceSampleFormat format, int rate, int channels)
    {
        int bytes = BytesOf(format), frame = bytes * channels;
        byte[] made = new byte[40];
        Span<byte> b = made;
        BinaryPrimitives.WriteUInt16LittleEndian(b, 0xFFFE);
        BinaryPrimitives.WriteUInt16LittleEndian(b[2..], (ushort)channels);
        BinaryPrimitives.WriteInt32LittleEndian(b[4..], rate);
        BinaryPrimitives.WriteInt32LittleEndian(b[8..], rate * frame);
        BinaryPrimitives.WriteUInt16LittleEndian(b[12..], (ushort)frame);
        BinaryPrimitives.WriteUInt16LittleEndian(b[14..], (ushort)(bytes * 8));
        BinaryPrimitives.WriteUInt16LittleEndian(b[16..], 22);
        BinaryPrimitives.WriteUInt16LittleEndian(b[18..], (ushort)(format == DeviceSampleFormat.Int24In32 ? 24 : bytes * 8));
        BinaryPrimitives.WriteUInt32LittleEndian(b[20..], MaskOf(channels));
        (format == DeviceSampleFormat.Float32 ? Float : Pcm).TryWriteBytes(b[24..]);
        return made;
    }

    /// <summary>Writes samples of the mix in a format; what is outside full scale is held at it.</summary>
    /// <param name="samples">The samples, -1 to 1.</param>
    /// <param name="format">The format.</param>
    /// <param name="into">The bytes, <see cref="BytesOf"/> for each sample.</param>
    public static void Write(ReadOnlySpan<float> samples, DeviceSampleFormat format, Span<byte> into)
    {
        if (format == DeviceSampleFormat.Float32)
        {
            MemoryMarshal.AsBytes(samples).CopyTo(into);
            return;
        }

        int bytes = BytesOf(format);
        for (int i = 0; i < samples.Length; i++)
        {
            double v = double.IsNaN(samples[i]) ? 0 : Math.Clamp(samples[i], -1.0, 1.0);
            Span<byte> at = into.Slice(i * bytes, bytes);
            switch (format)
            {
                case DeviceSampleFormat.Int16:
                    BinaryPrimitives.WriteInt16LittleEndian(at, (short)Math.Round(v * 32767));
                    break;
                case DeviceSampleFormat.Int24:
                    int whole = (int)Math.Round(v * 8388607);
                    at[0] = (byte)whole;
                    at[1] = (byte)(whole >> 8);
                    at[2] = (byte)(whole >> 16);
                    break;
                case DeviceSampleFormat.Int24In32:
                    BinaryPrimitives.WriteInt32LittleEndian(at, (int)Math.Round(v * 8388607) << 8);
                    break;
                default:
                    BinaryPrimitives.WriteInt32LittleEndian(at, (int)Math.Round(v * int.MaxValue));
                    break;
            }
        }
    }

    // the speakers of the usual layouts: mono in the middle, stereo, quad, 5.1 and 7.1; another number has no layout
    private static uint MaskOf(int channels) => channels switch
    {
        1 => 0x4,
        2 => 0x3,
        4 => 0x33,
        6 => 0x3F,
        8 => 0x63F,
        _ => 0,
    };
}
