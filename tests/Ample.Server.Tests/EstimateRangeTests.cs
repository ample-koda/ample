using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Language;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

public sealed class EstimateRangeTests
{
    [Fact]
    public async Task A_range_build_is_estimated_as_the_whole_song_because_every_block_is_made_over_the_whole_song()
    {
        string? ampleRoot = AppContext.BaseDirectory;
        while (ampleRoot is not null && !File.Exists(Path.Combine(ampleRoot, "global.json"))) ampleRoot = Path.GetDirectoryName(ampleRoot);
        string root = ampleRoot ?? throw new InvalidOperationException("AMPLE root not found.");
        string folder = Path.Combine(Path.GetTempPath(), "ample-estimate-range-" + Guid.NewGuid().ToString("N"));
        string library = folder + "-library";
        const string Song = "composition \"s\" { ample 1  tempo 120  master-seed 1 }\nmidi-clip c {\n  chords Am F C G\n  bars 8\n}\n"
            + "piano p pinned@2.0 at 1 for 8 {\n  set felt-piano\n  from c.notes -> notes\n}\nmaster master {\n  channels stereo\n}\n";
        try
        {
            using (OpenProject project = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "estimate", null, CancellationToken.None)) { }
            await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), Song);
            await using ProjectSession session = await ProjectSession.OpenAsync(new ServerOptions(folder, root, LibraryHome: library), new EventBus(), CancellationToken.None);
            AmpleDocument parsed = Parser.Parse(Song, session.Spec);
            IReadOnlyList<IBlockRenderer> renderers = await session.RenderersAsync(CancellationToken.None);

            BuildEstimateReport whole = await StorageApi.EstimateAsync(session, parsed, renderers, session.NewControl(parsed, renderers), "bake", null, null, CancellationToken.None);
            BuildEstimateReport range = await StorageApi.EstimateAsync(session, parsed, renderers, session.NewControl(parsed, renderers), "bake",
                new Ample.Engine.Engine.BarRange(3, 2), null, CancellationToken.None);

            Assert.True(whole.Estimate.Bytes > 0);
            Assert.Equal(whole.Estimate.Blocks, range.Estimate.Blocks);
            Assert.Equal(whole.Estimate.Bytes, range.Estimate.Bytes);   // bars 3-4 of 8 still render every block over all 8 bars
            Assert.Equal(whole.Estimate.Seconds, range.Estimate.Seconds);
        }
        finally
        {
            try { Directory.Delete(folder, true); Directory.Delete(library, true); }
            catch (IOException) { }
        }
    }
}
