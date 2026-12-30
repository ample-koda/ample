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
        SpecData spec = Ample.Docs.SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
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
            using (IContinuousRun before = await renderer.StartRunAsync(Request(null), CancellationToken.None)) old = End(Sound(before, Request(null)));
            foreach (PluginParam p in plugin.Params.Take(40))
            {
                double share = p.Default > (p.Min + p.Max) / 2 ? 0.2 : 0.8;
                RenderRequest one = Request(null), two = Request(FormattableString.Invariant($"{p.Id} {p.Min + ((p.Max - p.Min) * share):0.####}"));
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

            RenderRequest Request(string? setting)
            {
                string text = $"plugin-effect p {{\n  from a.audio -> in\n  plugin \"{plugin.Id}\"\n" + (setting is null ? string.Empty : $"  settings {{\n    {setting}\n  }}\n") + "}\n";
                return new RenderRequest(Parser.Parse(text, spec).Blocks.Single(b => b.Name == "p"), spec.Templates["plugin-effect"], Rate, Rate, 1, 1, new HashSet<int> { 1 },
                    new Dictionary<string, byte[]>(), 5, NoProject);
            }
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    });

    // how far two sounds are apart, as a share of the second
    private static double Off(float[] sound, float[] wanted)
    {
        double apart = 0, whole = 1e-9;
        for (int i = 0; i < Math.Min(sound.Length, wanted.Length); i++)
        {
            apart += Math.Pow(sound[i] - wanted[i], 2);
            whole += Math.Pow(wanted[i], 2);
        }

        return Math.Sqrt(apart / whole);
    }
}
