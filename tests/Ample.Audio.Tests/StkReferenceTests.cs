using System.Text.Json;

namespace Ample.Audio.Tests;

/// <summary>
/// The C# port of STK against STK itself: spec-tests/physical/stk-reference.json holds every 512th sample of each case of stk-cases.txt as the C++
/// of STK renders it (tools/stk-reference/harness.cpp, MSVC x64 /fp:strict). The port takes sin, cos, log, pow and atan2 from functions that give the
/// same bits on every machine instead of the C library, so a coefficient can be a few units in the last place away: measured on 2026-12-10 the
/// largest difference was 1.5e-12 (stifkarp, eight voices); with the C library's functions the port gave the same bits as STK in every case.
/// Group 1 (winds, bowed and plucked strings), measured on 2026-12-10: largest difference 2.4e-12 (bowed, three voices). The whistle's pea moves
/// chaotically, so a last-bit difference grows after about 8000 samples: its cases are 6000 samples long.
/// </summary>
public sealed class StkReferenceTests
{
    private const double Tolerance = 1e-10;
    private static readonly string Folder = Path.Combine(FindRoot(), "spec-tests", "physical");
    private static readonly List<StkCaseRunner.Case> Cases = StkCaseRunner.Read(Path.Combine(Folder, "stk-cases.txt"));
    private static readonly JsonElement Reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(Folder, "stk-reference.json"))).RootElement;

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
        double[] ours = StkCaseRunner.Render(Cases.Single(c => c.Name == name));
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
        // group 2 has its own cases (stk-cases-g2.txt, StkReferenceG2Tests); together the two files cover every model of the block
        IEnumerable<string> group2 = StkCaseRunner.Read(Path.Combine(FindRoot(), "spec-tests", "physical", "stk-cases-g2.txt")).Select(c => c.Model);
        Assert.Equal(Ample.Audio.Engine.PhysicalModels.All.Keys.Order(), Cases.Select(c => c.Model).Concat(group2).Distinct().Where(m => !G2Runner.Reverbs.Contains(m)).Order());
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
