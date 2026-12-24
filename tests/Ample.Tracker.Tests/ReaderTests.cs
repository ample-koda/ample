using System.Text.Json;
using Ample.Tracker.Formats;

namespace Ample.Tracker.Tests;

/// <summary>Readers of the five formats, over the files that tools/tracker-oracle/files.py makes.</summary>
public class ReaderTests
{
    public static TheoryData<string> Files => [.. TrackerFixtures.Names];

    public static TheoryData<string> Refused => [.. TrackerFixtures.Files.List("refused").Select(f => f.Str("name"))];

    [Theory]
    [MemberData(nameof(Files))]
    [Trait("Matrix", "KF-01 KF-02 KF-03 KF-05 KF-06 KF-07 KF-08 KF-09 KF-10 KF-11 KF-12 KF-13 KF-14 KF-15 KF-17 KF-18 KF-19 KS-04")]
    public void A_file_is_read_as_it_was_made(string name)
    {
        JsonElement file = TrackerFixtures.File(name);
        byte[] bytes = TrackerFixtures.Bytes(name);
        TrackerReadResult read = TrackerFormats.Read(bytes, TrackerLimits.Default, CancellationToken.None);
        Assert.True(read.Module is not null, string.Join('\n', read.Issues.Select(i => $"{i.Code} {i.Message}")));
        foreach (JsonProperty wanted in file.GetProperty("expect").EnumerateObject())
        {
            TrackerFixtures.AssertIs(wanted.Value, TrackerFixtures.Dig(read.Module, wanted.Name), wanted.Name);
        }

        if (file.TryGetProperty("issues", out JsonElement issues))
        {
            foreach (JsonElement code in issues.EnumerateArray()) Assert.Contains(read.Issues, i => i.Code == code.GetString());
        }

        Assert.DoesNotContain(read.Issues, i => i.Severity == TrackerSeverity.Error);
        Assert.Equal(bytes, read.Module.Original.ToArray());
        TrackerSniff sniff = Assert.IsType<TrackerSniff>(TrackerFormats.Sniff(bytes));
        Assert.Equal(read.Module.Title, sniff.Title);
        Assert.Equal(read.Module.Profile.Format, sniff.Format);
    }

