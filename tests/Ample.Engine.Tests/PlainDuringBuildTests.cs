using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// Takes are written plain during a build and packed afterwards (owner, 2026-12-19, plan D): <see cref="TakeStore.PlainForNow"/> leaves every take as
/// plain WAV, <see cref="Takebank.CompressTakes"/> packs them in place, and the takes, their ids and their bytes are the same as with packing during the build.
/// </summary>
[Trait("Category", "Takebank")]
public sealed class PlainDuringBuildTests : IDisposable
{
    private const int Rate = 44100;
    private readonly string folder = Directory.CreateTempSubdirectory("ample-plain-build-").FullName;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
            // A locked file on Windows must not fail the run.
        }
    }

    private static short[] Ring() => [.. Enumerable.Range(0, 3 * Rate).Select(i => (short)(8000 * Math.Sin(i * 0.05)))];

    private const string Song =
        "composition \"s\" { ample 2  tempo 120  master-seed 1 }\n"
        + "midi-clip o at 1 for 2 {\n  notes 1:0:1:46:127 2:0:1:50:100\n}\n"
        + "sampler open at 1 for 2 {\n  from o.notes -> notes\n  file samples/ring.wav\n  root 46\n}\n"
        + "master out {\n  from open.audio -> audio\n}\n";

    private async Task<(BuildEngine Engine, Takebank Bank, AmpleDocument Doc)> RigAsync()
    {
        string root = Path.Combine(folder, "p");
        PhysicalFileSystem fs = new();
        using OpenProject p = await ProjectStore.CreateAsync(fs, new SystemClock(), new GuidV7Generator(), root, "proj");
        Takebank bank = Takebank.Open(fs, new SystemClock(), root);
        Directory.CreateDirectory(Path.Combine(root, "samples"));
        await File.WriteAllBytesAsync(Path.Combine(root, "samples", "ring.wav"), Wav.Encode(Ring(), Rate));
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = Parser.Parse(Song, EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return (new BuildEngine(bank, EngineRig.Spec, p.Manifest.Id, root), bank, doc);
    }

    private static byte[] Read(Takebank bank, string dataId)
    {
        using Stream s = bank.OpenData(dataId);
        using MemoryStream ms = new();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    [Fact]
    public async Task A_build_writes_plain_and_the_takes_are_packed_afterwards_with_the_same_ids_and_bytes()
    {
        (BuildEngine engine, Takebank bank, AmpleDocument doc) = await RigAsync();
        BuildReport plain = await engine.BuildAsync(doc, new BuildOptions() { Store = TakeStore.PlainForNow });
        string[] takes = [.. plain.Blocks.Where(b => b.Status == "rendered").Select(b => b.TakeId!)];
        TakeDataRef master = bank.GetTake(plain.MasterTakeId!).Data[0];
        Assert.True(bank.IsPlainWav(master.DataId));   // before the fix: packed during the build
        byte[] before = Read(bank, master.DataId);

        (long freed, IReadOnlyList<string> inUse) = bank.CompressTakes(takes, CancellationToken.None);
        Assert.Empty(inUse);
        Assert.True(freed > 0);
        Assert.False(bank.IsPlainWav(master.DataId));
        Assert.Equal(before, Read(bank, master.DataId));

        // packing during the build gives the same takes: all of them come from the cache
        BuildReport again = await engine.BuildAsync(doc, new BuildOptions() { Store = TakeStore.AsConfigured });
        Assert.Equal(plain.MasterTakeId, again.MasterTakeId);
        Assert.Equal(0, again.Misses);
    }

    [Fact]
    public async Task Packing_afterwards_leaves_the_takes_plain_when_the_project_keeps_them_as_wav()
    {
        (BuildEngine engine, Takebank bank, AmpleDocument doc) = await RigAsync();
        (StorageSettings.Default with { Intermediates = "wav" }).Save(Path.Combine(folder, "p"));
        BuildReport plain = await engine.BuildAsync(doc, new BuildOptions() { Store = TakeStore.PlainForNow });
        TakeDataRef master = bank.GetTake(plain.MasterTakeId!).Data[0];
        Assert.Equal(0, bank.CompressTakes([plain.MasterTakeId!], CancellationToken.None).Freed);
        Assert.True(bank.IsPlainWav(master.DataId));
    }

    [Fact]
    public async Task A_take_that_is_open_for_playback_stays_plain_and_is_named()
    {
        (BuildEngine engine, Takebank bank, AmpleDocument doc) = await RigAsync();
        BuildReport plain = await engine.BuildAsync(doc, new BuildOptions() { Store = TakeStore.PlainForNow });
        TakeDataRef master = bank.GetTake(plain.MasterTakeId!).Data[0];
        using (Stream playing = bank.OpenDataSeekable(master.DataId, () => new MemoryStream(), CancellationToken.None))
        {
            IReadOnlyList<string> inUse = bank.CompressTakes([plain.MasterTakeId!], CancellationToken.None).InUse;
            if (!OperatingSystem.IsWindows())
            {
                Assert.Empty(inUse);   // elsewhere a file that is open can be replaced: the reader keeps the old bytes
                return;
            }

            Assert.Contains(master.DataId, inUse);
        }

        Assert.True(bank.IsPlainWav(master.DataId));
        Assert.Empty(bank.CompressTakes([plain.MasterTakeId!], CancellationToken.None).InUse);
        Assert.False(bank.IsPlainWav(master.DataId));
    }
}
