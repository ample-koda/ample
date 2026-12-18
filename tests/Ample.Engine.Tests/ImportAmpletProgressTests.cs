using System.Collections.Concurrent;
using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary>The blocks of an imported song report their progress under the name of the import block when the build asks for it (the export window, 2026-12-17).</summary>
public sealed class ImportAmpletProgressTests : IDisposable
{
    private const string Inner = "composition \"Inner\" { ample 3  takes 16  tempo 96  master-seed 20261017 }\n\nmidi-clip phrase {\n  chords C Am\n  bars 2\n}\n\n"
        + "synth pad {\n  wave triangle\n  gain -12 dB\n  from phrase.notes -> notes\n}\n\nmaster output {\n  from pad.audio -> audio\n}\n";

    private const string Outer = "composition \"Outer\" { ample 3  takes 16  tempo 120  master-seed 5 }\n\nimport-amplet intro at 1 for 2 {\n  file songs/inner\n}\n\n"
        + "master master {\n  from intro.audio -> audio\n}\n";

    private readonly EngineRig rig = EngineRig.CreateAsync().GetAwaiter().GetResult();

    public ImportAmpletProgressTests()
    {
        string full = Path.Combine(rig.ProjectRoot, "songs", "inner.amplet");
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, Inner);
    }

    public void Dispose() => rig.Dispose();

    private async Task<(string[] Done, string[] Detail)> Build(bool imports)
    {
        ConcurrentQueue<string> done = new(), detail = new();
        BuildOptions options = new("bake", Progress: (b, _) => done.Enqueue(b), Detail: d => detail.Enqueue(d.Block)) { ReportImports = imports };
        await rig.Engine.BuildAsync(EngineRig.Parse(Outer), options);
        return ([.. done.Distinct()], [.. detail.Distinct()]);
    }

    [Fact]
    public async Task With_imports_reported_the_blocks_of_the_imported_song_carry_the_name_of_the_import_block()
    {
        (string[] done, string[] detail) = await Build(imports: true);
        Assert.Contains("intro", done);
        Assert.Contains("intro/pad", done);
        Assert.Contains("intro/phrase", done);
        Assert.Contains("intro/output", done);
        Assert.Contains(detail, b => b.StartsWith("intro/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_it_only_the_blocks_of_the_song_itself_report()
    {
        (string[] done, string[] detail) = await Build(imports: false);
        Assert.Contains("intro", done);
        Assert.DoesNotContain(done, b => b.Contains('/', StringComparison.Ordinal));
        Assert.DoesNotContain(detail, b => b.Contains('/', StringComparison.Ordinal));
    }
}
