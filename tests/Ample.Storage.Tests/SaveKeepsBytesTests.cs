using System.Text;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.BlackBox;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>A save through the command that the Studio and the web write with keeps the mark of a file and does not damage a file that is not UTF-8.</summary>
public sealed class SaveKeepsBytesTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-save-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    public static TheoryData<string> Writers => new() { "command", "cli" };

    private const string Mark = "mark", Plain = "plain", Latin = "latin1";

    private static byte[] Before(string kind) => kind switch
    {
        Mark => [.. Encoding.UTF8.GetPreamble(), .. "one\r\n"u8],
        Plain => "one\n"u8.ToArray(),
        _ => Encoding.Latin1.GetBytes("# caf\u00e9\n"),
    };

    [Theory]
    [MemberData(nameof(Writers))]
    public async Task Every_writer_keeps_the_mark_adds_none_and_refuses_a_file_that_is_not_utf8(string writer)
    {
        string path = Path.Combine(folder, "song.amplet");
        foreach (string kind in new[] { Mark, Plain, Latin })
        {
            File.WriteAllBytes(path, Before(kind));

            Exception? refused = await Record.ExceptionAsync(() => SaveAsync(writer, path, "two\r\n"));

            byte[] body = "two\r\n"u8.ToArray();
            if (kind == Latin)
            {
                Assert.Equal("AMP5257", Assert.IsType<AmpleException>(refused).DiagnosticCode);
                Assert.Equal(Before(kind), File.ReadAllBytes(path));
                continue;
            }

            Assert.Null(refused);
            Assert.Equal(kind == Mark ? [.. Encoding.UTF8.GetPreamble(), .. body] : body, File.ReadAllBytes(path));
        }

        File.Delete(path);
        await SaveAsync(writer, path, "\uFEFFnew");
        Assert.Equal("new"u8.ToArray(), File.ReadAllBytes(path));
    }

    [Theory]
    [InlineData(false, "\r\n")]
    [InlineData(false, "\n")]
    [InlineData(true, "\r\n")]
    [InlineData(true, "\n")]
    public void A_file_in_utf16_with_its_mark_keeps_both(bool big, string end)
    {
        Encoding utf16 = big ? Encoding.BigEndianUnicode : Encoding.Unicode;
        string path = Path.Combine(folder, "song.amplet");
        File.WriteAllBytes(path, [.. utf16.Preamble, .. utf16.GetBytes("one" + end)]);

        ProjectText.Write(path, File.ReadAllText(path) + "caf\u00e9" + end);

        Assert.Equal([.. utf16.Preamble, .. utf16.GetBytes("one" + end + "caf\u00e9" + end)], File.ReadAllBytes(path));
    }

    // the mark says UTF-16, but what follows is half a letter or half a pair: it is read with U+FFFD, so writing that back destroys it
    [Theory]
    [InlineData(false, new byte[] { (byte)'o', 0, (byte)'n', 0, 0x41 })]
    [InlineData(true, new byte[] { 0, (byte)'o', 0, (byte)'n', 0x41 })]
    [InlineData(false, new byte[] { 0x00, 0xD8, (byte)'a', 0 })]
    [InlineData(true, new byte[] { 0xD8, 0x00, 0, (byte)'a' })]
    public void A_file_with_the_mark_of_utf16_that_is_not_utf16_is_left(bool big, byte[] rest)
    {
        string path = Path.Combine(folder, "song.amplet");
        byte[] before = [.. (big ? Encoding.BigEndianUnicode : Encoding.Unicode).Preamble, .. rest];
        File.WriteAllBytes(path, before);

        AmpleException refused = Assert.Throws<AmpleException>(() => ProjectText.Write(path, File.ReadAllText(path)));

        Assert.Equal("AMP5257", refused.DiagnosticCode);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    // what a switch of branch does to a file that is not UTF-8 and differs: the history writes through the same command
    [Fact]
    public async Task A_switch_that_would_write_over_a_file_that_is_not_utf8_leaves_it()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"), ("notes.txt", "garage"));
        await r.History.CheckpointAsync("start");
        await r.History.ForkAsync("sketch");
        await r.History.GoAsync("sketch");
        r.Write("notes.txt", "sketch");
        r.Write("song.amplet", "two");
        await r.History.CheckpointAsync("theirs");
        await r.History.GoAsync("garage");
        await r.History.GoAsync("sketch");
        string notes = Path.Combine(r.Root, "notes.txt");
        File.WriteAllBytes(notes, Before(Latin));

        Exception? stopped = await Record.ExceptionAsync(async () => await r.History.GoAsync("garage"));

        Assert.NotNull(stopped);
        Assert.Equal(Before(Latin), File.ReadAllBytes(notes));
        Assert.Equal("two", File.ReadAllText(Path.Combine(r.Root, "song.amplet")));
    }

    private static Task SaveAsync(string writer, string path, string text) => writer == "cli"
        ? Task.Run(() => ProjectText.Write(path, text))
        : new WriteFileCommand(Path.GetFileName(path), text).ExecuteAsync(
            new CommandContext(new PhysicalFileSystem(), Path.GetDirectoryName(path)!, new FakeClock(DateTimeOffset.UnixEpoch)), default).AsTask();
}
