using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The names and versions of the built-in kits as the build plays them. The master hashes below were built on main a3d1f74d6 (before the modern cymbals):
/// an ample 1 song keeps them, so do <c>classic</c>, <c>{ version 1 }</c> and a classic crash and ride on their own; a kit without a name in ample 2 is modern
/// (except chip, which has only classic), and a name or version the kit does not have plays the default with a warning.
/// </summary>
public sealed class KitCymbalsRenderTests
{
    private const string Master = "master master {\n  from d.audio -> audio\n}\n";

    private static string Song(int version, string kit) =>
        $"composition \"c\" {{ ample {version}  tempo 120  master-seed 7 }}\n"
        + $"drums d at 1 for 2 {{\n  kit {kit}\n  pattern \"kick:x...x... crash:x....... ride:..x...x.\"\n}}\n" + Master;

    private static readonly string[] Built = ["rendered", "cached"];

    private static async Task<string> Sha(EngineRig rig, string song)
    {
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(song));
        Assert.All(report.Blocks, b => Assert.Contains(b.Status, Built));
        return rig.MasterSha(report);
    }

    [Theory]
    [InlineData("ample-circuit", "15612b21c13b2ab09383f72de2f96f7713ea2cff4d4b672768773075a234d466")]
    [InlineData("808", "4a3f9222fe4dbda0b3fc5aab99fc327564aebebd544abf6bbd2531edc130f650")]
    [InlineData("909", "b64535d0ac4461d17cca9ff68f8f6faad989979d7cc449d6a3ee94e4747bc4f0")]
    [InlineData("chip", "31498133b42c9ab2f217dc0f7c19c435865d714ef7631d3de3f9513f23474a01")]
    [Trait("Speed", "Slow")]
    public async Task An_ample_1_song_and_its_migration_keep_the_cymbals_byte_for_byte(string kit, string before)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string old = await Sha(rig, Song(1, kit));
        Assert.True(before == old, $"{kit}: the ample 1 song played {old}, before the change {before}");
        string migrated = AmpleMigration.Plan(Song(1, kit), EngineRig.Spec).Text;
        Assert.Contains(kit == "chip" ? "kit chip\n" : $"kit {kit} classic\n", migrated, StringComparison.Ordinal);
        Assert.Equal(old, await Sha(rig, migrated));
        Assert.Equal(old, await Sha(rig, Song(2, kit + " classic")));
        // ample 2 without a name: modern, except chip, which keeps its own cymbals
        if (kit == "chip") Assert.Equal(old, await Sha(rig, Song(2, kit)));
        else Assert.NotEqual(old, await Sha(rig, Song(2, kit)));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Version_1_on_the_kit_or_classic_on_one_voice_plays_that_voice_as_before()
    {
        const string before = "4a3f9222fe4dbda0b3fc5aab99fc327564aebebd544abf6bbd2531edc130f650";
        using EngineRig rig = await EngineRig.CreateAsync();
        Assert.Equal(before, await Sha(rig, Song(2, "808 { version 1 }")));
        Assert.Equal(before, await Sha(rig, Song(2, "808 { crash classic  ride { version 1 } }")));
        string modern = await Sha(rig, Song(2, "808"));
        Assert.Equal(modern, await Sha(rig, Song(2, "808 modern { version 2 }")));
        // one voice only: neither the classic kit nor the modern one
        string crashOnly = await Sha(rig, Song(2, "808 { crash classic }"));
        Assert.NotEqual(before, crashOnly);
        Assert.NotEqual(modern, crashOnly);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_name_or_version_the_kit_does_not_have_plays_the_default()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Assert.Equal(await Sha(rig, Song(2, "808")), await Sha(rig, Song(2, "808 { version 7 }")));
        Assert.Equal(await Sha(rig, Song(2, "chip")), await Sha(rig, Song(2, "chip modern")));
    }

    [Fact]
    public void A_name_or_version_the_kit_does_not_have_is_a_warning_on_its_line()
    {
        string song = Song(2, "chip modern") + "drums e at 1 for 1 {\n  kit 808\n  fallback 909 { version 7 }\n  map \"crash:ample-circuit vintage/crash\"\n  pattern \"crash:x...\"\n}\n";
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec, new ParseOptions { Preflight = (blocks, lines) => DrumPreflight.Check(null, blocks, lines) });
        Diagnostic[] found = [.. doc.Diagnostics.Where(d => d.Code == DrumKitCatalog.UnknownChoiceCode)];
        Assert.Equal(3, found.Length);
        Assert.All(found, d => Assert.Equal(Severity.Warning, d.Severity));
        Assert.Contains(found, d => d.Line == 3 && d.Message == "kit chip: no name \"modern\" (known: classic); plays classic.");
        Assert.Contains(found, d => d.Message == "kit 909: modern has no version \"7\" (known: 2); plays version 2.");
        Assert.Contains(found, d => d.Message == "kit ample-circuit: no name \"vintage\" (known: classic, modern); plays modern.");
        Assert.DoesNotContain(Parser.Parse(Song(2, "808 classic { crash modern }"), EngineRig.Spec,
            new ParseOptions { Preflight = (blocks, lines) => DrumPreflight.Check(null, blocks, lines) }).Diagnostics, d => d.Code is "AMP1149" or "AMP1129");
    }
}
