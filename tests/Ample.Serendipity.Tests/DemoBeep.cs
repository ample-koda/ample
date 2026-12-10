using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Writes a listening demo with beeps that mark what was done. Earphone friendly: the music is turned down a little and a beep is a soft-edged 1 kHz tone of
/// about -17 dBFS, so nothing clips and nothing jumps out.
/// </summary>
internal static class DemoBeep
{
    private const int Rate = 44100;
    private const float Music = 0.8f, Level = 0.14f;

    /// <summary>Writes stereo frames; each beep time is in seconds.</summary>
    public static void Save(string path, float[] frames, IEnumerable<double> beeps)
    {
        short[] pcm = [.. frames.Select(v => (short)Math.Clamp(v * Music * 32767, short.MinValue, short.MaxValue))];
        foreach (double at in beeps)
        {
            int length = Rate * 7 / 100, fade = Rate / 100, first = (int)(at * Rate);
            for (int f = 0; f < length && 2 * (first + f) + 1 < pcm.Length; f++)
            {
                double edge = Math.Min(1.0, Math.Min(f, length - f) / (double)fade);
                int tone = (int)(Level * 32767 * edge * Math.Sin(2 * Math.PI * 1000 * f / Rate));
                for (int c = 0; c < 2; c++)
                {
                    int i = (2 * (first + f)) + c;
                    pcm[i] = (short)Math.Clamp(pcm[i] + tone, short.MinValue, short.MaxValue);
                }
            }
        }

        using WaveFileWriter w = new(path, new WaveFormat(Rate, 16, 2));
        w.WriteSamples(pcm, 0, pcm.Length);
    }
}
