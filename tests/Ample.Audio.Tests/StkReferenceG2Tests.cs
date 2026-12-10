using System.Text.Json;

namespace Ample.Audio.Tests;

/// <summary>
/// Group 2 of the port (FM, modal, reverbs) against STK itself: spec-tests/physical/stk-reference-g2.json holds every 512th sample of each case of
/// stk-cases-g2.txt as the C++ of STK renders it (tools/stk-reference/harness-g2.cpp, MSVC x64 /fp:strict). Measured on 2026-12-10 the FM cases gave
/// the same bits as STK or differed by at most 2.5e-15 (the vibrato's sine table, made with EngineMath instead of the C library).
/// </summary>
public sealed class StkReferenceG2Tests
{
    private const double Tolerance = 1e-10;

    // the models of group 2 the cases cover
    private static readonly string[] Models = ["rhodey", "wurley", "tubebell", "beethree", "hevymetl", "percflut", "fmvoices", "modalbar", "bandedwg", "voicform", "mesh2d", "resonate"];
    private static readonly string Folder = Path.Combine(FindRoot(), "spec-tests", "physical");
    private static readonly List<StkCaseRunner.Case> Cases = G2Runner.Read(Path.Combine(Folder, "stk-cases-g2.txt"));
    private static readonly JsonElement Reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(Folder, "stk-reference-g2.json"))).RootElement;

    public static TheoryData<string> Names()
    {
        TheoryData<string> data = [];
        foreach (StkCaseRunner.Case c in Cases) data.Add(c.Name);
        return data;
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Each_case_gives_the_samples_of_stk(string name)
    {
        JsonElement expected = Reference.GetProperty("cases").EnumerateArray().Single(c => c.GetProperty("name").GetString() == name);
        double[] ours = G2Runner.Render(Cases.Single(c => c.Name == name));
        Assert.Equal(expected.GetProperty("count").GetInt32(), ours.Length);
        int step = expected.GetProperty("step").GetInt32();
        double[] samples = [.. expected.GetProperty("samples").EnumerateArray().Select(v => v.GetDouble())];
        double worst = 0;
        int at = -1;
        for (int k = 0; k < samples.Length; k++)
        {
            double d = Math.Abs(ours[k * step] - samples[k]);
            if (d > worst)
            {
                worst = d;
                at = k * step;
            }
        }

        Assert.True(worst <= Tolerance, $"{name}: sample {at} is {(at < 0 ? 0 : ours[at])}, STK gives {(at < 0 ? 0 : samples[at / step])} (difference {worst})");
        Assert.Equal(expected.GetProperty("peak").GetDouble(), ours.Max(Math.Abs), Tolerance);
        Assert.True(samples.Any(v => v != 0), $"{name} is silent in the reference");
    }

    [Fact]
    public void The_cases_cover_every_model_several_rates_and_the_voicer()
    {
        Assert.Equal(Models.Concat(G2Runner.Reverbs).Order(), Cases.Select(c => c.Model).Distinct().Order());
        Assert.All(Models, m => Assert.True(Ample.Audio.Engine.PhysicalModels.All.ContainsKey(m), m));
        Assert.Contains(Cases, c => c.Rate == 44100);
        Assert.Contains(Cases, c => c.Rate == 48000);
        Assert.Contains(Cases, c => c.Voices > 1 && c.Notes.Count > c.Voices);
    }

    private static string FindRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "spec-tests")) && Directory.Exists(Path.Combine(dir.FullName, "src"))) return dir.FullName;
        }

        throw new DirectoryNotFoundException("AMPLE folder not found");
    }
}
