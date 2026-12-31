using System.IO;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>A build with real plugins, with the plugin host of now and with one of before.</summary>
public sealed partial class ForeignPluginRealTests
{
    private static readonly bool[] BothHosts = [true, false], OneHost = [false], OldHost = [true];

    // Another plugin host makes the takes of old songs again (its files are in the print of a take), so they have to sound the same. The host of before is in the folder "glue-before"
    // of the test folder; without it there is nothing to compare with. The way of a song of before ample 4 (the old host for VST3) and that of now
    [RealPluginFact("..\\glue-before")]
    public Task A_build_sounds_the_same_with_the_plugin_host_of_before() => WithTheHostOfBeforeAsync(f => f == "vst3" ? BothHosts : OneHost, RendersAsync);

    // the same with the whole build of a song of ample 3, that asks for its plugins as every song of then did
    [RealPluginFact("..\\glue-before")]
    public Task A_song_of_ample_3_builds_the_same_with_the_plugin_host_of_before() => WithTheHostOfBeforeAsync(f => f == "vst3" ? OldHost : OneHost, SongsAsync);

    private Task WithTheHostOfBeforeAsync(Func<string, bool[]> hosts, Func<InstalledPlugin, Task<float[][]>> renders) => WithPluginsAsync(async (plugins, _) =>
    {
        string glueNow = Path.GetFullPath("glue", Dir!), glueBefore = Path.GetFullPath("glue-before", Dir!);   // WithPluginsAsync puts the variable back
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_GLUE", glueBefore);   // test-pattern-ok: the class is in the collection that runs alone, and WithPluginsAsync puts it back
        (IReadOnlyList<InstalledPlugin> before, IReadOnlyList<string> problems) = PluginCatalog.Scan();
        Assert.Empty(problems);
        List<string> wrong = [];
        int compared = 0;
        foreach (InstalledPlugin now in plugins.Where(p => p.Foreign is not null))
        {
            InstalledPlugin then = before.Single(p => p.Id == now.Id && p.Kind == now.Kind);
            Assert.StartsWith(glueBefore, then.Program, StringComparison.OrdinalIgnoreCase);
            Assert.StartsWith(glueNow + Path.DirectorySeparatorChar, now.Program, StringComparison.OrdinalIgnoreCase);
            foreach (bool old in hosts(now.Foreign!.Format))
            {
                if (now.With(old) is not { } one || then.With(old) is not { } other) continue;
                string name = one.Id + (old ? " (before ample 4)" : string.Empty);
                Environment.SetEnvironmentVariable("AMPLE_PLUGIN_GLUE", glueBefore);   // test-pattern-ok: the class is in the collection that runs alone, and WithPluginsAsync puts it back
                float[][] wanted = await renders(other);
                Environment.SetEnvironmentVariable("AMPLE_PLUGIN_GLUE", glueNow);   // test-pattern-ok: the class is in the collection that runs alone, and WithPluginsAsync puts it back
                float[][] sound = await renders(one);
                compared++;
                // the old host for VST3 gives many plugins no sound at all (it does not switch their outputs on): silent then is silent now, to the sample
                if (wanted.All(s => s.Max(Math.Abs) <= 0.001f))
                {
                    double loudest = sound.Max(s => (double)s.Max(Math.Abs)), was = wanted.Max(s => (double)s.Max(Math.Abs));
                    Say(FormattableString.Invariant($"{name}: silent with the host of before (peak {was:0.######}), peak {loudest:0.######} now"));
                    if (wanted.Zip(sound).Any(p => !p.First.AsSpan().SequenceEqual(p.Second))) wrong.Add(name + " (silent before)");
                    continue;
                }

                (string? off, string? line) = SoundComparison.Exactly(wanted, sound);
                // one that never plays the same twice: every render is a program of its own, with one round
                if (line is null) (off, line) = SoundComparison.ByLevels([.. wanted.Select(Rounds)], [.. sound.Select(Rounds)]);
                Say($"{name}: {line}");
                if (off is not null) wrong.Add($"{name} ({off})");
            }
        }

        Assert.NotEqual(0, compared);
        Assert.True(wrong.Count == 0, "another sound with the plugin host of now: " + string.Join("; ", wrong));

        static float[][] Rounds(float[] sound) => [.. Enumerable.Repeat(sound, SoundComparison.Settled + 2)];
    });

    // every build in a project of its own, so that no take of an earlier one is taken
    private static async Task<float[][]> SongsAsync(InstalledPlugin plugin)
    {
        bool effect = plugin.Kind == "effect";
        string song = "composition \"old\" { ample 3  tempo 120  master-seed 7 }\n\nmidi-clip n at 1 for 1 {\n  notes \"1:0:2:60:100\"\n}\n\n"
            + (effect ? "synth s at 1 for 1 {\n  from n.notes -> notes\n  wave saw\n}\n\n" : string.Empty)
            + $"{(effect ? "plugin-effect" : "plugin-instrument")} p at 1 for 1 {{\n  plugin \"{plugin.Id}\"\n  from {(effect ? "s.audio -> audio" : "n.notes -> notes")}\n}}\n\n"
            + "master final {\n  from p.audio -> audio\n}\n";
        List<float[]> made = [];
        for (int i = 0; i < Programs; i++)
        {
            string folder = Path.Combine(Path.GetTempPath(), "ample-real-song-" + Guid.NewGuid().ToString("N"));
            IPluginInstrumentHost? host = PluginInstrumentRenderer.Host;
            try
            {
                StandardHost.Install();
                using StudioSession studio = await StudioSession.OpenAsync(folder, Ample.Testing.RepoRoot.Folder);
                Assert.DoesNotContain(studio.Parse(song).Diagnostics, d => d.Severity == Severity.Error);
                made.Add(await BuiltAsync(studio, song));
            }
            finally
            {
                PluginInstrumentRenderer.Host = host;
                try
                {
                    Directory.Delete(folder, true);
                }
                catch (IOException)
                {
                    // the project still writes: the folder stays in the temp folder
                }
            }
        }

        return [.. made];
    }

    private static async Task<float[][]> RendersAsync(InstalledPlugin plugin)
    {
        List<float[]> made = [];
        for (int i = 0; i < Programs; i++)
        {
            bool effect = plugin.Kind == "effect";
            IBlockRenderer renderer = effect ? new StandardEffectRenderer(plugin) : new StandardRenderer(plugin);
            RenderRequest request = effect ? EffectOf(plugin, null) with { Inputs = new Dictionary<string, byte[]> { ["in"] = NoiseTake() } } : InstrumentOf(plugin);
            byte[] audio = (await renderer.RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data;
            (float[] left, float[] right, _, _) = FloatTake.Decode(audio);
            made.Add([.. left.SelectMany((l, at) => new[] { l, right[at] })]);
        }

        return [.. made];
    }

    // a second of noise, always the same
    private static byte[] NoiseTake()
    {
        Random random = new(5);
        float[] left = [.. Enumerable.Range(0, Rate).Select(_ => (float)(random.NextDouble() - 0.5) * 0.5f)], right = [.. left.Reverse()];
        return FloatTake.Encode(left, right, Rate);
    }
}
