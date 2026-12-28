using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Docs;

namespace Ample.Cli.Tests;

public sealed class SpecFolderTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-specf-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static string Repo
    {
        get
        {
            return global::Ample.Testing.RepoRoot.Folder;
        }
    }

    private string CopyOfSpec(string name = "spec")
    {
        string target = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        string list = Path.Combine(Repo, "release-paths.txt");
        if (File.Exists(list)) File.Copy(list, Path.Combine(Path.GetDirectoryName(target)!, "release-paths.txt"), overwrite: true);   // only the private repository has it
        foreach (string file in Directory.EnumerateFiles(Path.Combine(Repo, "spec"), "*", SearchOption.AllDirectories))
        {
            string to = Path.Combine(target, Path.GetRelativePath(Path.Combine(Repo, "spec"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }

        return target;
    }

    [Fact]
    public void The_committed_marker_is_valid_and_the_expected_version_is_the_one_of_the_spec()
    {
        Assert.Null(SpecMarker.Verify(Path.Combine(Repo, "spec")));
        JsonNode version = JsonNode.Parse(File.ReadAllText(Path.Combine(Repo, "spec", "version.json")))!;
        Assert.Equal(SpecMarker.ExpectedSpecVersion, (string?)version["specVersion"]);
    }

    [PrivateTreeFact]   // the public tree has no list and nothing private (#2523: Skipped there, not passed)
    public void The_marker_never_names_a_file_that_release_paths_marks_private_and_the_private_file_is_the_only_extra_that_is_excused()
    {
        string spec = CopyOfSpec();
        // the spec has no private template at the moment: the test makes one, and the list says it stays out
        File.WriteAllText(Path.Combine(spec, "templates", "test-private.json"), "{}");
        File.AppendAllText(Path.Combine(folder, "release-paths.txt"), "\n!spec/templates/test-private.json\n");
        string text = File.ReadAllText(Path.Combine(spec, SpecMarker.FileName));
        string[] privateFiles = [.. SpecMarker.PrivateFiles(spec)];
        Assert.NotEmpty(privateFiles);
        foreach (string file in privateFiles) Assert.DoesNotContain(file, text, StringComparison.Ordinal);
        Assert.Null(SpecMarker.Verify(spec));
        File.WriteAllText(Path.Combine(spec, "templates", "other-private.json"), "{}");
        Assert.Contains("other-private.json", SpecMarker.Verify(spec), StringComparison.Ordinal);
        File.Delete(Path.Combine(spec, "templates", "other-private.json"));
        File.Delete(Path.Combine(folder, "release-paths.txt"));
        Assert.Contains("is in the spec folder but not in", SpecMarker.Verify(spec), StringComparison.Ordinal);
    }

    [Fact]
    public void A_changed_file_an_extra_file_a_missing_file_and_another_version_make_the_marker_fail()
    {
        string spec = CopyOfSpec();
        Assert.Null(SpecMarker.Verify(spec));
        string template = Path.Combine(spec, "templates", "synth.json");
        File.AppendAllText(template, " ");
        Assert.Contains("synth.json", SpecMarker.Verify(spec), StringComparison.Ordinal);
        File.WriteAllText(template, File.ReadAllText(Path.Combine(Repo, "spec", "templates", "synth.json")));
        Assert.Null(SpecMarker.Verify(spec));
        File.WriteAllText(Path.Combine(spec, "extra.json"), "{}");
        Assert.Contains("extra.json", SpecMarker.Verify(spec), StringComparison.Ordinal);
        File.Delete(Path.Combine(spec, "extra.json"));
        File.Delete(Path.Combine(spec, "scales.json"));
        Assert.Contains("scales.json", SpecMarker.Verify(spec), StringComparison.Ordinal);
        File.Copy(Path.Combine(Repo, "spec", "scales.json"), Path.Combine(spec, "scales.json"));
        string marker = Path.Combine(spec, SpecMarker.FileName);
        File.WriteAllText(marker, File.ReadAllText(marker).Replace($"\"specVersion\": \"{SpecMarker.ExpectedSpecVersion}\"", "\"specVersion\": \"9.9\"", StringComparison.Ordinal));
        string? problem = SpecMarker.Verify(spec);
        Assert.Contains("9.9", problem, StringComparison.Ordinal);
        Assert.Contains(SpecMarker.ExpectedSpecVersion, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Line_ends_do_not_change_the_hash()
    {
        string spec = CopyOfSpec();
        string file = Path.Combine(spec, "scales.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal));
        Assert.Null(SpecMarker.Verify(spec));
    }

    [Fact]
    public void An_old_folder_without_a_marker_passes_the_structure_with_a_warning_and_each_missing_part_is_named()
    {
        string spec = CopyOfSpec();
        File.Delete(Path.Combine(spec, SpecMarker.FileName));
        Assert.Null(SpecFolders.CheckSpec(spec, out string? warning));
        Assert.Contains("without", warning, StringComparison.Ordinal);
        File.Delete(Path.Combine(spec, "templates", "synth.json"));
        Assert.Contains("\"synth\"", SpecFolders.CheckSpec(spec, out _), StringComparison.Ordinal);
        File.Copy(Path.Combine(Repo, "spec", "templates", "synth.json"), Path.Combine(spec, "templates", "synth.json"));
        File.Delete(Path.Combine(spec, "diagnostics.json"));
        Assert.Contains("diagnostics.json", SpecFolders.CheckSpec(spec, out _), StringComparison.Ordinal);
        File.Copy(Path.Combine(Repo, "spec", "diagnostics.json"), Path.Combine(spec, "diagnostics.json"));
        File.Delete(Path.Combine(spec, "schema", "template.schema.json"));
        Assert.Contains("template.schema.json", SpecFolders.CheckSpec(spec, out _), StringComparison.Ordinal);
        Assert.Contains("is not a folder", SpecFolders.CheckSpec(Path.Combine(folder, "nothing-here"), out _), StringComparison.Ordinal);
    }

    [Fact]
    public void A_folder_is_recognised_as_a_project_a_plain_folder_an_old_ample_folder_or_a_spec_folder_and_both_signs_are_an_error()
    {
        string project = Directory.CreateDirectory(Path.Combine(folder, "project", ".ample")).Parent!.FullName;
        File.WriteAllText(Path.Combine(project, ".ample", "project.json"), "{}");
        string plain = Directory.CreateDirectory(Path.Combine(folder, "plain")).FullName;
        string ample = Directory.CreateDirectory(Path.Combine(folder, "ample")).FullName;
        Directory.CreateDirectory(Path.Combine(ample, "spec"));
        Directory.CreateDirectory(Path.Combine(ample, "docs"));
        string specSelf = Directory.CreateDirectory(Path.Combine(folder, "specself")).FullName;
        Directory.CreateDirectory(Path.Combine(specSelf, "templates"));
        Directory.CreateDirectory(Path.Combine(specSelf, "schema"));
        string both = Directory.CreateDirectory(Path.Combine(folder, "both", ".ample")).Parent!.FullName;
        File.WriteAllText(Path.Combine(both, ".ample", "project.json"), "{}");
        Directory.CreateDirectory(Path.Combine(both, "spec"));
        Directory.CreateDirectory(Path.Combine(both, "docs"));
        Assert.Equal((RootKind.Project, false), SpecFolders.Classify(project));
        Assert.Equal((RootKind.Plain, false), SpecFolders.Classify(plain));
        Assert.Equal((RootKind.AmpleFolder, false), SpecFolders.Classify(ample));
        Assert.Equal((RootKind.SpecFolder, false), SpecFolders.Classify(specSelf));
        Assert.Equal((RootKind.Project, true), SpecFolders.Classify(both));
        AmpleException ex = Assert.Throws<AmpleException>(() => CliSpec.Resolve(both, null, null, null, false, [], out _, out _));
        Assert.Equal("AMP5492", ex.DiagnosticCode);
    }

    [Fact]
    public void An_old_root_with_an_ample_folder_or_a_spec_folder_still_works_with_a_warning_and_a_spec_folder_without_docs_asks_for_docs()
    {
        List<string> warnings = [];
        CliSpec.Resolve(Repo, null, null, null, false, warnings, out SpecRoot? chosen, out string? files);
        Assert.NotNull(chosen);
        Assert.Null(files);
        Assert.Contains(warnings, w => w.Contains("use --app", StringComparison.Ordinal));
        warnings.Clear();
        CliSpec.Resolve(Path.Combine(Repo, "spec"), null, null, null, false, warnings, out chosen, out _);
        Assert.Equal(Path.Combine(Repo, "docs"), chosen!.DocsFolder);
        Assert.Contains(warnings, w => w.Contains("use --app", StringComparison.Ordinal));
        string alone = CopyOfSpec("alone");
        AmpleException ex = Assert.Throws<AmpleException>(() => CliSpec.Resolve(alone, null, null, null, false, [], out _, out _, folder));
        Assert.Equal("AMP5491", ex.DiagnosticCode);
        CliSpec.Resolve(null, null, Repo + "/spec", null, false, [], out chosen, out _);
        Assert.Equal(Path.Combine(Repo, "spec"), chosen!.SpecFolder);
        Assert.Equal("AMP5492", Assert.Throws<AmpleException>(() => CliSpec.Resolve(Repo, null, Path.Combine(Repo, "spec"), null, false, [], out _, out _)).DiagnosticCode);
    }

    [Fact]
    public void A_tampered_spec_is_refused_by_spec_and_a_plain_folder_gives_a_files_root()
    {
        string spec = CopyOfSpec("tampered");
        File.AppendAllText(Path.Combine(spec, "templates", "synth.json"), " ");
        Assert.Equal("AMP5490", Assert.Throws<AmpleException>(() => CliSpec.Resolve(null, null, spec, Path.Combine(Repo, "docs"), false, [], out _, out _)).DiagnosticCode);
        string plain = Directory.CreateDirectory(Path.Combine(folder, "plain2")).FullName;
        CliSpec.Resolve(plain, null, null, null, false, [], out SpecRoot? chosen, out string? files);
        Assert.Null(chosen);
        Assert.Equal(plain, files);
    }

    [Fact]
    public void App_is_used_for_spec_and_docs_and_checked_like_a_spec_folder()
    {
        CliSpec.Resolve(null, Repo, null, null, false, [], out SpecRoot? chosen, out string? files);
        Assert.Equal(Repo, chosen!.Path);
        Assert.Equal(Path.Combine(Repo, "spec"), chosen.SpecFolder);
        Assert.Null(files);
        Assert.Equal("AMP5490", Assert.Throws<AmpleException>(() => CliSpec.Resolve(null, Path.Combine(folder, "nowhere"), null, null, false, [], out _, out _)).DiagnosticCode);
        string tampered = Directory.CreateDirectory(Path.Combine(folder, "tampered-app")).FullName;
        string spec = CopyOfSpec(Path.Combine("tampered-app", "spec"));
        File.AppendAllText(Path.Combine(spec, "templates", "synth.json"), " ");
        Assert.Equal("AMP5490", Assert.Throws<AmpleException>(() => CliSpec.Resolve(null, tampered, null, null, false, [], out _, out _)).DiagnosticCode);
        string noDocs = Directory.CreateDirectory(Path.Combine(folder, "no-docs-app")).FullName;
        CopyOfSpec(Path.Combine("no-docs-app", "spec"));
        Assert.Equal("AMP5491", Assert.Throws<AmpleException>(() => CliSpec.Resolve(null, noDocs, null, null, false, [], out _, out _)).DiagnosticCode);
    }

    [Fact]
    public void Nothing_is_searched_a_foreign_spec_above_the_program_and_the_working_folder_is_ignored()
    {
        string foreign = Directory.CreateDirectory(Path.Combine(folder, "foreign")).FullName;
        CopyOfSpec(Path.Combine("foreign", "spec"));
        Directory.CreateDirectory(Path.Combine(foreign, "docs", "language"));
        string program = Directory.CreateDirectory(Path.Combine(foreign, "bin", "app")).FullName;
        CliSpec.Resolve(null, null, null, null, false, [], out SpecRoot? chosen, out _, program);
        Assert.Null(chosen);
        DirectoryNotFoundException error = Assert.Throws<DirectoryNotFoundException>(() => SpecRoot.NextTo(program));
        Assert.Contains("Incomplete install: spec/ is missing", error.Message);
        Assert.Contains("--app", error.Message);
    }

    [Fact]
    public void Serve_takes_an_app_folder_and_an_old_root_only_when_it_is_one()
    {
        List<string> warnings = [];
        CliSpec.Resolve(Repo, null, null, null, true, warnings, out SpecRoot? chosen, out _);
        Assert.Equal(Repo, chosen!.Path);
        Assert.Contains(warnings, w => w.Contains("use --app", StringComparison.Ordinal));
        string plain = Directory.CreateDirectory(Path.Combine(folder, "serve-plain")).FullName;
        Assert.Equal("AMP5492", Assert.Throws<AmpleException>(() => CliSpec.Resolve(plain, null, null, null, true, [], out _, out _)).DiagnosticCode);
        CliSpec.Resolve(null, Repo, null, null, true, [], out chosen, out _);
        Assert.Equal(Repo, chosen!.Path);
    }

    /// <summary>A test of the private files that release-paths.txt names: Skipped in the public tree, which has no such list.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class PrivateTreeFactAttribute : FactAttribute
    {
        public override string? Skip
        {
            get => base.Skip ?? (File.Exists(Path.Combine(Repo, "release-paths.txt")) ? null : "the public tree has no release-paths.txt and nothing private");
            set => base.Skip = value;
        }
    }
}
