using System.Text;
using System.Text.RegularExpressions;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// The clean-up finds the take ids a file names by searching its bytes (2026-12-19, it read 432 MB of AI working files as text before); it must find exactly
/// the ids the pattern finds in the text, also across the reads, in a file of any size and in a UTF-16 file.
/// </summary>
[Trait("Category", "Takebank")]
public sealed class TakeIdScanTests
{
    private static readonly string A = "sha256:" + new string('a', 64);
    private static readonly string B = "sha256:" + string.Concat(Enumerable.Repeat("0123456789abcdef", 4));

    private static HashSet<string> Expected(string text) =>
        [.. Regex.Matches(text, "sha256:[0-9a-f]{64}", RegexOptions.None, TimeSpan.FromSeconds(2)).Select(m => m.Value)];

    // reads a few bytes at a time, so every id crosses a read
    private sealed class Trickle(byte[] data, int step) : MemoryStream(data)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, step));
    }

    private static HashSet<string> Scan(byte[] bytes, int step = int.MaxValue)
    {
        HashSet<string> found = [];
        using Stream stream = step == int.MaxValue ? new MemoryStream(bytes) : new Trickle(bytes, step);
        StorageService.ScanStream(stream, found);
        return found;
    }

    public static TheoryData<string> Texts => new()
    {
        A,
        "x" + A + "y" + B,
        A + B,
        "sha256:" + A,
        "sha256:" + new string('a', 63) + "g",
        "SHA256:" + new string('a', 64),
        "sha256:" + new string('A', 64),
        A + "f",
        "café " + A + " ü",
        A[..70],
        string.Empty,
        "sha",
    };

    [Theory]
    [MemberData(nameof(Texts))]
    public void The_ids_are_the_ones_the_pattern_finds(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        Assert.Equal(Expected(text), Scan(bytes));
        Assert.Equal(Expected(text), Scan(bytes, 1));
        Assert.Equal(Expected(text), Scan(bytes, 5));
    }

    [Fact]
    public void An_id_on_every_place_around_a_read_of_the_buffer_is_found()
    {
        for (int pad = (1 << 16) - 80; pad < (1 << 16) + 10; pad++)
        {
            string text = new string(' ', pad) + A + " " + B;
            Assert.Equal(Expected(text), Scan(Encoding.UTF8.GetBytes(text)));
        }
    }

    [Fact]
    public void A_utf16_file_is_read_as_text()
    {
        string text = "{ \"take\": \"" + A + "\" }";
        Assert.Equal(Expected(text), Scan(Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray()));
        Assert.Equal(Expected(text), Scan(Encoding.BigEndianUnicode.GetPreamble().Concat(Encoding.BigEndianUnicode.GetBytes(text)).ToArray(), 3));
    }

    [Fact]
    public void A_big_file_with_many_ids_gives_them_all()
    {
        StringBuilder text = new();
        Random random = new(7);
        for (int i = 0; i < 5000; i++)
        {
            text.Append(new string('-', random.Next(0, 200)));
            text.Append("sha256:").Append(Convert.ToHexStringLower(BitConverter.GetBytes(random.NextInt64())).PadLeft(64, '0'));
        }

        string all = text.ToString();
        Assert.Equal(5000, Expected(all).Count);
        Assert.Equal(Expected(all), Scan(Encoding.UTF8.GetBytes(all)));
        Assert.Equal(Expected(all), Scan(Encoding.UTF8.GetBytes(all), 4093));
    }
}
