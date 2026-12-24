using Ample.Tracker.Formats;

namespace Ample.Tracker.Text;

/// <summary>What a WAV file holds.</summary>
internal sealed class WavSound
{
    /// <summary>Makes it.</summary>
    internal WavSound(string error)
    {
        Error = error;
    }

    /// <summary>Why it cannot be read; empty when it can.</summary>
    internal string Error { get; }

    /// <summary>One or two.</summary>
    internal int Channels { get; init; } = 1;

    /// <summary>Frames per second.</summary>
    internal int Rate { get; init; }

    /// <summary>Whether the file has more than 8 bits.</summary>
    internal bool Wide { get; init; }

    /// <summary>Whether it had more than 16 bits, which were rounded.</summary>
    internal bool Rounded { get; init; }

    /// <summary>The values; those of a file of 8 bits are -128 to 127.</summary>
    internal short[] Data { get; init; } = [];

    /// <summary>The loop.</summary>
    internal TrackerLoop? Loop { get; init; }

    /// <summary>The loop while the key is held.</summary>
    internal TrackerLoop? Sustain { get; init; }
}

/// <summary>Reads and writes WAV files.</summary>
internal static class WavFile
{
    /// <summary>Reads a file: 8, 16, 24 or 32 bits, whole or with a point, one or two channels.</summary>
    internal static WavSound Read(byte[] file)
    {
        Bytes b = new Bytes(file, file.Length);
        if (!b.Is(0, "RIFF") || !b.Is(8, "WAVE")) return new WavSound("it does not start as a WAV file does");
        long at = 12, sound = -1, size = 0, loops = -1;
        int tag = 0, channels = 0, rate = 0, bits = 0;
        while (b.Left(at, 8) == 8)
        {
            long length = b.U32(at + 4);
            if (b.Is(at, "fmt "))
            {
                tag = b.U16(at + 8);
                channels = b.U16(at + 10);
                rate = (int)Math.Min(b.U32(at + 12), ModelLimits.Rate);
                bits = b.U16(at + 22);
                if (tag == 0xFFFE && length >= 40) tag = b.U16(at + 32);
            }
            else if (b.Is(at, "data") && sound < 0)
            {
                sound = at + 8;
                size = Math.Min(length, b.Length - sound);
            }
            else if (b.Is(at, "smpl") && length >= 36)
            {
                loops = at + 8;
            }

            at += 8 + length + length % 2;
        }

        bool whole = tag == 1 && (bits == 8 || bits == 16 || bits == 24 || bits == 32), point = tag == 3 && (bits == 32 || bits == 64);
        if (channels == 0) return new WavSound("it has no fmt part");
        if (sound < 0) return new WavSound("it has no data part");
        if (!whole && !point) return new WavSound($"it is packed in a way that is not read (kind {tag}, {bits} bits); PCM of 8 to 32 bits and 32-bit float are read");
        if (channels > 2) return new WavSound($"it has {channels} channels; a tracker sample has one or two");
        int unit = bits / 8, count = (int)(size / unit / channels) * channels;
        short[] data = new short[count];
        for (int i = 0; i < count; i++)
        {
            long p = sound + (long)i * unit;
            data[i] = bits == 8 ? (short)(b.U8(p) - 128) : bits == 16 ? (short)b.S16(p) : Near(point ? Point(b, p, bits) : bits == 24 ? (b.S16(p + 1) * 256.0 + b.U8(p)) / 256 : b.S32(p) / 65536.0);
        }

        int frames = count / channels, many = loops < 0 ? 0 : (int)Math.Min(b.U32(loops + 28), 2);
        TrackerLoop? one = many > 0 ? Loop(b, loops + 36, frames) : null, two = many > 1 ? Loop(b, loops + 60, frames) : null;
        return new WavSound("")
        {
            Channels = channels,
            Rate = rate,
            Wide = bits > 8,
            Rounded = bits > 16,
            Data = data,
            Loop = many > 1 ? two : one,
            Sustain = many > 1 ? one : null,
        };
    }

