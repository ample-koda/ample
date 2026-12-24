using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The fix of AMP2116 writes the unit a number without one is read in (<c>start 5</c> becomes <c>start 5 bars</c>): the written unit must play the same
/// bytes, so the readers take it (the fades take <c>bar</c> and <c>bars</c> since 2026-12-08). A value in the other unit plays other bytes.
/// </summary>
public sealed class UnitUnstatedRenderTests
{
    private const string Head = "composition \"u\" { ample 2  tempo 120  master-seed 7 }\n";
    private const string Drums = "drums d at 1 for 4 {\n  pattern \"kick:x...x... hat:..x...x.\"\n  kit 808\n}\n";

    private static string Chain(string type, string lines) =>
        Head + Drums + $"{type} e {(type == "rewind" ? "at 1 for 4 " : string.Empty)}{{\n  from d.audio -> audio\n  {lines}\n}}\nmaster master {{\n  from e.audio -> audio\n}}\n";

    public static TheoryData<string, string, string, string> Songs() => new()
    {
        { "fade", "start 2\n  length 1.5", "start 2 bars\n  length 1.5 bars", "start 2s\n  length 1.5s" },
        { "fade", "start 1\n  length 1", "start 1 bar\n  length 1 bar", "start 1\n  length 1s" },
        { "volume", "gain fadeout(2, 1.5, exp)", "gain fadeout(2 bars, 1.5 bars, exp)", "gain fadeout(2s, 1.5s, exp)" },
        { "rewind", "events \"at 1.5 scratch 500ms back 0.5\"", "events \"at 1.5bars scratch 500ms back 0.5bars\"", "events \"at 1.5s scratch 500ms back 0.5s\"" },
        { "trim", "fadein 150\n  fadeout 400", "fadein 150 ms\n  fadeout 400 ms", "fadein 150 s\n  fadeout 400 ms" },
    };

    private static readonly string[] Built = ["rendered", "cached"];

    [Theory]
    [MemberData(nameof(Songs))]
    [Trait("Speed", "Slow")]
    public async Task The_unit_the_fix_writes_plays_the_same_bytes_as_the_number_without_it(string type, string bare, string united, string other)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument before = EngineRig.Parse(Chain(type, bare));
        Assert.Contains(before.Diagnostics, d => d.Code == "AMP2116");
        AmpleDocument after = EngineRig.Parse(Chain(type, united));
        Assert.DoesNotContain(after.Diagnostics, d => d.Code == "AMP2116" || d.Severity == Severity.Error);
        BuildReport played = await rig.Engine.BuildAsync(before);
        Assert.All(played.Blocks, b => Assert.Contains(b.Status, Built));
        BuildReport written = await rig.Engine.BuildAsync(after);
        Assert.All(written.Blocks, b => Assert.Contains(b.Status, Built));
        Assert.Equal(rig.MasterSha(played), rig.MasterSha(written));
        // the comparison can fail: the other unit plays other bytes
        BuildReport control = await rig.Engine.BuildAsync(EngineRig.Parse(Chain(type, other)));
        Assert.NotEqual(rig.MasterSha(played), rig.MasterSha(control));
    }
}
