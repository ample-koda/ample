using Ample.Engine.Engine;
using Ample.Engine.Modules;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// A module or component file states its own ample version (an <c>ample N</c> line; none: ample 1), and its blocks follow it, not the song's version;
/// migrating the song does not change how a module sounds (owner, V3 of the review of #2021).
/// </summary>
[Trait("Category", "Modules")]
public sealed class ModuleVersionTests
{
    // x7x. is four steps in ample 1 and three in ample 2 (x7 is one step of strength 7); a kitless drums block of ample 1 plays the legacy kit
    private static string Module(int? ample) =>
        "module beat version 1.0\n" + (ample is { } n ? $"ample {n}\n" : string.Empty) + "output audio d.audio\n\ndrums d at 1 for 1 {\n  pattern kick:x7x.\n}\n";

    private static string Host(int ample) =>
        $"composition \"h\" {{ ample {ample}  tempo 120  master-seed 7 }}\n\nuse beat@1.0 as b {{\n}}\n\nmaster master {{\n  from b.audio -> audio\n}}\n";

    private static async Task<(AmpleDocument Doc, string Sha)> Build(EngineRig rig, string host, int? moduleAmple)
    {
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "modules"));
        await File.WriteAllTextAsync(Path.Combine(rig.ProjectRoot, "modules", "beat.module"), Module(moduleAmple));
        using ModuleService service = new(rig.ProjectRoot, (Ample.Storage.Library.Library?)null);
        AmpleDocument doc = service.ParseExpanded(host, EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.All(report.Blocks, b => Assert.True(b.Status is "rendered" or "cached", b.Status));   // the same plan is the same take
        return (doc, rig.MasterSha(report));
    }

    private static string Pattern(AmpleDocument doc) =>
        AmpleVersions.ForBuild(doc).Blocks.Single(b => b.Name == "b/d").Parameters.Single(p => p.Name == "pattern").Value;

    [Fact]
    public async Task A_module_plays_by_its_own_version_in_a_host_of_either_version()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument oldInOld, string oldSha) = await Build(rig, Host(1), null);
        (AmpleDocument oldInNew, string oldInNewSha) = await Build(rig, Host(2), null);
        (AmpleDocument newInOld, string newInOldSha) = await Build(rig, Host(1), 2);
        (AmpleDocument newInNew, string newSha) = await Build(rig, Host(2), 2);

        Assert.Equal(1, oldInNew.Blocks.Single(b => b.Name == "b/d").AmpleVersion);
        Assert.Equal(2, newInOld.Blocks.Single(b => b.Name == "b/d").AmpleVersion);
        Assert.Equal(Pattern(oldInOld), Pattern(oldInNew));   // the ample 1 module is carried in both hosts
        Assert.Equal("kick:x7x.", Pattern(newInOld));   // the ample 2 module is read as written in an ample 1 host
        Assert.Equal(oldSha, oldInNewSha);
        Assert.Equal(newSha, newInOldSha);
        Assert.NotEqual(oldSha, newSha);   // the test can tell
    }

    [Fact]
    public async Task Migrating_the_host_keeps_the_sound_of_its_module_and_leaves_the_module_file()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (_, string before) = await Build(rig, Host(1), null);
        string migrated = AmpleMigration.Plan(Host(1), EngineRig.Spec, to: 2).Text;
        Assert.Contains("ample 2", migrated, StringComparison.Ordinal);
        (_, string after) = await Build(rig, migrated, null);
        Assert.Equal(before, after);
        Assert.Equal(Module(null), await File.ReadAllTextAsync(Path.Combine(rig.ProjectRoot, "modules", "beat.module")));
    }

    [Fact]
    public void An_ample_line_is_read_from_a_module_and_a_component_file_and_refused_in_a_song()
    {
        Assert.Equal(2, ModuleDefinition.Parse(Module(2)).Ample);
        Assert.Equal(AmpleVersions.Unstated, ModuleDefinition.Parse(Module(null)).Ample);
        Assert.Empty(ModuleDefinition.Parse(Module(2)).Problems);
        Assert.Equal(2, AmpleVersions.OfFile("/** x */\nample 2\ncomponent a version 1.0.0 current {\n}\n"));
        Assert.Equal(AmpleVersions.Unstated, AmpleVersions.OfFile("component a version 1.0.0 current {\n  ample 2\n}\n"));
        Assert.DoesNotContain(Parser.Parse("ample 2\n", EngineRig.Spec, new ParseOptions { RequireProjectLine = false }).Diagnostics, d => d.Severity == Severity.Error);
        Assert.Contains(Parser.Parse(Host(2) + "ample 2\n", EngineRig.Spec).Diagnostics, d => d.Code == "AMP1100");
        Assert.Contains(Parser.Parse("ample 9\n", EngineRig.Spec, new ParseOptions { RequireProjectLine = false }).Diagnostics, d => d.Code == "AMP1119");
    }

    private const string Component =
        "component koda.fx.squeeze version 1.0.0 current {\n  id \"demo.koda.fx.squeeze\"\n  input audio: Audio\n  output audio: Audio\n"
        + "  process {\n    emit audio\n      |> compressor(ratio=40)\n  }\n}\n";

    private static string ComponentHost(int ample) =>
        $"composition \"x\" {{ ample {ample}  tempo 100  master-seed 1 }}\n\nimport \"components/squeeze.amplec\"\n\n"
        + "midi-clip melody at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\npiano lead at 1 for 1 {\n  from melody.notes -> notes\n}\n\n"
        + "koda.fx.squeeze s {\n  from lead.audio -> audio\n}\n\nmaster master {\n  from s.audio -> audio\n}\n";

    [Theory]
    [InlineData(1, null, "20")]
    [InlineData(2, null, "20")]
    [InlineData(1, 2, "40")]
    [InlineData(2, 2, "40")]
    public void A_component_file_carries_its_blocks_by_its_own_version(int host, int? file, string ratio)
    {
        string folder = Directory.CreateTempSubdirectory("ample-component-version-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "components"));
            File.WriteAllText(Path.Combine(folder, "components", "squeeze.amplec"), (file is { } n ? $"ample {n}\n\n" : string.Empty) + Component);
            using ModuleService service = new(folder, (Ample.Storage.Library.Library?)null);
            AmpleDocument doc = service.ParseExpanded(ComponentHost(host), EngineRig.Spec);
            Assert.DoesNotContain(doc.Diagnostics, d => d.Code is "AMP1100" or "AMP1119");
            BlockNode squeeze = AmpleVersions.ForBuild(doc).Blocks.Single(b => b.Type == "compressor");
            Assert.Equal(ratio, squeeze.Parameters.Single(p => p.Name == "ratio").Value);
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }   // a locked file on Windows must not fail the run
        }
    }
}
