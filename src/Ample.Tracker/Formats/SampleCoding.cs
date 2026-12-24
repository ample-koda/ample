
namespace Ample.Tracker.Formats;

/// <summary>What became of the bytes of a sample.</summary>
internal sealed class DecodedSample
{
    /// <summary>Makes it.</summary>
    internal DecodedSample(short[] data, int frames, long used, bool cut)
    {
        Data = data;
        Frames = frames;
        Used = used;
        Cut = cut;
    }

    /// <summary>The values, the channels next to each other.</summary>
    internal short[] Data { get; }

    /// <summary>The number of frames.</summary>
    internal int Frames { get; }

    /// <summary>The bytes of the file that it took.</summary>
    internal long Used { get; }

    /// <summary>Whether the file ended before the sample did.</summary>
    internal bool Cut { get; }
}

/// <summary>Raw, delta and 4 bit samples, both ways. The left channel stands before the right one in every format.</summary>
internal static class SampleCoding
{
    /// <summary>The bytes that raw or delta data of this size takes.</summary>
    internal static long SizeOf(long frames, int channels, bool wide) => frames * channels * (wide ? 2 : 1);

    /// <summary>Raw or delta data. The frames are cut to what the file holds. Halves: 16 bit samples of which every byte is a step from the
    /// byte before it, as Poly Tracker stores them.</summary>
    internal static DecodedSample Read(Bytes b, long at, long frames, int channels, bool wide, SampleSource source, bool halves = false)
    {
        int width = wide ? 2 : 1;
        long there = b.Left(at, frames * channels * width);
        int whole = (int)Math.Min(frames, channels == 1 ? there / width : there <= frames * width ? there / width : frames);
        bool cut = there < frames * channels * width;
        if (cut) b.Short = true;
        short[] data = new short[whole * channels];
        bool delta = source.Storage == SampleStorage.Delta;
        for (int c = 0; c < channels; c++)
        {
            long from = at + c * frames * width;
            int last = 0;
            for (int i = 0; i < whole; i++)
            {
                long p = from + (long)i * width;
                if (p - at >= there) break;
                int v = !wide ? b.U8(p) : source.BigEndian ? b.U16Be(p) : b.U16(p);
                if (halves)
                {
                    int low = (last + b.U8(p)) & 255;
                    last = (low + b.U8(p + 1)) & 255;
                    v = low | (last << 8);
                }
                else if (delta)
                {
                    last += v;
                    v = last;
                }

                if (source.Unsigned) v ^= wide ? 0x8000 : 0x80;
                data[i * channels + c] = wide ? (short)v : (sbyte)v;
            }
        }

        return new DecodedSample(data, whole, there, cut);
    }

    /// <summary>ModPlug's 4 bit samples: a table of 16 steps, then two steps a byte, the low half first. Always 8 bit.</summary>
    internal static DecodedSample ReadAdpcm(Bytes b, long at, long frames, int channels)
    {
        long there = Math.Max(0, b.Left(at + 16, (frames * channels + 1) / 2));
        long most = Math.Min(frames, there * 2 / channels);
        int whole = (int)most;
        short[] data = new short[whole * channels];
        for (int c = 0; c < channels; c++)
        {
            int last = 0;
            for (int i = 0; i < whole; i++)
            {
                long n = (long)c * whole + i;
                int pair = b.U8(at + 16 + n / 2);
                last += b.S8(at + ((n % 2) == 0 ? pair & 15 : pair >> 4));
                data[i * channels + c] = (sbyte)last;
            }
        }

        return new DecodedSample(data, whole, 16 + there, whole < frames);
    }

    /// <summary>The bytes of a sample as a format holds them.</summary>
    internal static byte[] Write(ReadOnlySpan<short> data, int frames, int channels, bool wide, SampleSource source)
    {
        int width = wide ? 2 : 1;
        byte[] bytes = new byte[frames * channels * width];
        bool delta = source.Storage == SampleStorage.Delta;
        int at = 0;
        for (int c = 0; c < channels; c++)
        {
            int last = 0;
            for (int i = 0; i < frames; i++)
            {
                int v = data[i * channels + c];
                if (source.Unsigned) v ^= wide ? 0x8000 : 0x80;
                if (delta)
                {
                    int now = v;
                    v -= last;
                    last = now;
                }

                if (!wide)
                {
                    bytes[at] = (byte)v;
                }
                else if (source.BigEndian)
                {
                    bytes[at] = (byte)(v >> 8);
                    bytes[at + 1] = (byte)v;
                }
                else
                {
                    bytes[at] = (byte)v;
                    bytes[at + 1] = (byte)(v >> 8);
                }

                at += width;
            }
        }

        return bytes;
    }

    /// <summary>The loop when it lies in the sample, cut to it when it only ends too late; null when nothing is left of it.</summary>
    internal static TrackerLoop? Fit(long start, long end, int frames, LoopKind kind)
    {
        long to = Math.Min(end, frames);
        if (start < 0 || start >= to) return null;
        return new TrackerLoop((int)start, (int)to, kind);
    }
}
