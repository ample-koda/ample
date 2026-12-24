using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Ample.Audio.Engine;

/// <summary>16-bit mono WAV encoding and decoding.</summary>
public static class Wav
{
    /// <summary>Encodes samples as a 16-bit mono PCM WAV file.</summary>
    public static byte[] Encode(ReadOnlySpan<short> samples, int sampleRate) => Encode(samples, sampleRate, CancellationToken.None);

    /// <summary>Encodes mono PCM while allowing a build cancellation token to stop a large publication.</summary>
    public static byte[] Encode(ReadOnlySpan<short> samples, int sampleRate, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        byte[] bytes = Header(samples.Length, sampleRate);
        if (BitConverter.IsLittleEndian)
        {
            // the samples are little-endian 16-bit already: one copy instead of a write per sample
            MemoryMarshal.AsBytes(samples).CopyTo(bytes.AsSpan(44));
        }
        else
        {
            for (int i = 0; i < samples.Length; i++)
            {
                if ((i & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
                BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(44 + i * 2), samples[i]);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return bytes;
    }

    /// <summary>
    /// The bytes of a 16-bit mono WAV of <paramref name="frames"/> samples with its header written and its samples zero, as <see cref="Encode(ReadOnlySpan{short}, int)"/>
    /// writes them: a writer that makes its samples one at a time writes them at byte 44 + 2 x i, with no array of samples in between (plan D step 10).
    /// </summary>
    /// <param name="frames">The number of samples.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <returns>The bytes.</returns>
    public static byte[] Header(int frames, int sampleRate)
    {
        int dataBytes = checked(frames * sizeof(short));
        byte[] bytes = new byte[checked(44 + dataBytes)];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(bytes, 0);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), checked(36 + dataBytes));
        Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(bytes, 8);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(24), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28), sampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(34), 16);
        Encoding.ASCII.GetBytes("data").CopyTo(bytes, 36);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40), dataBytes);
        return bytes;
    }

    /// <summary>
    /// The samples of a 16-bit WAV as <see cref="Decode"/> (<paramref name="mono"/>) or <see cref="ChannelAudio.Decode"/> (not mono) gives them, read where they
    /// are when the file is 16-bit (plan D step 10); a float take, and a stereo file read as mono, are decoded by those functions as before.
    /// </summary>
    /// <param name="bytes">The WAV bytes.</param>
    /// <param name="mono">True to read as <see cref="Decode"/> does (one channel), false as <see cref="ChannelAudio.Decode"/> (two).</param>
    /// <returns>The reader.</returns>
    internal static Pcm16 Read(byte[] bytes, bool mono)
    {
        if (FloatTake.Is(bytes) || (mono && ChannelAudio.IsStereo(bytes)))
        {
            if (mono) return new Pcm16(Decode(bytes).Samples);
            (StereoBuffer both, _) = ChannelAudio.Decode(bytes);
            return new Pcm16(both.Left, both.Right);
        }

        if (ChannelAudio.IsStereo(bytes))
        {
            (int start, int frames) = StereoWav.Data(bytes);
            return new Pcm16(bytes, start, frames, 4);
        }

        Check(bytes);
        return new Pcm16(bytes, 44, MonoLength(bytes), 2);
    }

    /// <summary>Decodes a WAV written by <see cref="Encode(ReadOnlySpan{short}, int)"/>.</summary>
    public static (short[] Samples, int SampleRate) Decode(ReadOnlySpan<byte> bytes)
    {
        Check(bytes);
        int rate = BinaryPrimitives.ReadInt32LittleEndian(bytes[24..]);
        if (ChannelAudio.IsStereo(bytes))
        {
            (StereoBuffer stereo, int stereoRate) = StereoWav.Decode(bytes);
            return (stereo.ToMono(), stereoRate);
        }

        if (FloatTake.Is(bytes)) return (FloatTake.Rounded(bytes).Left, rate);   // a float take (ample 2) read by a 16-bit reader: rounded, no dither
        int length = MonoLength(bytes);
        short[] samples = new short[length];
        if (BitConverter.IsLittleEndian)
        {
            MemoryMarshal.Cast<byte, short>(bytes.Slice(44, length * 2)).CopyTo(samples);
        }
        else
        {
            for (int i = 0; i < length; i++)
            {
                samples[i] = BinaryPrimitives.ReadInt16LittleEndian(bytes[(44 + i * 2)..]);
            }
        }

        return (samples, rate);
    }

    /// <summary>The sample rate <see cref="Decode"/> gives, read from the header without decoding, with the same errors.</summary>
    /// <param name="bytes">The WAV bytes.</param>
    /// <returns>The sample rate.</returns>
    public static int SampleRate(ReadOnlySpan<byte> bytes)
    {
        Check(bytes);
        return ChannelAudio.IsStereo(bytes) ? StereoWav.SampleRate(bytes) : BinaryPrimitives.ReadInt32LittleEndian(bytes[24..]);
    }

    /// <summary>The number of samples <see cref="Decode"/> gives (frames for a stereo file), read from the header without decoding, with the same errors.</summary>
    public static int Frames(ReadOnlySpan<byte> bytes)
    {
        Check(bytes);
        return ChannelAudio.IsStereo(bytes) ? StereoWav.Frames(bytes) : MonoLength(bytes);
    }

    // the check of Decode: at least a header, and RIFF
    private static void Check(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 44 || Encoding.ASCII.GetString(bytes[..4]) != "RIFF")
        {
            throw new InvalidDataException("Not a WAV file.");
        }
    }

    // the size in the header can claim more than the file has (up to 2 GB from 44 bytes): only what is there is read, and a short or negative claim reads nothing
    // (a float take: 4 bytes a sample)
    private static int MonoLength(ReadOnlySpan<byte> bytes) => Math.Max(0, Math.Min(BinaryPrimitives.ReadInt32LittleEndian(bytes[40..]), bytes.Length - 44) / (FloatTake.Is(bytes) ? 4 : 2));
}

