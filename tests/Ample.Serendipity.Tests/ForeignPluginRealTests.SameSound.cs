using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests;

public sealed partial class ForeignPluginRealTests
{
    private const int SoundPiece = 2048, SoundPieces = 22;   // a second
    private const int Rounds = 8;
    private const int Programs = 8;   // the rounds of one program are no measure of how much two programs differ: OB-Xf starts each time with its voices a little
    // out of tune, while Delay Lama starts the same every time and only its rounds differ
    private static readonly int[] Chord = [60, 67];

    // The same second from the same place, again and again: once with a rest until it is silent between two rounds, once with a jump. What the rests give is what the jumps have to give.
    // SoundComparison says how the two are compared; SoundComparisonTests, what that refuses
    [RealPluginFact]
    public Task A_plugin_sounds_the_same_after_a_jump() => WithPluginsAsync(async (plugins, _) =>
    {
        List<string> exactly = [], wrong = [];
        foreach (InstalledPlugin plugin in plugins.Where(p => p.Foreign is not null))
        {
            // as it starts, and with a value that CHOW Tape Model as VST3 lost at a jump: there from the start, and set by the song later
            PluginParam? knob = plugin.Params.FirstOrDefault(p => p.Name == "Azimuth");
            foreach (string how in knob is null ? [string.Empty] : new[] { string.Empty, " with Azimuth", " with Azimuth set later" })
            {
                Dictionary<string, double> values = how.Length == 0 ? [] : new() { [knob!.WireKey] = knob.Min + ((knob.Max - knob.Min) * 0.8) };
                bool later = how.EndsWith("later", StringComparison.Ordinal);
                string name = plugin.Id + how;
                float[][] rests = await RoundsAsync(plugin, values, later, jump: false), jumps = await RoundsAsync(plugin, values, later, jump: true);
                (string? off, string? line) = SoundComparison.Exactly(rests, jumps);
                if (line is not null)
                {
                    Say($"{name}: {line}");
                    exactly.Add(name);
                    if (off is not null) wrong.Add($"{name} ({off})");
                    continue;
                }

                List<float[][]> without = [rests], with = [jumps];
                while (with.Count < Programs)
                {
                    without.Add(await RoundsAsync(plugin, values, later, jump: false));
                    with.Add(await RoundsAsync(plugin, values, later, jump: true));
                }

                (off, line) = SoundComparison.ByLevels(without, with);
                Say($"{name}: {line}");
                if (off is not null) wrong.Add($"{name} ({off})");
            }
        }

        Assert.True(wrong.Count == 0, "another sound after a jump: " + string.Join(", ", wrong));
        Assert.NotEmpty(exactly);
    });

    private static async Task<float[][]> RoundsAsync(InstalledPlugin plugin, Dictionary<string, double> values, bool later, bool jump)
    {
        bool effect = plugin.Kind == "effect";
        PluginSetup setup = new(Rate, SoundPiece, 120, 7, later ? [] : values, null);
        using PluginProcess running = await PluginProcess.StartAsync(plugin, setup, TimeSpan.FromSeconds(60), CancellationToken.None);
        if (later) foreach ((string key, double value) in values) await running.SetParamAsync(key, value, CancellationToken.None);
        List<float[]> rounds = [];
        for (int round = 0; round < Rounds; round++)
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
            else
            {
                // six seconds, and on until what rings is gone
                double last = 1;
                for (int i = 0; i < 6 * SoundPieces || (last > 1e-4 && i < 20 * SoundPieces); i++) last = Peak(await PieceAsync(SoundPieces + i, playing: false, new float[2 * SoundPiece]));
            }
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
}