    [Theory]
    [MemberData(nameof(Refused))]
    [Trait("Matrix", "KF-04")]
    public void What_is_no_module_is_refused_with_a_reason(string name)
    {
        JsonElement file = TrackerFixtures.File(name);
        TrackerReadResult read = TrackerFormats.Read(TrackerFixtures.Bytes(name), TrackerLimits.Default, CancellationToken.None);
        Assert.Null(read.Module);
        TrackerIssue error = Assert.Single(read.Issues, i => i.Severity == TrackerSeverity.Error);
        Assert.Equal(file.Str("code"), error.Code);
        if (file.TryGetProperty("says", out JsonElement says)) Assert.Contains(says.GetString()!, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_character_of_a_code_page_comes_back()
    {
        foreach (CodePage page in new[] { CodePage.Latin1, CodePage.Dos, CodePage.Windows })
        {
            for (int b = 1; b < 256; b++) Assert.Equal((page, b), (page, TextCodec.ByteOf(TextCodec.CharOf(b, page), page)));
        }

        Assert.Equal("Çé", TextCodec.Decode([128, 130, 0, 32], CodePage.Dos));
        EncodedText cut = TextCodec.Encode("a€b", CodePage.Dos, 2);
        Assert.Equal(new byte[] { 97, 63 }, cut.Data);
        Assert.Equal(2, cut.Lost);
    }

    [Fact]
    public void Letters_and_numbers_of_effects_go_both_ways()
    {
        foreach (TrackerFormat format in Enum.GetValues<TrackerFormat>())
        {
            string letters = EffectLetters.All(format);
            Assert.Equal(letters.Length, letters.Distinct().Count());
            foreach (char letter in letters)
            {
                TrackerEffect effect = EffectLetters.EffectOf(format, letter, 1);
                Assert.Equal((format, letter), (format, EffectLetters.LetterOf(format, effect)));
            }
        }

        Assert.Equal("0123456789ABCDEF", EffectLetters.All(TrackerFormat.Mod));
        Assert.Equal("ABCDEFGHIJKLMNOPQRSTUVWXYZ#\\:+*", EffectLetters.All(TrackerFormat.Mptm));
        Assert.Equal(TrackerEffect.Tempo, EffectLetters.EffectOf(TrackerFormat.Xm, 'F', 32));
        Assert.Equal(TrackerEffect.Raw, EffectLetters.EffectOf(TrackerFormat.Mod, 'G', 1));
        Assert.Equal(VolumeCommand.None, EffectLetters.VolumeCommandOf(TrackerFormat.S3m, 'a'));
        Assert.Equal(VolumeCommand.Cue, EffectLetters.VolumeCommandOf(TrackerFormat.Mptm, 'o'));
    }

    [Fact]
    public void Samples_go_into_a_file_and_come_out_the_same()
    {
        short[] wide = [0, 1, -1, 32767, -32768, 1234, -4321, 77], small = [0, 1, -1, 127, -128, 12, -43, 77];
        foreach (SampleStorage storage in new[] { SampleStorage.Raw, SampleStorage.Delta })
        {
            foreach (int kind in Enumerable.Range(0, 16))
            {
                bool is16 = (kind & 1) != 0;
                int channels = (kind & 2) != 0 ? 2 : 1;
                SampleSource source = new(storage, (kind & 4) != 0, (kind & 8) != 0 && is16);
                short[] data = is16 ? wide : small;
                byte[] bytes = SampleCoding.Write(data, 8 / channels, channels, is16, source);
                DecodedSample back = SampleCoding.Read(new Bytes(bytes, bytes.Length), 0, 8 / channels, channels, is16, source);
                Assert.Equal(data, back.Data);
                Assert.False(back.Cut);
            }
        }
    }

    [Fact]
    [Trait("Matrix", "KF-16")]
    public void Packed_samples_come_back_and_are_smaller()
    {
        short[] wide = new short[0x4000 * 2 + 77], small = new short[0x8000 + 5];
        for (int i = 0; i < wide.Length; i++) wide[i] = (short)(i % 1000 < 500 ? (i % 63 * 500) - 15000 : i % 7);
        for (int i = 0; i < small.Length; i++) small[i] = (sbyte)(i % 4000 < 3000 ? i / 100 % 90 : i * 91);
        foreach (int kind in Enumerable.Range(0, 8))
        {
            bool is16 = (kind & 1) != 0, twice = (kind & 2) != 0;
            int channels = (kind & 4) != 0 ? 2 : 1;
            short[] data = is16 ? wide : small;
            int frames = data.Length / channels;
            List<byte> packed = [];
            for (int c = 0; c < channels; c++) packed.AddRange(ItCompression.Pack(data, c, channels, frames, is16, twice, CancellationToken.None));
            Assert.InRange(packed.Count, 1, data.Length * (is16 ? 2 : 1));
            DecodedSample back = ItCompression.Unpack(new Bytes([.. packed], packed.Count), 0, frames, channels, is16, twice);
            Assert.False(back.Cut);
            Assert.Equal(packed.Count, back.Used);
            Assert.True(data.AsSpan(0, frames * channels).SequenceEqual(back.Data), $"kind {kind}");
        }
    }

    [Fact]
    [Trait("Matrix", "KS-09")]
    public void A_cancelled_read_stops()
    {
        using CancellationTokenSource stop = new();
        stop.Cancel();
        foreach (string name in new[] { "mod-sample", "s3m-instruments", "xm-104", "it-214", "mptm-everything" })
        {
            Assert.ThrowsAny<OperationCanceledException>(() => TrackerFormats.Read(TrackerFixtures.Bytes(name), TrackerLimits.Default, stop.Token));
        }
    }
}
