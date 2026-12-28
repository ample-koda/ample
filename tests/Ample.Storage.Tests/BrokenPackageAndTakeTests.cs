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
        TxPackage package = TxPackage.Open(Package("{}", Head.Replace("\"text\"", "\"base64\"", StringComparison.Ordinal)));
        Assert.Equal("AMP5421", Assert.Throws<AmpleException>(() => package.ReadBytes(package.Entries[0])).DiagnosticCode);
        string zip = Path.Combine(folder, "a.ampletx.zip");
        File.WriteAllText(zip, "no zip at all");
        Assert.Equal("AMP5421", Assert.Throws<AmpleException>(() => TxPackage.Unwrap(zip, folder)).DiagnosticCode);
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
