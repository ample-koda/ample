using System.IO;
using System.Text.RegularExpressions;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;
using Ample.Testing;

namespace Ample.Serendipity.Tests;

/// <summary>The capability matrix (W3) stays what the code does, and a long chain of twins stays far under real time (W46).</summary>
[Collection("Plugin effect hook (process-wide)")]   // the matrix reads the process-wide twin labels that the plugin effect tests set for a while
public sealed class FuseCapabilityTests
{
    [Fact]
    public void The_capability_matrix_is_current()
    {
        string root = StudioSession.FindAmpleRoot();
        SpecData spec = SpecRoot.At(root).LoadSpecData();
        // plan/ is in the repository only (#2482): not next to the test binaries and not in the public copy; where the repository has it, the file must match
        string plan = Path.Combine(RepoRoot.Folder, "plan");
        string path = Path.Combine(plan, "pulse", "capabilities.md");
        string matrix = FuseCapabilities.Matrix(spec);
        if (Environment.GetEnvironmentVariable("AMPLE_WRITE_MATRIX") == "1") File.WriteAllText(path, matrix);
        // the committed matrix is a planning file that is not in every copy of the sources; the rows below are checked in every copy
        if (Directory.Exists(plan)) Assert.Equal(matrix, File.ReadAllText(path).ReplaceLineEndings("\n"));
        Assert.Equal("live instrument", FuseCapabilities.Of(spec, "synth").Kind);
        Assert.Equal("live sum", FuseCapabilities.Of(spec, "mixer").Kind);
        Assert.Equal("live twin", FuseCapabilities.Of(spec, "reverb").Kind);
    }

    [Fact]
    public void Import_amplet_is_a_live_source_with_the_reasons_it_plays_its_take()
    {
        // pins: main had no row for it, so the matrix said "no live twin yet" although Pulse plays an imported song through its own plan (P8)
        SpecData spec = SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        (string kind, string note) = FuseCapabilities.Of(spec, "import-amplet");
        Assert.Equal("live source", kind);
        Assert.DoesNotContain("no live twin yet", note, StringComparison.Ordinal);
        foreach (string reason in new[] { "baked", "too deep", "another ample version", "pair" })
        {
            Assert.Contains(reason, note, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_variants_block_is_deprecated_in_the_matrix_and_no_longer_plays_from_its_take()
    {
        // pins: main said "no live twin yet: it plays from its take", but the block has no renderer in a build and builds nothing
        SpecData spec = SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        (string kind, string note) = FuseCapabilities.Of(spec, "variants");
        Assert.Equal("deprecated", kind);
        Assert.StartsWith("deprecated: builds nothing", note, StringComparison.Ordinal);
        Assert.DoesNotContain("plays from its take", note, StringComparison.Ordinal);
        Assert.Contains("| variants | deprecated | deprecated: builds nothing", FuseCapabilities.Matrix(spec), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_template_is_in_every_capability_list()
    {
        // four lists name the block types (plan/findings.md, 2026-12-09): the native table, the browser's live classes, the generated matrix of
        // tools/pulse-matrix.mjs and capabilities.md (the test above); a new template must reach all of them
        string root = StudioSession.FindAmpleRoot();
        SpecData spec = SpecRoot.At(root).LoadSpecData();
        string[] types = [.. spec.Templates.Keys.Order(StringComparer.Ordinal)];
        // the native table is a public file too: a template that the release rules keep private is not named there (its type gets the default)
        Assert.Equal(string.Empty, string.Join(" ", types.Where(t => !PlaybackCapabilities.Types.Contains(t)
            && ShippedFiles.IsShipped(SpecRoot.At(root), "spec/templates/" + t + ".json"))));

        string web = Path.Combine(root, "web", "lib", "live-class.mjs");
        if (File.Exists(web))
        {
            // the browser's table is a public file: it names the shipped templates, no more and no less (a private block is
            // marked in release-paths.txt and stays out; web/lib/test/live-class.test.mjs holds the same rule)
            SpecRoot at = SpecRoot.At(root);
            string[] shipped = [.. types.Where(t => ShippedFiles.IsShipped(at, "spec/templates/" + t + ".json"))];
            HashSet<string> ids = LiveClassIds(File.ReadAllText(web));
            Assert.Equal(string.Empty, string.Join(" ", shipped.Where(t => !ids.Contains(t))));
            Assert.Equal(string.Empty, string.Join(" ", ids.Where(t => !shipped.Contains(t)).Order(StringComparer.Ordinal)));
        }

        // a planning file that is not in every copy of the sources
        string plan = Path.Combine(RepoRoot.Folder, "plan");
        string matrix = Path.Combine(plan, "pulse", "compatibility-matrix.md");
        if (Directory.Exists(plan))
        {
            string text = File.ReadAllText(matrix);
            Assert.Equal(string.Empty, string.Join(" ", types.Where(t => !text.Contains("\n### " + t + " (", StringComparison.Ordinal))));
        }
    }

    [Fact]
    public void The_reader_of_the_browser_table_sees_every_way_the_table_names_a_type()
    {
        // `T.modal = ...` (a name without a dash) was not read, so the shipped modal looked missing from the browser's table (2026-12-13)
        const string Table = "const live = ['synth', 'mixer'];\nadd('render', 'a reason, it\\'s built', 'denoise speech');\n"
            + "T['delay-llama'] = ['live', ''];\nT.modal = ['live', ''];\n// T.comment = ['live', ''];\n";
        Assert.Equal(["delay-llama", "denoise", "mixer", "modal", "speech", "synth"], LiveClassIds(Table).Order(StringComparer.Ordinal));
    }

    // the ids of web/lib/live-class.mjs: the live array, the third argument of every add(class, reason, 'ids') and every T['id'] = ... or T.id = ...
    // (line comments are left out)
    internal static HashSet<string> LiveClassIds(string text)
    {
        text = Regex.Replace(text, @"^\s*//[^\n]*", string.Empty, RegexOptions.Multiline);
        HashSet<string> ids = new(StringComparer.Ordinal);
        Match live = Regex.Match(text, @"const live = \[([^\]]*)\]");
        foreach (Match id in Regex.Matches(live.Groups[1].Value, "'([a-z0-9-]+)'")) ids.Add(id.Groups[1].Value);
        foreach (Match add in Regex.Matches(text, @"add\('[a-z]+', '(?:[^'\\]|\\.)*', '([^']*)'\)"))
        {
            foreach (string id in add.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)) ids.Add(id);
        }

        foreach (Match one in Regex.Matches(text, @"\bT(?:\['([a-z0-9-]+)'\]|\.([a-z0-9_]+)) =")) ids.Add(one.Groups[1].Success ? one.Groups[1].Value : one.Groups[2].Value);
        return ids;
    }
}
