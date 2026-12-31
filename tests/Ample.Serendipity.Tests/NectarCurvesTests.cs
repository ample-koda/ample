using System.IO;
using System.Text.Json;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>What can get a curve and where its bar 1 is: the shared files of both Studios (issues 15 and 30).</summary>
public sealed class NectarCurvesTests
{
    private static readonly string Root = global::Ample.Testing.RepoRoot.Folder;
    private static readonly SpecData Spec = SpecRoot.At(Root).LoadSpecData();

    private static JsonElement Shared(string name) => JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "spec-tests", "nectar", name + ".json"))).RootElement;

    [Fact]
    public void What_can_get_a_curve_comes_from_the_templates_for_every_block()
    {
        JsonElement blocks = Shared("curve-targets").GetProperty("blocks");
        foreach (TemplateSpec template in Spec.Templates.Values.Where(t => !t.Component))
        {
            List<CurveTarget> want = blocks.TryGetProperty(template.Id, out JsonElement list)
                ? [.. list.EnumerateArray().Select(t => new CurveTarget(t[0].GetString()!, t[1].GetDouble(), t[2].GetDouble(), t[3].GetString()!, t[4].GetBoolean(), t[5].GetString()!))]
                : [];
            Assert.True(want.SequenceEqual(CurveTargets.Of(template)), $"{template.Id}: {string.Join(", ", CurveTargets.Of(template))}");
        }
    }

    [Fact]
    public void The_options_inside_a_section_that_follow_curves_are_those_of_the_shared_file()
    {
        JsonElement shared = Shared("section-curves");
        HashSet<string> known = new(StringComparer.Ordinal);
        foreach (JsonElement o in shared.GetProperty("options").EnumerateArray())
        {
            string type = o.GetProperty("type").GetString()!, option = o.GetProperty("option").GetString()!;
            known.Add(type + "." + option);
            CurveTarget want = new(option, o.GetProperty("min").GetDouble(), o.GetProperty("max").GetDouble(), o.GetProperty("unit").GetString()!, o.GetProperty("log").GetBoolean(), "sample");
            Assert.Equal(want, CurveTargets.Find(Spec.Templates[type], option));
        }

        foreach (string never in shared.GetProperty("never").EnumerateArray().Select(n => n.GetString()!)) Assert.True(CurveTargets.Find(Spec.Templates["synth"],
            never) is null || !CurveTargets.IsOption(never), never);
        foreach (JsonElement c in shared.GetProperty("now").EnumerateArray())
        {
            string text = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\n" + string.Join('\n', c.GetProperty("block").EnumerateArray().Select(l => l.GetString())) + "\n";
            BlockNode block = Parser.Parse(text, Spec).Blocks[0];
            double? want = c.GetProperty("value").ValueKind == JsonValueKind.Null ? null : c.GetProperty("value").GetDouble();
            Assert.True(want == CurveTargets.ValueNow(Spec.Templates[block.Type], block, c.GetProperty("option").GetString()!), c.GetProperty("name").GetString());
        }

        // what a template marks as a curve has a range here, but for a freeze, which is a word
        foreach (string file in Directory.EnumerateFiles(Path.Combine(Root, "spec", "templates"), "*.json"))
        {
            JsonElement template = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
            if (!template.TryGetProperty("sections", out JsonElement sections) || template.GetProperty("id").GetString() == "tracker") continue;
            foreach (JsonElement section in sections.EnumerateArray().Where(s => s.TryGetProperty("options", out _)))
            {
                foreach (JsonElement o in section.GetProperty("options").EnumerateArray().Where(o => o.TryGetProperty("curve", out JsonElement marked) && marked.GetBoolean()))
                {
                    string name = $"{template.GetProperty("id").GetString()}.{section.GetProperty("kind").GetString()}.{o.GetProperty("name").GetString()}";
                    Assert.True(known.Contains(name) || name.EndsWith(".freeze", StringComparison.Ordinal), name);
                }
            }
        }
    }

    [Fact]
    public void A_curve_that_is_shown_on_the_Playlist_is_chosen_also_when_its_check_is_still_to_come()
    {
        const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip c at 1 for 4 {\n  chords Am F C G\n}\n\nsynth pad {\n  from c.notes -> notes\nCURVE}\n\n"
            + "synth bass {\n  from c.notes -> notes\n}\n\nmixer mix {\nMIX  from pad.audio -> audio1\n  from bass.audio -> audio2\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";
        static string With(string pad, string mix) => Song.Replace("CURVE", pad, StringComparison.Ordinal).Replace("MIX", mix, StringComparison.Ordinal);
        WpfThread.Run(() =>
        {
            PlaylistView view = new() { Width = 900, Height = 400 };
            void Check(string text)
            {
                AmpleDocument doc = Parser.Parse(text, Spec);
                view.Show(doc, Spec, []);
                view.Derive();
            }

            string Said() => System.Windows.Automation.AutomationProperties.GetItemStatus(view);
            Check(With(string.Empty, string.Empty));
            view.ShowCurve("pad", "cutoff");
            Assert.DoesNotContain("cutoff", Said(), StringComparison.Ordinal);   // the song is still being checked
            Check(With("  cutoff auto(1:8000, 16:8000)\n", string.Empty));
            Assert.Contains("pad cutoff: point at bar 1, 8000 Hz", Said(), StringComparison.Ordinal);
            // a mixer with two sounds is on no line: its curves have a row in the lanes view only
            string mixed = With(string.Empty, "  gain1 auto(1:-4, 16:-4)\n");
            view.ShowCurve("mix", "gain1");
            Check(mixed);
            Assert.DoesNotContain("gain1", Said(), StringComparison.Ordinal);
            view.MixCurves = true;
            Check(mixed);
            Assert.Contains("mix gain1: point at bar 1, -4 dB", Said(), StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Bar_1_of_a_curve_is_where_the_build_begins_its_block()
    {
        foreach (JsonElement c in Shared("curve-bars").GetProperty("cases").EnumerateArray())
        {
            AmpleDocument doc = Parser.Parse(c.GetProperty("text").GetString()!, Spec);
            foreach (JsonProperty want in c.GetProperty("origins").EnumerateObject())
            {
                Assert.True(want.Value.GetInt32() == CurveBars.Origin(doc, doc.Blocks.First(b => b.Name == want.Name)), $"{c.GetProperty("name").GetString()}: {want.Name}");
            }

            // a clip that the Playlist laid inside its bar is heard later than its own time; nothing else is
            foreach (BlockNode block in doc.Blocks)
            {
                double want = c.TryGetProperty("late", out JsonElement late) && late.TryGetProperty(block.Name, out JsonElement bars) ? bars.GetDouble() : 0;
                Assert.True(Math.Abs(want - CurveBars.Late(doc, block)) < 1e-9, $"{c.GetProperty("name").GetString()}: {block.Name} is {CurveBars.Late(doc, block)} bars late, not {want}");
            }
        }
    }

    [Fact]
    public void A_new_curve_is_flat_at_the_value_that_holds_also_a_default()
    {
        const string text = "composition \"t\" { ample 1  tempo 120  master-seed 5 }\n\nsynth s {\n  cutoff 1.5 kHz\n}\n";
        SongEditContext context = new(Spec, t => Parser.Parse(t, Spec), () => new ParseOptions());
        SongEditResult written = CurveEdits.Set(text, context, "s", "cutoff", []);
        Assert.True(written.Ok, written.Error);
        Assert.Contains("auto(1:1500", written.Text!.Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        string standard = CurveTargets.PlainNumber(Spec.Templates["synth"].ParameterSpecs["attack"].Default, "ms")!.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains("auto(1:" + standard, CurveEdits.Set(text, context, "s", "attack", []).Text!.Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.False(CurveEdits.Set(text, context, "s", "math", []).Ok);
    }
}
