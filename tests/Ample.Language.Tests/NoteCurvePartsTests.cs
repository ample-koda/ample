using System.Text.Json.Nodes;

namespace Ample.Language.Tests;

/// <summary>A stretch of a curve inside a note, from the cases the web reads too (web/lib/test/note-curve-parts.test.mjs).</summary>
public sealed class NoteCurvePartsTests
{
    [Fact]
    public void A_stretch_of_a_curve_has_the_values_of_its_own_place()
    {
        string file = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "nectar", "note-curve-parts.json");
        foreach (JsonNode? one in JsonNode.Parse(File.ReadAllText(file))!["cases"]!.AsArray())
        {
            long Micro(string name) => (long)Math.Round(one![name]!.GetValue<double>() * 1_000_000);
            string cut = NoteCurveParts.CutExt(";pan=5;xcurve=" + one!["curve"]!.GetValue<string>(), Micro("from"), Micro("length"));
            Assert.Equal(";pan=5;xcurve=" + one["out"]!.GetValue<string>(), cut);
        }
    }

    [Fact]
    public void Marks_without_a_curve_stay_to_the_letter() => Assert.Equal(";pan=5;odd", NoteCurveParts.CutExt(";pan=5;odd", 1, 1));
}
