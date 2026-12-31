using Ample.Engine.Engine;
using Ample.Engine.Modules;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>A module that names its own clip, curve or voice in a formula sounds as the same blocks written in the song; the song has blocks with those names that sound otherwise.</summary>
[Trait("Category", "Modules")]
public sealed class ModuleFormulaSoundTests
{
    private const string First = "composition \"plan\" { ample 4  takes 16  tempo 120  master-seed 7 }\n";

    private const string Last = "master master {\n  from \"intro/x\".audio -> audio\n}\n";

    private static string Clip(string riff, string echo, string of, int note) =>
        $"midi-clip {riff} at 1 for 2 {{\n  notes 1:0:2:{note}:100 2:0:1:{note}:100\n}}\nmidi-clip {echo} at 1 for 2 {{\n  notes {of}.notes |> transpose(7)\n}}\n";

    private static string Curve(string name, string value) => $"curve {name} {{\n  value {value}\n}}\n";

    private static string Kit(string name, string preset) => $"drum-voice {name} at 1 for 2 {{\n  pattern \"kick:x...............\"\n  voice kick {{\n    preset {preset}\n  }}\n}}\n";

    // the blocks of the module; p is what stands before a name in the song that says the same without a module
    private static string Body(string what, string p, string named) => what switch
    {
        "clip" => Clip(N(p, "riff"), N(p, "echo"), named, 60) + $"synth {N(p, "x")} at 1 for 2 {{\n  wave saw\n  from {N(p, "echo")}.notes -> notes\n}}\n",
        "curve" => Clip(N(p, "riff"), N(p, "echo"), N(p, "riff"), 60) + Curve(N(p, "sweep"), "auto(1:0, 3:1000)")
            + $"synth {N(p, "lead")} at 1 for 2 {{\n  wave saw\n  from {N(p, "riff")}.notes -> notes\n}}\n"
            + $"filter {N(p, "x")} at 1 for 2 {{\n  cutoff 300 Hz + 4000 * {named}.level\n  from {N(p, "lead")}.audio -> audio\n}}\n",
        _ => Kit(N(p, "snap"), "808-kick") + $"drums {N(p, "x")} at 1 for 2 {{\n  kit synth:{named}\n  pattern \"kick:x...x...x...x...\"\n}}\n",
    };

    private static string N(string prefix, string name) => prefix.Length == 0 ? name : $"\"{prefix}{name}\"";

    private static readonly string Songs = Clip("riff", "other", "riff", 48) + Curve("sweep", "auto(1:1000, 3:0)") + Kit("snap", "909-kick");

    private static async Task<short[][]> SoundAsync(string song, string? module)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "modules"));
        if (module is not null) await File.WriteAllTextAsync(Path.Combine(rig.ProjectRoot, "modules", "m.module"), module);
        using ModuleService service = new(rig.ProjectRoot, (Ample.Storage.Library.Library?)null);
        AmpleDocument doc = service.ParseExpanded(song, EngineRig.Spec);
        Assert.Equal([], doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => $"{d.Code} {d.Message}"));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        return P.Take(rig, report, "intro/x");
    }

    [Theory]
    [InlineData("clip", "riff")]
    [InlineData("curve", "sweep")]
    [InlineData("kit", "snap")]
    public async Task A_formula_of_a_module_sounds_as_its_own_block(string what, string name)
    {
        string used = First + Songs + "use m as intro {\n}\n" + Last.Replace("\"intro/x\".audio", "intro.audio", StringComparison.Ordinal);
        string Module(int ample) => $"ample {ample}\nmodule m version 1.0\noutput audio x.audio\n" + Body(what, string.Empty, name);
        short[][] own = await SoundAsync(First + Songs + Body(what, "intro/", what == "kit" ? "intro/" + name : $"\"intro/{name}\"") + Last, null);
        short[][] ofSong = await SoundAsync(First + Songs + Body(what, "intro/", name) + Last, null);
        Assert.Contains(own[0], s => s != 0);
        Assert.NotEqual(own, ofSong);
        Assert.Equal(own, await SoundAsync(used, Module(4)));
        if (what != "kit") Assert.Equal(ofSong, await SoundAsync(used, Module(3)));   // the older reading; ample 3 makes a drum voice in another way too
    }
}