/// <summary>
/// The 16-bit samples of an input, read in place from its WAV bytes or from the arrays a decoder made (<see cref="Wav.Read"/>): the right side of a mono
/// file is its left side, as <see cref="StereoBuffer.FromMono"/> gives it.
/// </summary>
internal readonly struct Pcm16
{
    private readonly byte[]? bytes;
    private readonly short[]? left, right;
    private readonly int start, stride;

    public Pcm16(byte[] bytes, int start, int frames, int stride)
    {
        this.bytes = bytes;
        this.start = start;
        this.stride = stride;
        Frames = frames;
    }

    public Pcm16(short[] left, short[]? right = null)
    {
        this.left = left;
        this.right = right ?? left;
        Frames = left.Length;
    }

    public int Frames { get; }

    public short Left(int i) => left is not null ? left[i] : BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(start + (i * stride), 2));

    public short Right(int i) => right is not null ? right[i] : BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(start + (i * stride) + stride - 2, 2));
}

/// <summary>Integer-only audio helpers so that the built-in renderers give the same samples on every machine: fixed-point oscillators, decimal-computed tables, no floating point and no platform math.</summary>
public static class FixedAudio
{
    private static readonly uint[] PhaseIncrement44100 = BuildIncrements(44100);
    private static readonly int[] GainQ15 = BuildGains();

    /// <summary>Gets the phase increment (of a 32-bit phase) for a MIDI note at 44100 Hz scaled to another rate.</summary>
    public static uint Increment(int midiNote, int sampleRate) => (uint)((ulong)PhaseIncrement44100[Math.Clamp(midiNote, 0, 127)] * 44100UL / (ulong)sampleRate);

    /// <summary>Gets the Q15 gain (32768 = 1.0) for a whole number of decibels from -60 to +12.</summary>
    public static int GainFromDb(int db) => GainQ15[Math.Clamp(db, -60, 12) + 60];

    /// <summary>The highest gain, in decibels, of <see cref="GainFromDbWide"/>.</summary>
    public const int WideMaxDb = 48;

