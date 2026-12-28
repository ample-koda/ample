// After OpenMPT soundlib/ITCompression.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Formats;

/// <summary>The packed samples of Impulse Tracker 2.14 and 2.15: differences (of differences) in numbers of a width that changes as it
/// goes.</summary>
internal static class ItCompression
{
    /// <summary>Unpacks a sample. A block that breaks off is followed by the next one, an empty one ends the channel, and what is missing at the end is
    /// silent. Every block costs its bytes, whatever it gives: all samples of a file together may read <see cref="ReadContext.PackedLimit"/>.</summary>
    internal static DecodedSample Unpack(ReadContext r, long at, long frames, int channels, bool wide, bool twice)
    {
        Bytes b = r.File;
        int block = wide ? 0x4000 : 0x8000;
        int whole = (int)Math.Min(frames, b.Left(at, long.MaxValue) * 8L);
        short[] data = new short[whole * channels];
        long p = at;
        bool cut = whole < frames;
        for (int c = 0; c < channels; c++)
        {
            int done = 0;
            while (done < whole)
            {
                int size = b.U16(p), count = Math.Min(block, whole - done);
                r.Token.ThrowIfCancellationRequested();
                r.PackedBytes += 2 + size;
                if (b.Left(p, 2) < 2 || size == 0 || r.PackedBytes > r.PackedLimit)
                {
                    cut = true;
                    break;
                }

                int made = Block(b, p + 2, size, data, done * channels + c, channels, count, wide, twice);
                if (made < count) cut = true;
                done += made;
                p += 2 + size;
            }
        }

        return new DecodedSample(data, whole, p - at, cut);
    }

    // Gives how many frames the block really has.
    private static int Block(Bytes b, long at, int size, short[] data, int to, int step, int count, bool wide, bool twice)
    {
        int bits = wide ? 16 : 8, top = bits + 1, half = wide ? 8 : 4, fetch = wide ? 4 : 3, width = top;
        int there = b.Left(at, size), next = 0, buffer = 0, held = 0, first = 0, second = 0, made = 0;
        while (made < count)
        {
            if (width < 1 || width > top) return made;
            while (held < width)
            {
                if (next >= there) return made;
                buffer |= b.U8(at + next++) << held;
                held += 8;
            }

            int v = buffer & ((1 << width) - 1);
            buffer >>= width;
            held -= width;
            if (width < 7)
            {
                if (v == 1 << (width - 1))
                {
                    while (held < fetch)
                    {
                        if (next >= there) return made;
                        buffer |= b.U8(at + next++) << held;
                        held += 8;
                    }

                    int n = (buffer & ((1 << fetch) - 1)) + 1;
                    buffer >>= fetch;
                    held -= fetch;
                    width = n < width ? n : n + 1;
                    continue;
                }
            }
            else if (width < top)
            {
                int border = (((1 << bits) - 1) >> (top - width)) - half;
                if (v > border && v <= border + 2 * half)
                {
                    int n = v - border;
                    width = n < width ? n : n + 1;
                    continue;
                }
            }
            else if ((v & (1 << (top - 1))) != 0)
            {
                width = (v & ((1 << (top - 1)) - 1)) + 1;
                continue;
            }

            int shift = 32 - Math.Min(width, bits);
            first += (v << shift) >> shift;
            second += first;
            int value = twice ? second : first;
            data[to] = wide ? (short)value : (sbyte)value;
            to += step;
            made++;
        }

        return made;
    }

    /// <summary>Packs one channel of a sample, every block as small as it can be.</summary>
    internal static byte[] Pack(ReadOnlySpan<short> data, int channel, int channels, int frames, bool wide, bool twice, CancellationToken token)
    {
        int block = wide ? 0x4000 : 0x8000;
        List<byte> bytes = [];
        for (int from = 0; from < frames; from += block)
        {
            token.ThrowIfCancellationRequested();
            int count = Math.Min(block, frames - from);
            int[] steps = Steps(data, from, channel, channels, count, wide, twice);
            byte[] packed = Squeeze(steps, wide);
            bytes.Add((byte)packed.Length);
            bytes.Add((byte)(packed.Length >> 8));
            for (int i = 0; i < packed.Length; i++) bytes.Add(packed[i]);
        }

        return bytes.ToArray();
    }

