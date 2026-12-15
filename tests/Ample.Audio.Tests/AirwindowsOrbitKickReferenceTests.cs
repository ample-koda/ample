using System.Runtime.CompilerServices;
using System.Text.Json;
using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>
/// OrbitKick against the original plugin, compiled as it is (tools/airwindows-reference): the same fixed signal through the plugin's own double path and through the
/// port's core. On Linux, where the plugin was compiled and .NET calls the same libm for cos and cbrt, the doubles are equal bit for bit (a hash over all of them
/// and every 97th frame). On another system the cos and cbrt of the C library can differ in the last place, so the frames are compared to a relative 1e-9.
/// </summary>
public sealed class AirwindowsOrbitKickReferenceTests
{
    private static string Here([CallerFilePath] string path = "") => path;

    private static JsonElement Reference()
    {
        string root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", ".."));
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "spec-tests", "airwindows", "orbitkick-reference.json"))).RootElement.GetProperty("cases");
    }

    // the signal of orbitkick-ref.cpp: silence, a triangle of 801 frames with a little noise, silence again (integers only)
    private static (double[] Left, double[] Right) Signal(int frames)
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
    public void OrbitKick_equals_the_compiled_plugin()
    {
        bool kicked = false;
        foreach (JsonElement c in Reference().EnumerateArray())
        {
            int rate = c.GetProperty("rate").GetInt32(), frames = c.GetProperty("frames").GetInt32();
            double[] p = [.. c.GetProperty("params").EnumerateArray().Select(v => (double)(float)v.GetDouble())];
            OrbitKickCore core = new(rate, p[0], p[1], p[2], p[3], p[4], p[5], SampleMath.Legacy);   // the compiled plugin uses the C library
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
                string[] want = samples[k].Split(':');
                double wl = BitConverter.Int64BitsToDouble((long)ulong.Parse(want[0], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture));
                double wr = BitConverter.Int64BitsToDouble((long)ulong.Parse(want[1], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture));
                if (OperatingSystem.IsLinux())
                {
                    Assert.True(outL[i] == wl && outR[i] == wr, $"{name}: frame {i}: {outL[i]:R}:{outR[i]:R} against the plugin's {wl:R}:{wr:R}");
                }
                else
                {
                    Assert.True(Math.Abs(outL[i] - wl) <= 1e-9 * (Math.Abs(wl) + 1e-3) && Math.Abs(outR[i] - wr) <= 1e-9 * (Math.Abs(wr) + 1e-3), $"{name}: frame {i}");
                }
            }

            if (OperatingSystem.IsLinux()) Assert.Equal(c.GetProperty("hash").GetString(), h.ToString("x16", System.Globalization.CultureInfo.InvariantCulture));
            kicked |= outL.Any(v => Math.Abs(v) > 1e-3);
        }

        Assert.True(kicked);
    }
}
