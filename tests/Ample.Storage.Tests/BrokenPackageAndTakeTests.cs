using System.Buffers.Binary;
using System.Text;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Storage.Package;
using Ample.Storage.Quality;

namespace Ample.Core.Tests;

/// <summary>SA-14: a broken package or take is refused by its reader in the reader's own words, never with a stray exception.</summary>
public sealed class BrokenPackageAndTakeTests : IDisposable
{
    private const string Head = "{\"path\":\"a.txt\",\"role\":\"source\",\"encoding\":\"text\",\"sha256\":"
        + "\"87428fc522803d31065e7bce3cf03fe475096631e5e07bbd7a0fde60c4cf25c7\",\"size\":2,\"bodyBytes\":3,\"trailingNewline\":true}";

    private readonly string folder = Directory.CreateTempSubdirectory("ample-broken-tx-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    private string Package(string manifest, string head)
    {
        string path = Path.Combine(folder, "a.ampletx");
        File.WriteAllText(path, $"#AMPLETX 1\n#kind full\n#manifest {manifest}\n#entry {head}\n|a\n#end\n#endpackage\n");
        return path;
    }

    [Fact]
    public void The_package_these_tests_break_is_a_good_one() => Assert.Equal("a.txt", Assert.Single(TxPackage.Open(Package("{}", Head)).Entries).Path);

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("3")]
    [InlineData("\"text\"")]
    [InlineData("{")]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"path\":\"a\",\"path\":\"b\"}")]
    public void An_entry_head_that_is_no_entry_is_a_damaged_package(string head) =>
        Assert.Equal("AMP5421", Assert.Throws<AmpleException>(() => TxPackage.Open(Package("{}", head))).DiagnosticCode);

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{")]
    [InlineData("{\"a\":1,\"a\":2}")]
    public void A_manifest_that_is_no_object_is_a_damaged_package(string manifest) =>
        Assert.Equal("AMP5421", Assert.Throws<AmpleException>(() => TxPackage.Open(Package(manifest, Head))).DiagnosticCode);

    [Theory]
    [InlineData("\"path\":\"a.txt\"", "\"path\":7")]
    [InlineData("\"path\":\"a.txt\"", "\"path\":null")]
    [InlineData("\"path\":\"a.txt\"", "\"path\":{}")]
    [InlineData("\"size\":2", "\"size\":\"2\"")]
    [InlineData("\"size\":2", "\"size\":99999999999999999999")]
    [InlineData("\"bodyBytes\":3", "\"bodyBytes\":3.5")]
    [InlineData("\"trailingNewline\":true", "\"trailingNewline\":\"yes\"")]
    public void A_field_of_another_kind_is_a_damaged_package(string good, string bad) =>
        Assert.Equal("AMP5421", Assert.Throws<AmpleException>(() => TxPackage.Open(Package("{}", Head.Replace(good, bad, StringComparison.Ordinal)))).DiagnosticCode);

    [Fact]
    public void A_body_that_is_no_base64_and_a_zip_that_is_no_zip_are_damaged_packages()
    {
        string path = Package("{}", Head.Replace("\"text\"", "\"base64\"", StringComparison.Ordinal).Replace("\"bodyBytes\":3", "\"bodyBytes\":5", StringComparison.Ordinal));
        File.WriteAllText(path, File.ReadAllText(path).Replace("|a\n", "|a||\n", StringComparison.Ordinal));
        TxPackage package = TxPackage.Open(path);
        Assert.Equal("AMP5421", Assert.Throws<AmpleException>(() => package.ReadBytes(package.Entries[0])).DiagnosticCode);
        string zip = Path.Combine(folder, "a.ampletx.zip");
        File.WriteAllText(zip, "no zip at all");
        Assert.Equal("AMP5421", Assert.Throws<AmpleException>(() => TxPackage.Unwrap(zip, folder)).DiagnosticCode);
    }

    // the head says one size and the body has another: refused before anything is read or written
    [Theory]
    [InlineData("text", 0, 3)]
    [InlineData("text", 1, 5)]
    [InlineData("text", 3, 3)]
    [InlineData("text", -1, 3)]
    [InlineData("text", long.MaxValue, 3)]
    [InlineData("base64", 1, 1_000)]
    [InlineData("base64", 4, 5)]
    [InlineData("base64", -1, 5)]
    [InlineData("base64", long.MaxValue, 5)]
    public void A_size_that_does_not_belong_to_the_body_is_a_damaged_package(string encoding, long size, int body)
    {
        string head = Head.Replace("\"text\"", $"\"{encoding}\"", StringComparison.Ordinal).Replace("\"size\":2", $"\"size\":{size}", StringComparison.Ordinal)
            .Replace("\"bodyBytes\":3", $"\"bodyBytes\":{body}", StringComparison.Ordinal);
        string path = Package("{}", head);
        File.WriteAllText(path, File.ReadAllText(path).Replace("|a\n", new string('A', body - 1) + "\n", StringComparison.Ordinal));
        Assert.Contains("size", Assert.Throws<AmpleException>(() => TxPackage.Open(path)).Message, StringComparison.Ordinal);
    }

    // a body inside its bounds can still hold more than the size: reading stops there, so no more than the size is ever written
    [Fact]
    public void A_text_that_is_longer_than_it_says_is_not_written_past_its_size()
    {
        string path = Package("{}", Head.Replace("\"size\":2", "\"size\":100000", StringComparison.Ordinal).Replace("\"bodyBytes\":3", "\"bodyBytes\":200002", StringComparison.Ordinal));
        File.WriteAllText(path, File.ReadAllText(path).Replace("|a\n", "|" + new string('a', 200_000) + "\n", StringComparison.Ordinal));
        using TxPackage package = TxPackage.Open(path);
        using MemoryStream written = new();
        Assert.Equal("AMP5423", Assert.Throws<AmpleException>(() => package.CopyTo(package.Entries[0], written)).DiagnosticCode);
        Assert.InRange(written.Length, 0, 100_000);
    }

    [Fact]
    public void Texts_of_every_shape_come_back_as_they_went_in()
    {
        string[] texts = ["", "\n", "\n\n", "a", "a\n", "|", "é\n|x\n\n", new string('\n', 70_000), new string('\n', 70_000) + "a", new string('b', 65_535) + "\nc\n", new string('b', 65_536)];
        string path = Path.Combine(folder, "texts.ampletx");
        TxWriter.Write(path, "full", [], [.. texts.Select((t, i) => new TxSource($"{i:D2}.txt", AmpleTx.Roles.Source, "text/plain", "t", "t", Text: t))]);
        using TxPackage package = TxPackage.Open(path);
        Assert.Equal(texts, package.Entries.Select(package.ReadText));
        Assert.All(package.Entries, e => Assert.Equal("text", e.Encoding));
    }

    [Fact]
    public async Task A_package_cut_or_changed_anywhere_is_opened_or_refused()
    {
        byte[] good = File.ReadAllBytes(Package("{}", Head));
        string path = Path.Combine(folder, "bad.ampletx");
        int refused = await BrokenFiles.ReadAll(BrokenFiles.Of(good, 0, good.Length), f => { File.WriteAllBytes(path, f); TxPackage.Open(path); }, typeof(AmpleException));
        Assert.True(refused > 1000, $"{refused} files were refused");
    }

    [Fact]
    public async Task A_broken_take_is_measured_or_refused()
    {
        short[] sound = [.. Enumerable.Range(0, 4000).Select(i => (short)(i * 7))];
        IEnumerable<(string, byte[])> files = BrokenFiles.Of(Wav.Encode(sound, 8000), 0, 60).Concat(BrokenFiles.Of(StereoWav.Encode(new StereoBuffer(sound, sound), 8000), 0, 60));
        await BrokenFiles.ReadAll(
            files,
            f =>
            {
                (float[][] channels, int rate) = AudioAnalysis.ReadChannels(f);
                AudioAnalysis.Measure(channels, rate);
            },
            typeof(InvalidDataException));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(1_431_655_766)]
    [InlineData(int.MaxValue)]
    public void A_take_at_a_senseless_sample_rate_cannot_be_measured(int rate)
    {
        byte[] wav = Wav.Encode(new short[4000], 8000);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24), rate);
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Throws<InvalidDataException>(() => AudioAnalysis.ReadChannels(wav));
    }
}
