using System.Text.Json;
using System.Text.RegularExpressions;
using Ample.Engine.Engine;
using Ample.Engine.Modules;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The check says AMP5371 for an <c>lfo(...)</c> exactly where the build fails on it (#3293): for every number of every block type, in the block and in its sections, the song is
/// built and the two answers are compared. A value the build does not read has no error, so a song that builds is never refused.
/// </summary>
public sealed class CurvePreflightTests
{
    private const string Bad = "lfo(0.5, 1, 2)";

    public static TheoryData<string> Types()
    {
        TheoryData<string> data = [];
        foreach (string type in EngineRig.Spec.Templates.Keys.Where(t => Songs(t).Any()).Order(StringComparer.Ordinal)) data.Add(type);
        return data;
    }

    private static string? Example(string type)
    {
        string path = Path.Combine(Ample.Testing.RepoRoot.Folder, "spec", "templates", type + ".json");
        if (!File.Exists(path)) return null;
        using JsonDocument json = JsonDocument.Parse(File.ReadAllText(path));
        return json.RootElement.TryGetProperty("example", out JsonElement e) ? e.GetString()!.Replace("\r\n", "\n", StringComparison.Ordinal) : null;
    }

    private static IEnumerable<(string Id, string Song)> Songs(string type)
    {
        if (Example(type) is not { } text) yield break;
        text = Regex.Replace(text, @"\bample \d+", "ample 4");
        List<string> lines = [.. text.Split('\n')];
        int header = lines.FindIndex(l => Regex.IsMatch(l, "^" + Regex.Escape(type) + "\\s"));
        if (header < 0) yield break;
        int close = lines.FindIndex(header, l => l == "}");
        if (close < 0) yield break;
        string With(string line, string? without) =>
            string.Join('\n', lines[..(header + 1)]
                .Concat(lines[(header + 1)..close].Where(l => without is null || !Regex.IsMatch(l, "^\\s*" + Regex.Escape(without) + "\\s")))
                .Append("  " + line)
                .Concat(lines[close..]));
        TemplateSpec spec = EngineRig.Spec.Templates[type];
        foreach (TemplateParameterSpec p in spec.ParameterSpecs.Values.Where(p => p.Kind == "number")) yield return (type + "." + p.Name, With(p.Name + " " + Bad, p.Name));
        foreach (SectionSpec s in spec.Sections ?? [])
        {
            string head = s.Kind + (s.Label == "number" ? " 1" : s.Label == "name" ? " kick" : "");
            foreach (SectionOption o in s.Options ?? []) yield return (type + "/" + s.Kind + "." + o.Name, With(head + " { " + o.Name + " " + Bad + " }", null));
        }
    }

    [Theory]
    [MemberData(nameof(Types))]
    [Trait("Speed", "Slow")]
    public async Task The_check_refuses_an_lfo_where_the_build_fails_on_it_and_nowhere_else(string type)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        List<string> wrong = [];
        foreach ((string id, string song) in Songs(type))
        {
            AmpleDocument doc = EngineRig.Parse(song);
            string name = doc.Blocks.First(b => b.Type == type).Name;
            BuildReport report = await rig.Engine.BuildAsync(doc);
            BlockResult made = report.Blocks.First(b => b.Block == name);
            string message = string.Join(" | ", report.Blocks.Where(b => b.Status == "failed").Select(b => b.Message));
            bool refused = message.Contains("AMP5371", StringComparison.Ordinal);
            IReadOnlyList<Diagnostic> said = CurvePreflight.Check(rig.ProjectRoot, doc, EngineRig.Spec, CancellationToken.None);
            if (!refused && (made.Status is "failed" or "skipped")) continue;   // a pack or a file that this machine has not: the song does not build either way
            if (refused != said.Count > 0) wrong.Add($"{id}: the build {(refused ? "refuses" : "takes")} it, the check says {(said.Count == 0 ? "nothing" : said[0].Message)}");
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong.Order(StringComparer.Ordinal)));
    }

    private const string Head = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\nmidi-clip n {\n  chords C Am\n  bars 2\n}\n";

    private static IReadOnlyList<Diagnostic> Check(string song, bool strict = false)
    {
        string root = Directory.CreateTempSubdirectory("ample-curve-preflight-").FullName;
        try
        {
            using ModuleService modules = new(root, (Ample.Storage.Library.Library?)null);
            ParseOptions options = modules.EditorOptions(song, EngineRig.Spec);
            options.ProjectStrict = strict;
            return [.. Parser.Parse(song, EngineRig.Spec, options).Diagnostics.Where(d => d.Code == "AMP5371")];
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static string Bass(string body, string flags = "", string master = "bass.audio") =>
        Head + "synth bass " + flags + "{\n" + body + "\n  from n.notes -> notes\n}\nsynth other {\n  from n.notes -> notes\n}\nmaster out {\n  from " + master + " -> audio\n}\n";

    [Fact]
    public void The_check_names_the_line_of_an_lfo_in_a_filter_section()
    {
        Diagnostic error = Assert.Single(Check(Bass("  filter 1 { type lowpass  cutoff lfo(0.5, 200, 900) }")));
        Assert.Equal((Severity.Error, 7), (error.Severity, error.Line));
        Assert.Contains("lfo(0.5, 200, 900)", error.Message, StringComparison.Ordinal);
        Assert.Contains("an even number of bars", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_refused_lfo_of_a_block_is_named()
    {
        IReadOnlyList<Diagnostic> errors = Check(Bass("  filter 1 {\n    type lowpass\n    cutoff lfo(3, 200, 900)\n    resonance lfo(0.5, 10, 20)\n  }"));
        Assert.Equal([9, 10], errors.Select(e => e.Line));
        Assert.All(errors, e => Assert.Equal(Severity.Error, e.Severity));
    }

    [Theory]
    [InlineData("lfo(2, 200, 900)")]
    [InlineData("lfo(4, 200.5, 900.25)")]
    [InlineData("lfo( 4 , 200 , 900 )")]
    [InlineData("auto(1:200, 2:900)")]
    [InlineData("800 }\n  gain lfo(0.5, -6, 0)\n  filter 2 { type lowpass  cutoff 900")]   // a synth with sections does not read the gain of the block
    public void A_curve_the_build_reads_has_no_error(string curve) => Assert.Empty(Check(Bass("  filter 1 { type lowpass  cutoff " + curve + " }")));

    [Theory]
    [InlineData("a block that is off", "disabled ", "other.audio")]
    [InlineData("a frozen block plays its old take", "bake ", "bass.audio")]
    public void A_block_the_build_does_not_render_has_no_error(string why, string flags, string master) =>
        Assert.True(Check(Bass("  gain lfo(0.5, -6, 0)", flags, master)).Count == 0, why);

    [Fact]
    public void A_unit_in_a_curve_is_said_once()
    {
        Assert.Empty(Check(Bass("  cutoff lfo(2, 200 Hz, 900 Hz)")));   // AMP2292 says it
        Assert.Single(Check(Bass("  filter 1 { type lowpass  cutoff lfo(2, 200 Hz, 900 Hz) }")));   // which does not look in the sections
    }

    [Fact]
    public void A_block_that_nothing_hears_does_not_stop_the_song_also_when_every_warning_counts_as_an_error() =>
        Assert.Equal(Severity.Info, Assert.Single(Check(Bass("  gain lfo(0.5, -6, 0)", master: "other.audio"), strict: true)).Severity);

    [Fact]
    public void A_curve_of_a_clip_is_judged_with_the_block_that_plays_it()
    {
        string song = Bass("  gain -6 dB").Replace("  bars 2\n", "  bars 2\n  bend lfo(0.5, -100, 100)\n", StringComparison.Ordinal);
        Assert.Equal(5, Assert.Single(Check(song)).Line);
    }
}
