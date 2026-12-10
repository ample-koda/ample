using System.IO;
using System.Text.Json.Nodes;
using Ample.Storage.Package;

namespace Ample.Serendipity.Tests;

/// <summary>V4: the read-only viewer of an .ampletx package shows what it is, its files and its song, and takes out its master under its hash.</summary>
public sealed class TxOverviewTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-txview-" + Guid.NewGuid().ToString("N"));

    public TxOverviewTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public void A_package_shows_its_kind_files_song_and_master()
    {
        string path = Path.Combine(folder, "song.ampletx");
        byte[] wav = [.. "RIFF"u8.ToArray(), 1, 2, 3, 4];
        TxWriter.Write(path, "full", new JsonObject { ["project"] = "demo" },
        [
            new TxSource("song.amplet", AmpleTx.Roles.Song, "text/plain", "song.amplet", "song.amplet", Text: "master master {\n}\n"),
            new TxSource("master.wav", AmpleTx.Roles.Master, "audio/wav", "master.wav", "master.wav", Bytes: wav),
        ]);
        TxOverview o = TxOverview.Read(path, Path.Combine(folder, "tmp"));
        Assert.StartsWith("Kind: full", o.Summary[0], StringComparison.Ordinal);
        Assert.Contains(o.Summary, l => l.StartsWith("Project:", StringComparison.Ordinal));
        Assert.Equal(2, o.Entries.Count);
        Assert.Contains("master master", o.SongText, StringComparison.Ordinal);
        Assert.NotNull(o.MasterFile);
        Assert.Equal(Path.Combine(folder, "tmp"), Path.GetDirectoryName(o.MasterFile));
        Assert.Equal(wav, File.ReadAllBytes(o.MasterFile!));
    }

    [Fact]
    public void Plain_and_zipped_packages_open_in_the_viewer() =>
        Assert.True(TxPackageDocument.Is("a.ampletx") && TxPackageDocument.Is("b.AMPLETX.zip") && !TxPackageDocument.Is("c.zip"));
}