    /// <summary>Gets the Q15 gain (32768 = 1.0) for a whole number of decibels from -60 to +48 (the volume block: a very quiet recording needs more than +12 dB).</summary>
    public static int GainFromDbWide(int db) => GainQ15[Math.Clamp(db, -60, WideMaxDb) + 60];

    // 10^(1/2000), one hundredth of a decibel, as e^(ln 10 / 2000) summed in decimal: the same on every machine
    private static readonly decimal[] CentiFactors = BuildCentiFactors();

    /// <summary>The Q15 gain for hundredths of a decibel, -60 to +48 dB. A whole number of decibels gives the table's own value.</summary>
    /// <param name="centiDb">The level in hundredths of a decibel (-350 is -3.5 dB).</param>
    /// <returns>The gain (32768 is 0 dB).</returns>
    public static int GainFromCentiDb(int centiDb)
    {
        centiDb = Math.Clamp(centiDb, -6000, WideMaxDb * 100);
        int part = ((centiDb % 100) + 100) % 100;
        int whole = GainQ15[((centiDb - part) / 100) + 60];
        if (part == 0) return whole;
        return (int)Math.Round(32768m * ExactGains[((centiDb - part) / 100) + 60] * CentiFactors[part], MidpointRounding.AwayFromZero);
    }

    // the exact gain of every whole decibel from -60 to +48, made once: a gain with decimals is then one multiplication, also inside a per-sample automation loop
    // (the loop below ran up to 60 decimal steps for every sample). The same numbers as before, bit for bit (a test compares every hundredth).
    private static readonly decimal[] ExactGains = [.. Enumerable.Range(-60, WideMaxDb + 61).Select(ExactGain)];

    /// <summary>The exact gain of a whole number of decibels, as a decimal (the source of <see cref="GainFromCentiDb"/>).</summary>
    /// <param name="db">The decibels.</param>
    /// <returns>The gain.</returns>
    internal static decimal ExactGain(int db)
    {
        const decimal Step = 1.1220184543019634355910389464m;
        decimal g = 1m;
        for (int i = 0; i < Math.Abs(db); i++) g = db > 0 ? g * Step : g / Step;
        return g;
    }

    private static decimal[] BuildCentiFactors()
    {
        const decimal X = 2.3025850929940456840179914547m / 2000m;
        decimal step = 1m, term = 1m;
        for (int n = 1; n <= 12; n++)
        {
            term = term * X / n;
            step += term;
        }

        decimal[] factors = new decimal[100];
        factors[0] = 1m;
        for (int i = 1; i < factors.Length; i++) factors[i] = factors[i - 1] * step;
        return factors;
    }

    /// <summary>Sawtooth from a 32-bit phase, range -32768..32767.</summary>
    public static int Saw(uint phase) => (int)(phase >> 16) - 32768;

    /// <summary>Square wave from a 32-bit phase.</summary>
    public static int Square(uint phase) => phase < 0x80000000u ? 20000 : -20000;

    /// <summary>Triangle wave from a 32-bit phase.</summary>
    public static int Triangle(uint phase)
    {
        int x = (int)(phase >> 16);
        return x < 32768 ? (x * 2) - 32768 : ((65535 - x) * 2) - 32768;
    }

    /// <summary>Clamps a sum to 16 bits.</summary>
    public static short Clip(long value) => (short)Math.Clamp(value, short.MinValue, short.MaxValue);

    /// <summary>Applies a deterministic integer soft knee before 16-bit PCM output, or hard clips when disabled.</summary>
    public static short Limit(long value, bool enabled)
    {
        if (!enabled) return Clip(value);
        long magnitude = value == long.MinValue ? long.MaxValue : Math.Abs(value);
        magnitude = Math.Min(magnitude, 1_000_000_000);
        const int knee = 30_000, range = short.MaxValue - knee;
        if (magnitude > knee)
        {
            long excess = magnitude - knee;
            magnitude = knee + excess * range / (excess + range);
        }
        int limited = (int)magnitude;
        return (short)(value < 0 ? -limited : limited);
    }

    /// <summary>Samples per bar in whole samples: 4 beats at the tempo (in thousandths of a beat per minute).</summary>
    public static int SamplesPerBar(int sampleRate, long tempoMilli) => (int)(4L * 60 * sampleRate * 1000 / tempoMilli);

