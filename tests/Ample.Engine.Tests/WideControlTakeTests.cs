using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// A control on an input above 16 of a mixer or bus did nothing, and the takes of that time have the same block. They are not taken for the sound of today: a build over an older cache
/// gives what a clean build gives. A mixer without such a control keeps the names of its takes.
/// </summary>
public sealed class WideControlTakeTests
{
    private static string Song(int version, string type, string lines) => $"composition \"wide\" {{ ample {version}  tempo 120  master-seed 7 }}\n"
        + "midi-clip a at 1 for 2 {\n  notes 1:0:3.5:40:110 2:0:3.5:43:110\n}\nsynth low {\n  wave saw\n  from a.notes -> notes\n}\nsynth high {\n  wave square\n  from a.notes -> notes\n}\n"
        + "curve sweep {\n  value lfo(2, 0, 1000)\n}\n" + type + " x {\n  inputs 17\n  from low.audio -> audio1\n  from high.audio -> audio17\n" + lines + "}\n"
        + "master out {\n  from x.audio -> audio\n}\n";

    private static async Task<BuildReport> BuildAsync(EngineRig rig, string song)
    {
        AmpleDocument parsed = EngineRig.Parse(song);
        Assert.True(parsed.Diagnostics.All(d => d.Severity != Severity.Error), string.Join(' ', parsed.Diagnostics));
        return await rig.Engine.BuildAsync(parsed);
    }

    private static PlanRecord PlanOf(EngineRig rig, BuildReport report) =>
        rig.Bank.GetPlan(rig.Bank.GetTake(report.Blocks.Single(b => b.Block == "x").TakeId!).PlanId).Plan;

    [Theory]
    [InlineData(1, "mixer", "  from sweep.level -> gain17\n")]
    [InlineData(3, "mixer", "  from sweep.level -> pan17\n")]
    [InlineData(4, "mixer", "  gain17 -20 + 18 * sweep.level\n")]
    [InlineData(4, "bus", "  from sweep.level -> gain17\n")]
    public async Task A_build_over_an_older_cache_gives_what_a_clean_build_gives(int version, string type, string control)
    {
        string song = Song(version, type, control);
        using EngineRig clean = await EngineRig.CreateAsync(), old = await EngineRig.CreateAsync();
        byte[] want = clean.Master(await BuildAsync(clean, song));
        using EngineRig without = await EngineRig.CreateAsync();
        byte[] silent = without.Master(await BuildAsync(without, Song(version, type, string.Empty)));
        Assert.NotEqual(silent, want);   // the control is heard

        // the takebank as an older program left it: the inputs are built, and the plan of the mixer without the new word has a take of another sound
        BuildReport first = await BuildAsync(old, Song(version, type, "  from sweep.level -> gain16\n")), made = await BuildAsync(clean, song);
        PlanRecord now = PlanOf(clean, made);
        JsonObject settings = JsonNode.Parse(now.SettingsJson)!.AsObject();
        settings.Remove("wideControls");
        Dictionary<string, string> here = made.Blocks.Where(k => k.TakeId is not null).ToDictionary(k => k.TakeId!, k => first.Blocks.Single(o => o.Block == k.Block).TakeId!);
        PlanRecord before = now with
        {
            ProjectId = old.ProjectId,
            SettingsJson = settings.ToJsonString(),
            Inputs = [.. now.Inputs.Select(i => here.TryGetValue(i.Id, out string? own) ? i with { Id = own } : i)],
        };
        using MemoryStream wrong = new(Wav.Encode([.. Enumerable.Repeat((short)1000, 4 * 44100)], 44100));
        _ = await (await old.Bank.BeginAsync(before, CancellationToken.None)).CommitAsync([("mix", wrong)], "{}", CancellationToken.None);

        BuildReport again = await BuildAsync(old, song);

        Assert.Equal(want, old.Master(again));
        Assert.Equal(before.Inputs, PlanOf(old, again).Inputs);   // the older plan is the one this build would have found
        Assert.Contains("wideControls", PlanOf(old, again).SettingsJson, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("  from sweep.level -> gain16\n", false)]
    [InlineData("  gain17 -6 dB\n", false)]
    [InlineData("  gain17 auto(1:-20, 3:0)\n", false)]
    [InlineData("  from sweep.level -> fader\n", false)]
    [InlineData("  from sweep.level -> pan17\n", true)]
    public async Task Only_a_mixer_with_such_a_control_gets_another_name_for_its_take(string line, bool named)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        JsonObject settings = JsonNode.Parse(PlanOf(rig, await BuildAsync(rig, Song(4, "mixer", line))).SettingsJson)!.AsObject();
        Assert.Equal(named, settings.ContainsKey("wideControls"));
    }
}
