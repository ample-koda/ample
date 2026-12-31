using System.Diagnostics;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Serendipity.Tests;

public sealed partial class ForeignPluginRealTests
{
    // Pins: an effect that goes on with another value has the delay of one that was started with it, else its sound lies at another place in the song; and it sounds as that one:
    // CHOW Tape Model kept the sound of the old azimuth when it was switched off and on after it got the new one
    [RealPluginFact]
    public Task An_effect_that_plays_on_with_another_value_is_as_a_fresh_one() => WithPluginsAsync(async (plugins, _) =>
    {
        InstalledPlugin[] effects = [.. plugins.Where(p => p.Kind == "effect" && p.Foreign is not null && !p.OldHost)];
        Assert.NotEmpty(effects);
        List<string> wrong = [];
        foreach (InstalledPlugin plugin in effects)
        {
            StandardEffectRenderer renderer = new(plugin);
            Random random = new(5);
            float[] noise = [.. Enumerable.Range(0, 2 * Rate).Select(_ => (float)((random.NextDouble() * 0.6) - 0.3))];
            int wentOn = 0;
            float[] old;
            using (IContinuousRun before = await renderer.StartRunAsync(EffectOf(plugin, null), CancellationToken.None)) old = End(Sound(before, EffectOf(plugin, null)));
            foreach (PluginParam p in plugin.Params.Take(40))
            {
                RenderRequest one = EffectOf(plugin, null), two = EffectOf(plugin, Turned(p));
                using ContinuousRuns runs = new();
                IContinuousRun first = await runs.BorrowAsync(renderer, one, CancellationToken.None);
                Sound(first, one);
                runs.Return("p", renderer.RunKey(one), first);
                long begun = Stopwatch.GetTimestamp();
                using IContinuousRun turned = await runs.BorrowAsync(renderer, two, CancellationToken.None);
                double ms = Stopwatch.GetElapsedTime(begun).TotalMilliseconds;
                bool same = ReferenceEquals(first, turned);
                float[] heard = Sound(turned, two);
                double all = Stopwatch.GetElapsedTime(begun).TotalMilliseconds;
                using IContinuousRun fresh = await renderer.StartRunAsync(two, CancellationToken.None), other = await renderer.StartRunAsync(two, CancellationToken.None);
                float[] wanted = Sound(fresh, two), again = Sound(other, two);
                Say(FormattableString.Invariant(
                    $"{plugin.Id} {p.Name}: {(same ? "goes on" : "started again")} after {ms:0} ms, with a second of sound {all:0} ms"));
                Say(FormattableString.Invariant(
                    $"   delay {turned.LatencyFrames}, fresh {fresh.LatencyFrames}; difference {Off(heard, wanted):0.####}, of two fresh ones {Off(again, wanted):0.####}"));
                if (same) wentOn++;
                double toFresh = Off(End(heard), End(wanted)), moved = Off(End(wanted), old), jumped = Off(End(Sound(fresh, two)), End(wanted));
                // a slow swing (Wow, Flutter) stands elsewhere after every jump, so its sound says nothing here
                if (jumped > 0.05 && jumped > moved / 2) Say(FormattableString.Invariant($"   not compared: {jumped:0.###} from itself after a jump, {toFresh:0.###} from a fresh one"));
                else if (moved > 0.05 && toFresh > moved / 2)
                {
                    wrong.Add(FormattableString.Invariant($"{plugin.Id} {p.Name}: {toFresh:0.###} from a fresh one, which is {moved:0.###} from the old value"));
                }

                if (turned.LatencyFrames != fresh.LatencyFrames) wrong.Add($"{plugin.Id} {p.Name}: {turned.LatencyFrames}, fresh {fresh.LatencyFrames}");
            }

            // the last quarter of the second: what a plugin does in its first moments differs between a start and a jump
            static float[] End(float[] sound) => sound[(sound.Length * 3 / 4)..];

            if (wentOn == 0) wrong.Add(plugin.Id + " started again for every knob");

            float[] Sound(IContinuousRun run, RenderRequest request)
            {
                run.Begin(request, Rate, 0);
                List<float> made = [];
                int piece = 2 * run.BlockFrames;
                for (int at = 0; at + piece <= noise.Length; at += piece) made.AddRange(run.Play(noise[at..(at + piece)], null));
                return [.. made];
            }
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    });

    // Pins: CHOW Tape Model as VST3 went back to the sound without its azimuth after every jump, while the song and the window showed the azimuth
    [RealPluginFact]
    public Task An_effect_keeps_the_sound_of_its_values_after_a_jump() => WithPluginsAsync(async (plugins, _) =>
    {
        List<string> lost = [];
        int moved = 0;
        foreach (InstalledPlugin plugin in plugins.Where(p => p.Kind == "effect" && p.Foreign is not null && !p.OldHost))
        {
            StandardEffectRenderer renderer = new(plugin);
            using IContinuousRun plain = await renderer.StartRunAsync(EffectOf(plugin, null), CancellationToken.None);
            float[] without = LastQuarter(plain, EffectOf(plugin, null));
            foreach (PluginParam p in plugin.Params.Take(40))
            {
                RenderRequest set = EffectOf(plugin, Turned(p));
                using IContinuousRun run = await renderer.StartRunAsync(set, CancellationToken.None);
                float[] before = LastQuarter(run, set);
                if (Off(before, without) < 0.02) continue;   // this knob does nothing here
                moved++;
                float[] after = LastQuarter(run, set);
                Say(FormattableString.Invariant($"{plugin.Id} {p.Name}: after a jump {Off(after, before):0.####} from before it, {Off(after, without):0.####} from the sound without the value"));
                if (!MovesByItself.Contains(p.Name) && Off(after, before) > 0.05) lost.Add(plugin.Id + " " + p.Name);
            }
        }

        Assert.NotEqual(0, moved);
        Assert.True(lost.Count == 0, "another sound after a jump: " + string.Join(", ", lost));
    });

    // what turns in the plugin by its own clock is at another place after a jump, also as CLAP
    private static readonly string[] MovesByItself = ["Flutter Depth", "Wow Depth", "FX Parameter 8", "FX Type"];

    // Pins: a value that is only in the state of the plugin (a preset, no line in the song) keeps its sound too
    [RealPluginFact("CHOWTapeModel.vst3")]
    public Task An_effect_keeps_the_sound_of_its_state_after_a_jump() => WithPluginsAsync(async (plugins, _) =>
    {
        int heard = 0;
        foreach (InstalledPlugin plugin in plugins.Where(p => p.Kind == "effect" && p.Foreign is not null && !p.OldHost))
        {
            if (!plugin.Params.Any(p => p.Name == "Azimuth")) continue;
            byte[]? own;
            PluginSetup setup = new(Rate, 2048, 120, 0, new Dictionary<string, double>(), null);
            using (PluginProcess running = await PluginProcess.StartAsync(plugin, setup, TimeSpan.FromSeconds(60), CancellationToken.None)) own = await running.GetStateAsync(CancellationToken.None);
            byte[] state = WithAzimuth(own!);

            StandardEffectRenderer renderer = new(plugin);
            RenderRequest none = EffectOf(plugin, null), preset = EffectOf(plugin, null, state);
            using IContinuousRun plain = await renderer.StartRunAsync(none, CancellationToken.None);
            using IContinuousRun run = await renderer.StartRunAsync(preset, CancellationToken.None);
            float[] without = LastQuarter(plain, none), before = LastQuarter(run, preset), after = LastQuarter(run, preset);
            Say(FormattableString.Invariant($"{plugin.Id} state: {Off(before, without):0.####} from the sound without it; after a jump {Off(after, before):0.####} from before it"));
            Assert.True(Off(before, without) > 0.1, plugin.Id + ": the state is not heard at all");
            Assert.True(Off(after, before) < 0.02, plugin.Id + ": the sound of the state is lost after a jump");
            heard++;
        }

        Assert.NotEqual(0, heard);
    });

    // three values of one knob in a block: as VST3 they are the points of one queue, and the plugin has to end at the last one, as its CLAP does
    [RealPluginFact]
    public Task Several_values_of_one_knob_in_a_block_end_at_the_last() => WithPluginsAsync(async (plugins, _) =>
    {
        const int Piece = 2048;
        List<string> wrong = [];
        int heard = 0;
        foreach (InstalledPlugin plugin in plugins.Where(p => p.Kind == "effect" && p.Foreign is not null && !p.OldHost))
        {
            // a knob where the first and the last value sound different; which ones do depends on the effect that is on
            float[] last = [], first = [];
            PluginParam? found = null;
            foreach (PluginParam one in plugin.Params.Where(p => p.Name == "Dry/Wet" || p.Name.StartsWith("FX Parameter", StringComparison.Ordinal)))
            {
                (first, last) = (await PlayAsync(one, [(Piece, [(0, At(one, 0.9))])]), await PlayAsync(one, [(Piece, [(0, At(one, 0.5))])]));
                if (Off(first[(12 * Piece)..], last[(12 * Piece)..]) <= 0.1) continue;
                found = one;
                break;
            }

            if (found is not { } knob) continue;
            (int At, double Value)[] points = [(0, At(knob, 0.9)), (704, At(knob, 0.1)), (1408, At(knob, 0.5))];   // Surge XT Effects works in pieces of 32 frames
            float[] together = await PlayAsync(knob, [(Piece, points)]);
            float[] spread = await PlayAsync(knob, [.. points.Select((p, i) => ((i < 2 ? points[i + 1].At : Piece) - p.At, new[] { (0, p.Value) }))]);
            Range block = ..(2 * Piece), later = (12 * Piece)..;
            Say(FormattableString.Invariant($"{plugin.Id} {knob.Name}, three values in a block: {Off(together[block], spread[block]):0.####} from the same values in blocks of their own"));
            foreach ((string part, Range at) in new[] { ("in the block", block), ("after it", later) })
            {
                double toLast = Off(together[at], last[at]), toFirst = Off(together[at], first[at]);
                Say(FormattableString.Invariant($"{plugin.Id} {knob.Name}, {part}: {toLast:0.####} from only the last, {toFirst:0.####} from only the first"));
            }

            if (Off(together[later], last[later]) > 0.05) wrong.Add(plugin.Id);
            heard++;

            // half a second, the block or blocks with the values, and half a second more; gives what sounds from the values on
            async Task<float[]> PlayAsync(PluginParam turned, (int Frames, (int At, double Value)[] Values)[] blocks)
            {
                PluginSetup setup = new(Rate, Piece, 120, 7, new Dictionary<string, double>(), null);
                using PluginProcess running = await PluginProcess.StartAsync(plugin, setup, TimeSpan.FromSeconds(60), CancellationToken.None);
                Random random = new(5);
                List<float> made = [];
                for (int i = 0; i < 11; i++) await NextAsync(Piece, []);
                made.Clear();
                foreach ((int frames, (int At, double Value)[] values) in blocks) await NextAsync(frames, values);
                for (int i = 0; i < 11; i++) await NextAsync(Piece, []);
                return [.. made];

                async Task NextAsync(int frames, (int At, double Value)[] values)
                {
                    System.Text.Json.Nodes.JsonArray events =
                    [
                        .. values.Select(v => new System.Text.Json.Nodes.JsonObject { ["at"] = v.At, ["type"] = "param", ["id"] = turned.WireKey, ["value"] = v.Value }),
                    ];
                    float[] noise = [.. Enumerable.Range(0, 2 * frames).Select(_ => (float)((random.NextDouble() * 0.6) - 0.3))];
                    made.AddRange((await running.ProcessAsync(frames, events, noise, null, CancellationToken.None))[..(2 * frames)]);
                }
            }
        }

        Assert.NotEqual(0, heard);
        Assert.True(wrong.Count == 0, "does not end at the last value: " + string.Join(", ", wrong));
    });

    // a bend is a parameter in VST3 too, and a plugin can read only the last point of a queue: then a bend inside a block would come in one step
    [RealPluginFact("Dexed.vst3")]   // the one that starts the same each time; a folder with only effects has none
    public Task Several_bends_in_a_block_all_reach_an_instrument() => WithPluginsAsync(async (plugins, _) =>
    {
        const int Piece = 2048;
        List<string> wrong = [];
        int heard = 0;
        foreach (InstalledPlugin plugin in plugins.Where(p => p.Kind == "instrument" && p.Foreign?.Format == "vst3" && !p.OldHost))
        {
            (int At, double Value)[] bends = [(0, 1), (704, -1), (1408, 0.5)];
            (int, (int, double)[])[] apart = [.. bends.Select((p, i) => ((i < 2 ? bends[i + 1].At : Piece) - p.At, new[] { (0, p.Value) }))];
            float[] together = await PlayAsync((Piece, bends)), spread = await PlayAsync(apart), again = await PlayAsync(apart), last = await PlayAsync((Piece, [(0, 0.5)]));
            // Surge XT and OB-Xf let their oscillators drift, so two starts differ by themselves (measured: 0.3 to 1.5); only a plugin that starts the same each time can tell
            double off = Off(together, spread), own = Off(again, spread), bent = Off(last, spread);
            Say(FormattableString.Invariant($"{plugin.Id}, three bends in a block: {off:0.####} from the same bends in blocks of their own"));
            Say(FormattableString.Invariant($"{plugin.Id}: two starts {own:0.####}; only the last bend {bent:0.####}"));
            if (own > 0.001 || bent < 0.05) continue;
            heard++;
            if (off > 0.01) wrong.Add(plugin.Id);

            // a note of half a second, then the block or blocks with the bends; gives those
            async Task<float[]> PlayAsync(params (int Frames, (int At, double Value)[] Bends)[] blocks)
            {
                PluginSetup setup = new(Rate, Piece, 120, 7, new Dictionary<string, double>(), null);
                using PluginProcess running = await PluginProcess.StartAsync(plugin, setup, TimeSpan.FromSeconds(60), CancellationToken.None);
                List<float> made = [];
                System.Text.Json.Nodes.JsonObject note = new() { ["at"] = 0, ["type"] = "on", ["note"] = 48, ["velocity"] = 100 };
                for (int i = 0; i < 11; i++) await running.ProcessAsync(Piece, i == 0 ? [note] : [], null, null, CancellationToken.None);
                foreach ((int frames, (int At, double Value)[] values) in blocks)
                {
                    System.Text.Json.Nodes.JsonArray events = [.. values.Select(v => new System.Text.Json.Nodes.JsonObject { ["at"] = v.At, ["type"] = "bend", ["value"] = v.Value })];
                    made.AddRange((await running.ProcessAsync(frames, events, null, null, CancellationToken.None))[..(2 * frames)]);
                }

                return [.. made];
            }
        }

        Assert.NotEqual(0, heard);
        Assert.True(wrong.Count == 0, "does not get every bend: " + string.Join(", ", wrong));
    });

    private static double At(PluginParam knob, double part) => knob.Min + ((knob.Max - knob.Min) * part);

    // a jump is no edit: the plugin says the same state and the same latency after it. That does not prove the same sound
    [RealPluginFact]
    public Task A_jump_keeps_the_state_and_the_latency_of_a_plugin() => WithPluginsAsync(async (plugins, _) =>
    {
        List<string> wrong = [];
        int same = 0;
        foreach (InstalledPlugin plugin in plugins.Where(p => p.Foreign is not null && !p.OldHost))
        {
            Dictionary<string, double> values = plugin.Params.Take(8).ToDictionary(p => p.WireKey, p => p.Default > (p.Min + p.Max) / 2 ? p.Min : p.Max);
            using PluginProcess running = await PluginProcess.StartAsync(plugin, new PluginSetup(Rate, 2048, 120, 7, values, null), TimeSpan.FromSeconds(60), CancellationToken.None);
            float[]? input = plugin.Kind == "effect" ? new float[4096] : null;
            async Task<byte[]> StateAsync()
            {
                for (int i = 0; i < 20; i++) await running.ProcessAsync(2048, [], input, null, CancellationToken.None);
                return await running.GetStateAsync(CancellationToken.None) ?? [];
            }

            int latency = running.Latency;
            await StateAsync();
            byte[] first = await StateAsync(), before = await StateAsync();
            await running.ResetAsync(CancellationToken.None);
            byte[] after = await StateAsync();
            bool still = first.AsSpan().SequenceEqual(before), kept = before.AsSpan().SequenceEqual(after);
            Say($"{plugin.Id}: a state of {before.Length} bytes, the same without a jump: {still}, after a jump: {kept}, latency {latency} and {running.Latency}");
            if (before.Length == 0) wrong.Add(plugin.Id + " gives no state");
            if (still && !kept) wrong.Add(plugin.Id + " has another state after a jump");
            if (running.Latency != latency) wrong.Add(plugin.Id + " has another latency after a jump");
            if (still) same++;
        }

        Assert.True(wrong.Count == 0, string.Join(" | ", wrong));
        Assert.NotEqual(0, same);   // a plugin that writes its state in another way each time says nothing here
    });

    // CHOW Tape Model writes a value into its state by a clock that runs only with its window, so the test writes it: the text of the state is behind "VC2!" and its length
    private static byte[] WithAzimuth(byte[] state)
    {
        byte[] none = System.Text.Encoding.ASCII.GetBytes("<PARAM id=\"azimuth\"/>"), set = System.Text.Encoding.ASCII.GetBytes("<PARAM id=\"azimuth\" value=\"45.0\"/>");
        int at = state.AsSpan().IndexOf(none), length = state.AsSpan().IndexOf("VC2!"u8) + 4;
        Assert.True(at > 0 && length > 3, "the state of CHOW Tape Model looks different");
        byte[] made = [.. state.AsSpan(0, at), .. set, .. state.AsSpan(at + none.Length)];
        BitConverter.TryWriteBytes(made.AsSpan(length), BitConverter.ToInt32(state, length) + set.Length - none.Length);
        // the glue's own mark, with the page of the window
        if (made.AsSpan().StartsWith("AMPLE"u8)) BitConverter.TryWriteBytes(made.AsSpan(8), BitConverter.ToInt32(state, 8) + set.Length - none.Length);
        return made;
    }

    // a value far from the one the plugin starts with
    private static string Turned(PluginParam p) =>
        FormattableString.Invariant($"{p.Id} {p.Min + ((p.Max - p.Min) * (p.Default > (p.Min + p.Max) / 2 ? 0.2 : 0.8)):0.####}");

    private static RenderRequest EffectOf(InstalledPlugin plugin, string? setting, byte[]? state = null)
    {
        SpecData spec = Ample.Docs.SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        string text = $"plugin-effect p {{\n  from a.audio -> in\n  plugin \"{plugin.Id}\"\n" + (setting is null ? string.Empty : $"  settings {{\n    {setting}\n  }}\n")
            + (state is null ? string.Empty : "  state \"" + PluginBlobs.IdOf(state) + "\"\n") + "}\n";
        if (state is not null) text = PluginBlobs.Put(text, state);
        return new RenderRequest(Parser.Parse(text, spec).Blocks.Single(b => b.Name == "p"), spec.Templates["plugin-effect"], Rate, Rate, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]>(), 5, NoProject);
    }

    // plays a second of noise from the start of the block and gives the last quarter of it
    private static float[] LastQuarter(IContinuousRun run, RenderRequest request)
    {
        Random random = new(5);
        run.Begin(request, Rate, 0);
        int piece = 2 * run.BlockFrames;
        List<float> made = [];
        while (made.Count + piece <= 2 * Rate) made.AddRange(run.Play([.. Enumerable.Range(0, piece).Select(_ => (float)((random.NextDouble() * 0.6) - 0.3))], null));
        return [.. made.Skip(made.Count * 3 / 4)];
    }

    private static double Off(float[] sound, float[] wanted) => SoundComparison.Off(sound, wanted);
}