    /// <summary>Gets the samples of one bar in a meter (3/4: three quarter notes, 6/8: three, 5/4: five, 7/8: three and a half); in 4/4 it is the value without a meter.</summary>
    public static int SamplesPerBar(int sampleRate, long tempoMilli, int numerator, int denominator) =>
        Ample.Language.SongClock.SamplesPerBar(sampleRate, tempoMilli, numerator, denominator);

    private static uint[] BuildIncrements(int rate)
    {
        const decimal Semitone = 1.0594630943592952645618252949m;
        uint[] table = new uint[128];
        decimal freq = 440m;
        decimal[] freqs = new decimal[128];
        freqs[69] = freq;
        for (int n = 70; n < 128; n++)
        {
            freqs[n] = freqs[n - 1] * Semitone;
        }

        for (int n = 68; n >= 0; n--)
        {
            freqs[n] = freqs[n + 1] / Semitone;
        }

        for (int n = 0; n < 128; n++)
        {
            table[n] = (uint)Math.Round(freqs[n] * 4294967296m / rate, MidpointRounding.AwayFromZero);
        }

        return table;
    }

    private static int[] BuildGains()
    {
        const decimal Step = 1.1220184543019634355910389464m;
        int[] table = new int[60 + WideMaxDb + 1];
        decimal g = 1m;
        table[60] = 32768;
        for (int db = 1; db <= WideMaxDb; db++)
        {
            g *= Step;
            table[60 + db] = (int)Math.Round(32768m * g, MidpointRounding.AwayFromZero);
        }

        g = 1m;
        for (int db = 1; db <= 60; db++)
        {
            g /= Step;
            table[60 - db] = (int)Math.Round(32768m * g, MidpointRounding.AwayFromZero);
        }

        return table;
    }
}

/// <summary>Level measurements of a mix (informational; not part of the bit-exact path).</summary>
public static class AudioMeter
{
    /// <summary>Gets the sample peak in dB relative to full scale (negative infinity for silence).</summary>
    public static double PeakDbfs(ReadOnlySpan<short> samples)
    {
        int peak = 0;
        foreach (short s in samples)
        {
            peak = Math.Max(peak, Math.Abs((int)s));
        }

        return peak == 0 ? double.NegativeInfinity : 20 * Math.Log10(peak / 32768.0);   // sample-math-ok: a meter readout, never in a sample
    }

    /// <summary>Gets the sample peak of a float take in dB relative to full scale (1.0), as it is, without a step to 16 bits.</summary>
    public static double PeakDbfs(ReadOnlySpan<float> samples)
    {
        double peak = 0;
        foreach (float s in samples) peak = Math.Max(peak, Math.Abs((double)s));
        return peak == 0 ? double.NegativeInfinity : 20 * Math.Log10(peak);   // sample-math-ok: a meter readout, never in a sample
    }

    /// <summary>Gets the RMS level of a float take in dB relative to full scale (1.0).</summary>
    public static double RmsDbfs(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty) return double.NegativeInfinity;
        double sum = 0;
        foreach (float s in samples) sum += (double)s * s;
        return sum == 0 ? double.NegativeInfinity : 10 * Math.Log10(sum / samples.Length);   // sample-math-ok: a meter readout, never in a sample
    }

    /// <summary>Gets the RMS level in dB relative to full scale.</summary>
    public static double RmsDbfs(ReadOnlySpan<short> samples)
    {
        if (samples.IsEmpty)
        {
            return double.NegativeInfinity;
        }

        double sum = 0;
        foreach (short s in samples)
        {
            sum += (double)s * s;
        }

        return sum == 0 ? double.NegativeInfinity : 10 * Math.Log10(sum / samples.Length / (32768.0 * 32768.0));   // sample-math-ok: a meter readout, never in a sample
    }

    /// <summary>Formats a level for display.</summary>
    public static string Format(double db) => double.IsNegativeInfinity(db) ? "silence" : db.ToString("F1", CultureInfo.InvariantCulture) + " dBFS";
}
