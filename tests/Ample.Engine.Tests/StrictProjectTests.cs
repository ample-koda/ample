using Ample.Audio.IO;
using Ample.Engine.Modules;
using Ample.Language;
using Ample.Storage.Projects;

namespace Ample.Core.Tests;

/// <summary>strict in the project file reaches the build parse (<see cref="ModuleService"/>), and the check directives work on the lines of a song that uses a module.</summary>
public sealed class StrictProjectTests : IDisposable
{
    private const string Groove = "module groove version 1.2\nample 1\ninput chords\noutput audio mix.mix\n\nbass bass {\n  from in.chords -> notes\n}\nmixer mix {\n  from bass.audio -> audio1\n}\n";

    // line 10 is the directive, line 11 the gain it switches off, line 14 the gain it leaves
    private const string Song = "composition \"demo\" { ample 2  tempo 120  master-seed 7 }\nlint { L001 off L002 off }\nmidi-clip chords at 1 for 4 {\n  chords Am F C G\n}\n"
        + "use groove as intro {\n  from chords.notes -> chords\n}\nvolume a {\n  #ample-check: disable-next-line AMP2021\n  gain 54 dB\n}\nvolume b {\n  gain 54 dB\n}\n";

    private readonly string folder = Directory.CreateTempSubdirectory("ample-strict-").FullName;

    public void Dispose()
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

    private void WriteModule()
    {
        Directory.CreateDirectory(Path.Combine(folder, "modules"));
        File.WriteAllText(Path.Combine(folder, "modules", "groove.module"), Groove);
    }

    [Fact]
    public void Strict_round_trips_in_the_project_file_and_is_written_only_when_set()
    {
        ProjectManifest plain = ProjectFile.CreateNew(Guid.NewGuid(), "p", DateTimeOffset.UtcNow, 1);
        Assert.DoesNotContain("\"strict\"", ProjectFile.Serialize(plain), StringComparison.Ordinal);
        Assert.False(ProjectFile.Parse(ProjectFile.Serialize(plain)).Settings.Strict);
        ProjectManifest set = plain with { Settings = plain.Settings with { Strict = true } };
        string json = ProjectFile.Serialize(set);
        ProjectManifest back = ProjectFile.Parse(json);
        Assert.True(back.Settings.Strict);
        Assert.Empty(back.Settings.Unknown);
        Assert.Equal(json, ProjectFile.Serialize(back));
    }

    [Fact]
    public void The_project_file_makes_the_build_parse_strict()
    {
        WriteModule();
        ProjectManifest manifest = ProjectFile.CreateNew(Guid.NewGuid(), "p", DateTimeOffset.UtcNow, 1);
        Directory.CreateDirectory(Path.Combine(folder, ProjectLayout.AmpleFolder));
        File.WriteAllText(Path.Combine(folder, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile), ProjectFile.Serialize(manifest with { Settings = manifest.Settings with { Strict = true } }));
        using ModuleService service = ModuleService.WithUserLibrary(folder, new SystemClock());
        Assert.True(service.ProjectStrict);
        string reasoned = Song.Replace("disable-next-line AMP2021", "disable-next-line AMP2021 -- loud on purpose", StringComparison.Ordinal);
        AmpleDocument doc = service.ParseExpanded(reasoned, EngineRig.Spec);
        Diagnostic left = Assert.Single(doc.Diagnostics, d => d.Code == "AMP2021");
        Assert.Equal(Severity.Error, left.Severity);
        Assert.Equal(14, left.Line);
    }

    [Fact]
    public void In_a_song_with_a_module_a_directive_works_on_the_lines_of_the_song()
    {
        WriteModule();
        using ModuleService service = new(folder, (Ample.Storage.Library.Library?)null);
        AmpleDocument doc = service.ParseExpanded(Song, EngineRig.Spec);
        Assert.Contains(doc.Blocks, b => b.Name == "intro/bass");   // the module was expanded
        Assert.Equal([14], doc.Diagnostics.Where(d => d.Code == "AMP2021").Select(d => d.Line));
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "AMP1013");
        Assert.All(doc.Diagnostics.Where(d => d.Code == "AMP2021"), d => Assert.Equal(Severity.Warning, d.Severity));
    }

    [Fact]
    public void The_strict_line_of_a_module_file_stays_in_the_module()
    {
        Directory.CreateDirectory(Path.Combine(folder, "modules"));
        File.WriteAllText(Path.Combine(folder, "modules", "groove.module"), Groove.Replace("input chords\n", "strict on\ninput chords\n", StringComparison.Ordinal));
        using ModuleService service = new(folder, (Ample.Storage.Library.Library?)null);
        AmpleDocument doc = service.ParseExpanded(Song, EngineRig.Spec);
        Assert.Contains(doc.Blocks, b => b.Name == "intro/bass");
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "AMP1100");
        Assert.Equal(Severity.Warning, Assert.Single(doc.Diagnostics, d => d.Code == "AMP2021").Severity);   // the song is not strict
    }

    [Fact]
    public void The_project_strict_of_a_folder_is_read_for_component_and_module_files()
    {
        Assert.False(ModuleService.ProjectStrictAt(folder));   // no project file
        ProjectManifest manifest = ProjectFile.CreateNew(Guid.NewGuid(), "p", DateTimeOffset.UtcNow, 1);
        Directory.CreateDirectory(Path.Combine(folder, ProjectLayout.AmpleFolder));
        File.WriteAllText(Path.Combine(folder, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile), ProjectFile.Serialize(manifest with { Settings = manifest.Settings with { Strict = true } }));
        Assert.True(ModuleService.ProjectStrictAt(folder));
    }

    [Fact]
    public void A_song_without_a_module_is_strict_in_a_strict_project_too()
    {
        using ModuleService service = new(folder, (Ample.Storage.Library.Library?)null) { ProjectStrict = true };
        const string plain = "composition \"demo\" { ample 2  tempo 120  master-seed 7 }\nlint { L001 off L002 off }\nvolume b {\n  gain 54 dB\n}\n";
        Assert.Equal(Severity.Error, Assert.Single(service.ParseExpanded(plain, EngineRig.Spec).Diagnostics, d => d.Code == "AMP2021").Severity);
    }

    [Fact]
    public void A_song_that_says_strict_off_is_not_strict_in_a_strict_project()
    {
        WriteModule();
        using ModuleService service = new(folder, (Ample.Storage.Library.Library?)null) { ProjectStrict = true };
        AmpleDocument doc = service.ParseExpanded(Song.Replace("tempo 120", "strict off  tempo 120", StringComparison.Ordinal), EngineRig.Spec);
        Assert.Equal(Severity.Warning, Assert.Single(doc.Diagnostics, d => d.Code == "AMP2021").Severity);
    }
}