    private static double Point(Bytes b, long at, int bits)
    {
        if (bits == 32) return b.F32(at) * 32768;
        long high = b.U32(at + 4), low = b.U32(at);
        int power = (int)(high / 1048576 % 2048);
        if (power == 0 || power == 2047) return 0;
        double v = (high % 1048576 * 4294967296.0 + low) / 4503599627370496.0 + 1;
        for (int i = power; i < 1023 && v > 0; i++) v /= 2;
        for (int i = 1023; i < power && v < 100000; i++) v *= 2;
        return (high >= 2147483648 ? -v : v) * 32768;
    }

    // The nearest whole value of 16 bits, the even one of two that are as near.
    private static short Near(double v)
    {
        if (!(v > -32768)) return v <= -32768 ? (short)-32768 : (short)0;
        if (v >= 32767) return 32767;
        double low = Math.Floor(v), rest = v - low;
        int n = (int)low;
        return (short)(rest > 0.5 || (rest == 0.5 && (n & 1) != 0) ? n + 1 : n);
    }

    private static TrackerLoop? Loop(Bytes b, long at, int frames) =>
        SampleCoding.Fit(b.U32(at + 8), b.U32(at + 12) + 1L, frames, b.U32(at + 4) == 1 ? LoopKind.PingPong : LoopKind.Forward);

    /// <summary>Writes a sample: the same bytes on every machine.</summary>
    internal static byte[] Write(TrackerSample s)
    {
        bool wide = s.Encoding == SampleEncoding.Pcm16;
        int unit = wide ? 2 : 1, loops = (s.Loop is null ? 0 : 1) + (s.Sustain is null ? 0 : 1);
        ReadOnlySpan<short> data = s.Data.Span;
        int size = data.Length * unit, extra = loops > 0 ? 44 + loops * 24 : 0, rate = Math.Max(1, s.C5Rate);
        byte[] file = new byte[44 + extra + size + size % 2];
        Letters(file, 0, "RIFF");
        Number(file, 4, file.Length - 8);
        Letters(file, 8, "WAVEfmt ");
        Number(file, 16, 16);
        file[20] = 1;
        file[22] = (byte)s.Channels;
        Number(file, 24, rate);
        Number(file, 28, (long)rate * s.Channels * unit);
        file[32] = (byte)(s.Channels * unit);
        file[34] = (byte)(unit * 8);
        int at = 36;
        if (loops > 0)
        {
            Letters(file, at, "smpl");
            Number(file, at + 4, 36 + loops * 24);
            Number(file, at + 16, (long)Math.Floor(1e9 / rate));
            Number(file, at + 20, 60);
            Number(file, at + 36, loops);
            int p = at + 44, n = 0;
            if (s.Sustain is not null && s.Loop is not null) WriteLoop(file, p + 24 * n++, n, s.Sustain.Value);
            WriteLoop(file, p + 24 * n, n + 1, s.Loop is not null ? s.Loop.Value : s.Sustain!.Value);
            at += extra;
        }

        Letters(file, at, "data");
        Number(file, at + 4, size);
        at += 8;
        for (int i = 0; i < data.Length; i++)
        {
            int v = data[i];
            if (!wide)
            {
                file[at + i] = (byte)(v + 128);
                continue;
            }

            file[at + i * 2] = (byte)v;
            file[at + i * 2 + 1] = (byte)(v >> 8);
        }

        return file;
    }

    private static void WriteLoop(byte[] file, int at, int number, TrackerLoop loop)
    {
        Number(file, at, number);
        Number(file, at + 4, loop.Kind == LoopKind.PingPong ? 1 : 0);
        Number(file, at + 8, loop.Start);
        Number(file, at + 12, loop.End - 1);
    }

    private static void Letters(byte[] file, int at, string text)
    {
        for (int i = 0; i < text.Length; i++) file[at + i] = (byte)text[i];
    }

    private static void Number(byte[] file, int at, long v)
    {
        for (int i = 0; i < 4; i++)
        {
            file[at + i] = (byte)(v % 256);
            v /= 256;
        }
    }
}
