using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests;

public sealed partial class ForeignPluginRealTests
{
    private const int SoundPiece = 2048, SoundPieces = 22;   // a second
    private const int Rounds = 8, ManyRounds = 26, Settled = 2;   // the first rounds are left out: smoothing begins at another place in a plugin that just started, with or without a jump
    private static readonly int[] Chord = [60, 67];
    private static readonly double[] Bands = [63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];

    // The same second from the same place, again and again: once with a rest until it is silent between two rounds, once with a jump. What the rests give is what the jumps have to give.
    // A plugin that repeats itself is compared sample by sample. One with free oscillators or noise is compared by its mean level in every band over many
    // rounds, within what such a mean can differ by the spread of the rounds themselves
    [RealPluginFact]
    public Task A_plugin_sounds_the_same_after_a_jump() => WithPluginsAsync(async (plugins, _) =>
    {
        List<string> exactly = [], wrong = [];
        foreach (InstalledPlugin plugin in plugins.Where(p => p.Foreign is not null))
        {
            // as it starts, and with a value that CHOW Tape Model as VST3 lost at a jump
            foreach (PluginParam? turned in plugin.Params.Where(p => p.Name == "Azimuth").Prepend(null))
            {
                Dictionary<string, double> values = turned is null ? [] : new() { [turned.WireKey] = turned.Min + ((turned.Max - turned.Min) * 0.8) };
                string name = plugin.Id + (turned is null ? string.Empty : " with " + turned.Name);
                float[][] rests = await RoundsAsync(plugin, values, Rounds, jump: false), jumps = await RoundsAsync(plugin, values, Rounds, jump: true);
                Assert.All(rests.Concat(jumps), sound => Assert.True(Peak(sound) > 0.001, name + " made no sound in a round"));
                float[][] own = rests[Settled..], after = jumps[Settled..];
                double itself = own.Max(sound => Off(sound, own[0]));
                if (itself < 0.001)
                {
                    double off = after.Max(sound => Off(sound, own[0]));
                    Say(FormattableString.Invariant($"{name}: sample by sample, {off:0.#####} after a jump, {itself:0.#####} without one"));
                    exactly.Add(name);
                    if (off > 0.005) wrong.Add(name);
                    continue;
                }

                rests = await RoundsAsync(plugin, values, ManyRounds, jump: false);
                jumps = await RoundsAsync(plugin, values, ManyRounds, jump: true);
                (double most, string where) = MeansApart(rests[Settled..], jumps[Settled..]);
                Say(FormattableString.Invariant($"{name}: by its mean levels, {where} is the band that differs most; two rounds without a jump differ {itself:0.##}"));
                if (most > 1) wrong.Add(name);
            }
        }

        Assert.True(wrong.Count == 0, "another sound after a jump: " + string.Join(", ", wrong));
        Assert.NotEmpty(exactly);
    });

    private static async Task<float[][]> RoundsAsync(InstalledPlugin plugin, Dictionary<string, double> values, int count, bool jump)
    {
        bool effect = plugin.Kind == "effect";
        PluginSetup setup = new(Rate, SoundPiece, 120, 7, values, null);
        using PluginProcess running = await PluginProcess.StartAsync(plugin, setup, TimeSpan.FromSeconds(60), CancellationToken.None);
        List<float[]> rounds = [];
        for (int round = 0; round < count; round++)
        {
            Random random = new(5);
            List<float> made = [];
            for (int i = 0; i < SoundPieces; i++)
            {
                float[] noise = [.. Enumerable.Range(0, 2 * SoundPiece).Select(_ => (float)((random.NextDouble() * 0.6) - 0.3))];
                made.AddRange(await PieceAsync(i, playing: true, noise));
            }

            rounds.Add([.. made]);
            if (jump) await running.ResetAsync(CancellationToken.None);
            else for (int i = 0; i < 6 * SoundPieces; i++) await PieceAsync(SoundPieces + i, playing: false, new float[2 * SoundPiece]);
        }

        return [.. rounds];

        // the notes begin with the round, and end with it when no jump does that
        Task<float[]> PieceAsync(int piece, bool playing, float[] input)
        {
            JsonArray events = [PlaceOf(piece, playing)];
            if (!effect && (piece is 0 or SoundPieces)) foreach (int note in Chord) events.Add(PluginRender.NoteEvent(0, playing, note, 100));
            return running.ProcessAsync(SoundPiece, events, effect ? input : null, null, CancellationToken.None);
        }
    }

    private static JsonObject PlaceOf(int piece, bool playing) => new()
    {
        ["at"] = 0,
        ["type"] = "transport",
        ["tempo"] = 120,
        ["num"] = 4,
        ["den"] = 4,
        ["frame"] = (long)piece * SoundPiece,
        ["beats"] = (double)piece * SoundPiece / Rate * 2,
        ["playing"] = playing ? 1 : 0,
    };

    // how far the mean level of each band lies apart, as a part of what it may: five times the error of such a mean, and a tenth of a decibel
    private static (double Most, string Where) MeansApart(float[][] rests, float[][] jumps)
    {
        double[][] own = [.. rests.Select(Levels)], after = [.. jumps.Select(Levels)];
        double most = 0;
        string where = string.Empty;
        for (int band = 0; band < own[0].Length; band++)
        {
            (double mean, double error) = Mean([.. own.Select(l => l[band])]);
            (double other, double its) = Mean([.. after.Select(l => l[band])]);
            double off = Math.Abs(mean - other), limit = (5 * Math.Sqrt((error * error) + (its * its))) + 0.1;
            if (off / limit <= most) continue;
            most = off / limit;
            where = FormattableString.Invariant($"{Bands[band % Bands.Length]} Hz of {Sides[band / Bands.Length]} with {off:0.##} dB (limit {limit:0.##})");
        }

        return (most, where);
    }

    private static readonly string[] Sides = ["the left", "the right", "their difference"];

    private static (double Mean, double Error) Mean(double[] values)
    {
        double mean = values.Average();
        return (mean, Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (values.Length - 1) / values.Length));
    }

    // the level in decibel of the left, the right and what differs between them, in every band
    private static double[] Levels(float[] sound)
    {
        List<double> levels = [];
        foreach ((double left, double right) in new[] { (1.0, 0.0), (0.0, 1.0), (0.5, -0.5) })
        {
            foreach (double band in Bands)
            {
                // a band of an octave
                double w = 2 * Math.PI * band / Rate, alpha = Math.Sin(w) / 2.8, a0 = 1 + alpha;
                double a1 = -2 * Math.Cos(w) / a0, a2 = (1 - alpha) / a0, b0 = alpha / a0;
                double x1 = 0, x2 = 0, y1 = 0, y2 = 0, sum = 0;
                for (int i = 0; i + 1 < sound.Length; i += 2)
                {
                    double x = (left * sound[i]) + (right * sound[i + 1]), y = (b0 * (x - x2)) - (a1 * y1) - (a2 * y2);
                    (x2, x1, y2, y1) = (x1, x, y1, y);
                    sum += y * y;
                }

                levels.Add(Math.Max(-70, 10 * Math.Log10((sum / (sound.Length / 2)) + 1e-12)));
            }
        }

        return [.. levels];
    }
}