    private static int[] Steps(ReadOnlySpan<short> data, int from, int channel, int channels, int count, bool wide, bool twice)
    {
        int[] steps = new int[count];
        for (int round = 0; round < (twice ? 2 : 1); round++)
        {
            int last = 0;
            for (int i = 0; i < count; i++)
            {
                int v = round == 0 ? data[(from + i) * channels + channel] : steps[i], d = v - last;
                last = v;
                steps[i] = wide ? (short)d : (sbyte)d;
            }
        }

        return steps;
    }

    // The smallest width that can hold a step.
    private static int Need(int step, int top, int half)
    {
        for (int w = 1; w < top; w++)
        {
            int edge = 1 << (w - 1), spare = w < 7 ? 0 : half, low = w < 7 ? 1 - edge : half - edge;
            if (step >= low && step <= edge - 1 - spare) return w;
        }

        return top;
    }

    // A change costs what the width before it takes, whatever it changes to: so the best way to reach every width is known at each step.
    private static byte[] Squeeze(int[] steps, bool wide)
    {
        int top = wide ? 17 : 9, half = wide ? 8 : 4, fetch = wide ? 4 : 3, count = steps.Length;
        double[] cost = new double[top + 1];
        byte[] cameFrom = new byte[count * (top + 1)];
        for (int w = 1; w < top; w++) cost[w] = 1e12;
        for (int i = 0; i < count; i++)
        {
            int cheapest = top;
            double change = 1e12;
            for (int w = 1; w <= top; w++)
            {
                double c = cost[w] + w + (w < 7 ? fetch : 0);
                if (c >= change) continue;
                change = c;
                cheapest = w;
            }

            int need = Need(steps[i], top, half);
            for (int w = 1; w <= top; w++)
            {
                bool stay = cost[w] <= change;
                cameFrom[i * (top + 1) + w] = (byte)(stay ? w : cheapest);
                cost[w] = w < need ? 1e12 : (stay ? cost[w] : change) + w;
            }
        }

        int best = top;
        for (int w = 1; w <= top; w++)
        {
            if (cost[w] < cost[best]) best = w;
        }

        byte[] widths = new byte[count];
        for (int i = count - 1; i >= 0; i--)
        {
            widths[i] = (byte)best;
            best = cameFrom[i * (top + 1) + best];
        }

        return Bits(steps, widths, top, half, fetch);
    }

    private static byte[] Bits(int[] steps, byte[] widths, int top, int half, int fetch)
    {
        List<byte> bytes = [];
        int buffer = 0, held = 0, width = top;
        for (int i = 0; i < steps.Length; i++)
        {
            int want = widths[i];
            if (want != width)
            {
                int n = want < width ? want : want - 1;
                if (width < 7)
                {
                    buffer |= (1 << (width - 1)) << held;
                    held += width;
                    buffer |= (n - 1) << held;
                    held += fetch;
                }
                else
                {
                    int border = (((1 << (top - 1)) - 1) >> (top - width)) - half;
                    buffer |= (width < top ? border + n : (1 << (top - 1)) | (want - 1)) << held;
                    held += width;
                }

                while (held >= 8)
                {
                    bytes.Add((byte)buffer);
                    buffer >>= 8;
                    held -= 8;
                }

                width = want;
            }

            buffer |= (steps[i] & ((1 << Math.Min(width, top - 1)) - 1)) << held;
            held += width;
            while (held >= 8)
            {
                bytes.Add((byte)buffer);
                buffer >>= 8;
                held -= 8;
            }
        }

        if (held > 0) bytes.Add((byte)buffer);
        return bytes.ToArray();
    }
}
