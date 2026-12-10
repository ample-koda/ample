using Ample.Engine.Modules;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>ample migrate renames the old port names of connections that come from a component instance (a block whose type is a component), which the song alone does not declare.</summary>
public sealed class MigrateComponentPortsTests
{
    private static string Repo => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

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
            Assert.Equal(Two(old), AmpleMigration.Plan(old, EngineRig.Spec).Text);
            Assert.Equal(Two(current), AmpleMigration.Plan(old, EngineRig.Spec, null, imported).Text);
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
}
