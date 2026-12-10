using System.Buffers.Binary;
using Ample.Audio.Streaming;

namespace Ample.Core.Tests;

/// <summary>
/// The listening test L-1 of plan/pulse/segments-on-demand.md (section 23): a held chord through an effect whose value is dragged 100 times a second,
/// once with <see cref="IRetunableEffect.TryRetune"/> (the state kept, the ramp on values that multiply the sound) and once with a twin made again at
/// every change (what a drag does without a retune). It writes WAV files only when <c>AMPLE_LISTEN_OUT</c> names a folder; otherwise it only checks that
/// both versions are made.
/// </summary>
public sealed class RetuneListeningTests
{
    private const int Rate = 44100;

    // a held A minor chord of three detuned saws, louder on the left for the root, 8 s
    private static int[] Chord(int frames)
    {
        int[] x = new int[2 * frames];
        double[] hz = [220, 261.63, 329.63, 220.7];
        for (int i = 0; i < frames; i++)
        {
            double sum = 0;
            foreach (double h in hz) sum += (2 * ((i * h / Rate) % 1)) - 1;
            double env = Math.Min(1, i / 2000.0) * Math.Min(1, (frames - i) / 4000.0);
            int v = (int)(5000 * env * sum);
            x[2 * i] = v;
            x[(2 * i) + 1] = (int)(v * 0.8);
        }

        return x;
    }

    // the drag: the value at step k of n, from `from` to `to` and back
    private static string Value(int k, int n, double from, double to)
    {
        double t = k < n / 2 ? 2.0 * k / n : 2.0 - (2.0 * k / n);
        return (from + ((to - from) * t)).ToString("0", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static int[] Drag(string type, string fixedValues, string name, double from, double to, bool retune)
    {
        const int Frames = 8 * Rate, Step = Rate / 100;   // a change every 10 ms
        int[] x = Chord(Frames);
        int n = Frames / Step;
        IStreamingEffect twin = RetuneTests.Make(type, $"{fixedValues};{name}={Value(0, n, from, to)}");
        for (int k = 0; k < n; k++)
        {
            string values = $"{fixedValues};{name}={Value(k, n, from, to)}";
            if (k > 0 && retune)
            {
                IStreamingEffect fresh = StreamingEffects.Create(type, RetuneTests.Text(values), Rate, 2, valuesOnly: true)!;
                Assert.True(((IRetunableEffect)twin).TryRetune(fresh));
            }
            else if (k > 0)
            {
                twin = RetuneTests.Make(type, values);
            }

            twin.Process(x.AsSpan(2 * k * Step, 2 * Step), Step);
        }

        return x;
    }

    private static void Write(string path, int[] x)
    {
        byte[] wav = new byte[44 + (2 * x.Length)];
        "RIFF"u8.CopyTo(wav);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), wav.Length - 8);
        "WAVEfmt "u8.CopyTo(wav.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22), 2);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24), Rate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28), Rate * 4);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32), 4);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34), 16);
        "data"u8.CopyTo(wav.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40), 2 * x.Length);
        for (int i = 0; i < x.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(44 + (2 * i)), (short)Math.Clamp(x[i], short.MinValue, short.MaxValue));
        File.WriteAllBytes(path, wav);
    }

    [Theory]
    [InlineData("lowpass", "filter", "type=lowpass", "cutoff", 300, 3000)]
    [InlineData("drive", "distortion", "level=-6;mix=100", "drive", 0, 24)]
    [InlineData("flanger", "flanger", "depth=2;feedback=50;mix=50", "period", 2000, 300)]
    [InlineData("volume", "volume", "", "gain", -24, 0)]
    public void A_dragged_value_with_and_without_retune(string clip, string type, string values, string name, double from, double to)
    {
        int[] kept = Drag(type, values, name, from, to, true), remade = Drag(type, values, name, from, to, false);
        Assert.NotEqual(kept, remade);
        string? folder = Environment.GetEnvironmentVariable("AMPLE_LISTEN_OUT");
        if (string.IsNullOrEmpty(folder)) return;
        Directory.CreateDirectory(folder);
        Write(Path.Combine(folder, $"l1-{clip}-A.wav"), kept);
        Write(Path.Combine(folder, $"l1-{clip}-B.wav"), remade);
    }
}
