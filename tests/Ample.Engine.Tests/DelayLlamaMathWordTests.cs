using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// The Delay Llama has no math word (#2790): it sings with the engine's maths in every reading (DelayLlama uses EngineMath), and its browser twin does the same.
/// A song that still has the line, written by the step from ample 2 before that, parses with a warning and builds the same samples, in ample 2 and in ample 3.
/// </summary>
public sealed class DelayLlamaMathWordTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-llama-math-").FullName;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(folder, true); } catch (IOException) { }
    }

    private static string Song(int version, string llamaLines) =>
        $"composition \"s\" {{ ample {version}  tempo 120  master-seed 1 }}\n"
        + "midi-clip m at 1 for 2 {\n  notes 1:0:1:57:100 1:2:1:64:90 2:0:2:60:100\n}\n"
        + "delay-llama voice at 1 for 2 {\n" + llamaLines + "  from m.notes -> notes\n}\n"
        + "master out {\n  tail off\n  limiter -3 dB\n  from voice.audio -> audio\n}\n";

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, EngineRig.Spec);
    }

    private async Task<short[]> Built(string song)
    {
        string root = Path.Combine(folder, "p" + Guid.NewGuid().ToString("N")[..8]);
        PhysicalFileSystem fs = new();
        using OpenProject p = await ProjectStore.CreateAsync(fs, new SystemClock(), new GuidV7Generator(), root, "proj");
        Takebank bank = Takebank.Open(fs, new SystemClock(), root);
        BuildEngine engine = new(bank, EngineRig.Spec, p.Manifest.Id, root);
        BuildReport report = await engine.BuildAsync(Parse(song), new BuildOptions());
        BlockResult r = report.Blocks.Single(b => b.Block == "out");
        Assert.True(r.Status is "rendered" or "cached", r.Status + ": " + r.Message);
        TakeRecord take = bank.GetTake(r.TakeId!);
        await using Stream data = bank.OpenData(take.Data[0].DataId);
        using MemoryStream ms = new();
        await data.CopyToAsync(ms);
        return Wav.Decode(ms.ToArray()).Samples;
    }

    [Theory]
    [InlineData(2, "math ample-legacy-v0.2.2")]
    [InlineData(2, "math exact")]
    [InlineData(3, "math ample-legacy-v0.2.2")]
    [InlineData(3, "math exact")]
    public async Task A_math_line_in_a_delay_llama_block_warns_and_gives_the_same_samples(int version, string line)
    {
        AmpleDocument doc = Parse(Song(version, "  " + line + "\n"));
        Diagnostic warning = Assert.Single(doc.Diagnostics, d => d.Code == "AMP2106");
        Assert.Equal(Severity.Warning, warning.Severity);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error || d.Code == "AMP2003");

        short[] bare = await Built(Song(version, string.Empty));
        short[] written = await Built(Song(version, "  " + line + "\n"));
        Assert.Contains(bare, v => v != 0);
        Assert.Equal(bare, written);
    }

    [Fact]
    public void The_step_from_ample_2_writes_no_math_line_in_a_delay_llama_block()
    {
        SongMigrationPlan plan = AmpleMigration.Plan(Song(2, string.Empty), EngineRig.Spec);
        Assert.Equal(AmpleVersions.Current, plan.To);
        string llama = plan.Text[plan.Text.IndexOf("delay-llama voice", StringComparison.Ordinal)..plan.Text.IndexOf("master out", StringComparison.Ordinal)];
        Assert.DoesNotContain("math", llama, StringComparison.Ordinal);
        Assert.Contains("limit ample-legacy-v0.2.2", llama, StringComparison.Ordinal);   // its other step stays: the knee of ample 2
    }
}
