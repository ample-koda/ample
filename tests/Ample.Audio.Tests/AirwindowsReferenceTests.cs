using System.Runtime.CompilerServices;
using System.Text.Json;
using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>
/// The Airwindows ports against the original plugin, compiled as it is (tools/airwindows-reference): the same fixed signal through the plugin's own double path and
/// through the port's core must give the same doubles, bit for bit (a hash over all of them, and every 97th frame).
/// </summary>
public sealed class AirwindowsReferenceTests
{
    private static string Here([CallerFilePath] string path = "") => path;

    private static JsonElement Reference(string name)
    {
        string root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", ".."));
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "spec-tests", "airwindows", name))).RootElement.GetProperty("cases");
    }

    // the signal of basskit-ref.cpp: silence, a triangle of 801 frames with a little noise, silence again (integers only)
    internal static (double[] Left, double[] Right) Signal(int frames)
    {
        double[] l = new double[frames], r = new double[frames];
        uint lcg = 12345;
        for (int i = 0; i < frames; i++)
        {
            int v = 0;
            if (i >= 3000 && i < frames - 3000)
            {
                int ph = (i - 3000) % 801;
                int tri = ph < 400 ? (ph * 60) - 12000 : ((801 - ph) * 60) - 12000;
                lcg = unchecked((lcg * 1664525u) + 1013904223u);
                v = tri + (int)((lcg >> 16) % 401) - 200;
            }

            l[i] = v / 32768.0;
            r[i] = (v * 4 / 5) / 32768.0;
        }

        return (l, r);
    }

    private static ulong Fnv(ulong h, double value)
    {
        ulong bits = (ulong)BitConverter.DoubleToInt64Bits(value);
        for (int k = 0; k < 8; k++)
        {
            h ^= (bits >> (8 * k)) & 0xff;
            h *= 1099511628211ul;
        }

        return h;
    }

    [Fact]
    public void BassKit_equals_the_compiled_plugin_bit_for_bit()
    {
        foreach (JsonElement c in Reference("basskit-reference.json").EnumerateArray())
        {
            int rate = c.GetProperty("rate").GetInt32(), frames = c.GetProperty("frames").GetInt32();
            double[] p = [.. c.GetProperty("params").EnumerateArray().Select(v => (double)(float)v.GetDouble())];
            BassKitCore core = new(rate, p[0], p[1], p[2], p[3]);
            (double[] l, double[] r) = Signal(frames);
            double[] outL = new double[frames], outR = new double[frames];
            for (int i = 0; i < frames; i++)
            {
                double a = l[i], b = r[i];
                core.Next(ref a, ref b);
                outL[i] = a;
                outR[i] = b;
            }

            ulong h = 1469598103934665603ul;
            foreach (double v in outL) h = Fnv(h, v);
            foreach (double v in outR) h = Fnv(h, v);
            string name = c.GetProperty("name").GetString()!;
            string[] samples = [.. c.GetProperty("samples").EnumerateArray().Select(v => v.GetString()!)];
            for (int i = 0, k = 0; i < frames; i += 97, k++)
            {
                string want = $"{(ulong)BitConverter.DoubleToInt64Bits(outL[i]):x16}:{(ulong)BitConverter.DoubleToInt64Bits(outR[i]):x16}";
                Assert.True(want == samples[k], $"{name}: frame {i}: {want} against the plugin's {samples[k]}");
            }

            Assert.Equal(c.GetProperty("hash").GetString(), h.ToString("x16", System.Globalization.CultureInfo.InvariantCulture));
            Assert.Contains(outL, v => Math.Abs(v) > 1e-3);
        }
    }
}
