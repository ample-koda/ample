using Ample.Engine.Modules;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>ample migrate renames the old port names of connections that come from a component instance (a block whose type is a component), which the song alone does not declare.</summary>
public sealed class MigrateComponentPortsTests
{
    private static string Repo => global::Ample.Testing.RepoRoot.Folder;

    [Fact]
    public void Old_port_names_after_a_component_instance_are_renamed_when_the_components_are_known()
    {
        string folder = Directory.CreateTempSubdirectory("ample-migrate-").FullName;
        try
        {
            string demo = Path.Combine(Repo, "web", "remix", "demos", "ambient");
            foreach (string file in Directory.GetFiles(demo, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(folder, Path.GetRelativePath(demo, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }

            string song = Path.Combine(folder, "seed-garden.amplet");
            // the stream names the song should end up with (the demo itself may still be in the old form)
            string current = File.ReadAllText(song).Replace("\r\n", "\n", StringComparison.Ordinal);
            // the demo itself is ample 2 since #2366; take it back to the ample 1 text it was migrated from
            current = current.Replace("{ ample 2  ", "{ ample 1  ", StringComparison.Ordinal)
                .Replace("seed=6, ties=restrike)", "seed=6)", StringComparison.Ordinal)
                .Replace("\nmaster out {\n  tail off\n", "\nmaster out {\n", StringComparison.Ordinal);
            foreach ((string was, string now) in new[] { ("-> in1", "-> audio1"), ("-> in2", "-> audio2"), ("-> in3", "-> audio3"), ("-> in4", "-> audio4"), ("final.mix ->", "final.audio ->"), ("finish.audio -> mix", "finish.audio -> audio") })
            {
                current = current.Replace(was, now, StringComparison.Ordinal);
            }

            string old = current.Replace("walkBells.audio -> audio1", "walkBells.audio -> in1", StringComparison.Ordinal).Replace("walkLead.audio -> audio2", "walkLead.audio -> in2", StringComparison.Ordinal);
            Assert.NotEqual(current, old);

            using ModuleService service = new(folder, (Ample.Storage.Library.Library?)null);
            (IReadOnlyList<ComponentDefinition> imported, _) = service.ComponentsForEditors(old, EngineRig.Spec);

            // a migration also writes ample 2 (issue 1837); without the components the song alone shows nothing to rename.
            // The pad clip writes tied pieces (;tie=), so the humanize step keeps the ample 1 reading with ties=restrike
            // (ample 2 joins them when the word is left out)
            const string humanize = "humanize(timing=12ms, velocity=8, seed=6)";
            Assert.Contains(humanize, old, StringComparison.Ordinal);
            Assert.Contains(";tie=", old, StringComparison.Ordinal);
            // and the master gets tail off, so the migrated song still ends at its last bar (#2282)
            static string Two(string text) => text.Replace("{ ample 1  ", "{ ample 2  ", StringComparison.Ordinal)
                .Replace(humanize, "humanize(timing=12ms, velocity=8, seed=6, ties=restrike)", StringComparison.Ordinal)
                .Replace("\nmaster out {\n", "\nmaster out {\n  tail off\n", StringComparison.Ordinal);
            Assert.Equal(Two(old), AmpleMigration.Plan(old, EngineRig.Spec, to: 2).Text);
            Assert.Equal(Two(current), AmpleMigration.Plan(old, EngineRig.Spec, null, imported, to: 2).Text);
        }
        finally
        {
            try
            {
                Directory.Delete(folder, true);
            }
            catch (IOException)
            {
                // A locked file on Windows must not fail the run.
            }
        }
    }

    private const string Warm = "ample 4\n\ncomponent koda.fx.warm version 1.0.0 current {\n  input audio: Audio\n  output audio: Audio\n  process {\n    emit audio |> eq(low=3dB)\n  }\n}\n";
    private const string Head = "composition \"x\" { ample 3  tempo 100  master-seed 1 }\n\nimport \"warm.amplec\"\n\n";
    private const string Clip = "midi-clip a at 1 for 2 {\n  notes 1:0:1:60:100\n}\n\n";
    private const string Synth = "synth s at 1 for 2 {\n  from a.notes -> notes\n}\n\n";
    private const string Use = "koda.fx.warm g {\n  from s.audio -> audio\n}\n\nmaster master {\n  from g.audio -> audio\n}\n";

    // what `ample migrate` writes with the project's files at hand is what the fix of an editor gives once it is chosen: the check knows the imported components
    [Theory]
    [InlineData("an instance", Clip + Synth + Use)]
    [InlineData("a step that asks whether the import ties notes", Clip + "midi-clip b at 1 for 2 {\n  notes a.notes |> repeat(2)\n}\n\n" + Synth + Use)]
    [InlineData("a step that asks whether the import bends notes", Clip + "bass b at 1 for 2 {\n  from a.notes -> notes\n}\n\n" + Synth + Use)]
    [InlineData("an old port name on the instance", Clip + "synth s at 1 for 2 {\n  from a.notes -> notes\n}\n\nkoda.fx.warm g {\n  from s.out -> audio\n}\n")]
    [InlineData("a block with an old reading", Clip + Synth + "eq e {\n  from s.audio -> audio\n  low 3\n}\n\n" + Use)]
    public void The_fix_of_an_editor_is_the_migration_of_the_command_line_when_a_song_imports_components(string form, string body)
    {
        string folder = Directory.CreateTempSubdirectory("ample-migrate-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "warm.amplec"), Warm);
            string old = Head + body;
            using ModuleService service = new(folder, (Ample.Storage.Library.Library?)null);
            (IReadOnlyList<ComponentDefinition> imported, _) = service.ComponentsForEditors(old, EngineRig.Spec);
            Assert.NotEmpty(imported);
            string plan = AmpleMigration.Plan(old, EngineRig.Spec, components: imported).Text;
            (Fix? fix, string? reason) = AmpleMigration.CheckFix(old, EngineRig.Spec, service.EditorOptions(old, EngineRig.Spec));
            Assert.True(fix is not null, $"{form}: {reason}");
            // the replacement of an editor: whole lines, up to the end of the last one it names
            string[] lines = old.Split('\n');
            int last = fix.EndLine == 0 ? fix.Line : fix.EndLine;
            Assert.Equal(plan, string.Join('\n', [.. lines.Take(fix.Line - 1), fix.Text, .. lines.Skip(last)]));
            Assert.DoesNotContain(Parser.Parse(plan, EngineRig.Spec, service.EditorOptions(plan, EngineRig.Spec)).Diagnostics, d => d.Severity == Severity.Error);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // the project's own limits belong to how a song reads: the check of the fix keeps them, so a problem the song had is no new one
    [Fact]
    public void The_checked_fix_reads_the_migrated_song_with_the_rules_of_the_project()
    {
        ParseOptions options = new() { ProjectCapabilities = new Dictionary<string, string> { ["clock"] = "off" }, ProjectStrict = true };
        string old = Head.Replace("import \"warm.amplec\"\n\n", string.Empty, StringComparison.Ordinal) + Clip
            + "midi-clip c at 1 for 1 {\n  notes a.notes |> transpose(currentTime().hour)\n}\n\neq e {\n  low 3\n}\n";
        (Fix? fix, string? reason) = AmpleMigration.CheckFix(old, EngineRig.Spec, options);
        Assert.True(fix is not null, reason);
    }
}
