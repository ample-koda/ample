using System.Text;

namespace Ample.Core.Tests;

/// <summary>A file of the project comes back from the history with the bytes it had: the mark, the line ends and an encoding that is not UTF-8.</summary>
public sealed class HistoryBytesTests
{
    private const string NotBuilt = "Design tests: the history does not keep bytes yet (the bytes part of the pull request that names this file)";

    public static TheoryData<string> Kinds => new() { "utf8-mark-crlf", "utf16", "latin1" };

    private static byte[] Bytes(string kind, string word) => kind switch
    {
        "utf8-mark-crlf" => [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(word + "\r\n")],
        "utf16" => [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(word + "\r\n")],
        _ => Encoding.Latin1.GetBytes("caf\u00e9 " + word + "\r\n"),
    };

    [Theory(Skip = NotBuilt)]
    [MemberData(nameof(Kinds))]
    public async Task A_switch_there_and_back_gives_the_same_bytes_and_leaves_an_equal_file_alone(string kind)
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"), ("same.txt", "x"), ("notes.txt", "x"));
        Write(r, "same.txt", Bytes(kind, "same"));
        Write(r, "notes.txt", Bytes(kind, "of garage"));
        await r.History.CheckpointAsync("bytes");
        await r.History.ForkAsync("sketch");
        await r.History.GoAsync("sketch");
        r.Write("notes.txt", "of sketch");
        await r.History.CheckpointAsync("theirs");
        DateTime old = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Full(r, "same.txt"), old);

        await r.History.GoAsync("garage");

        Assert.Equal(Bytes(kind, "of garage"), File.ReadAllBytes(Full(r, "notes.txt")));
        Assert.Equal(Bytes(kind, "same"), File.ReadAllBytes(Full(r, "same.txt")));
        Assert.Equal(old, File.GetLastWriteTimeUtc(Full(r, "same.txt")));
    }

    [Theory(Skip = NotBuilt)]
    [MemberData(nameof(Kinds))]
    public async Task A_restored_checkpoint_has_its_bytes(string kind)
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"), ("notes.txt", "x"));
        Write(r, "notes.txt", Bytes(kind, "first"));
        string first = (await r.History.CheckpointAsync("first"))!.NodeId;
        r.Write("notes.txt", "second");
        await r.History.CheckpointAsync("second");

        await r.History.RestoreRevisionAsync(first);

        Assert.Equal(Bytes(kind, "first"), File.ReadAllBytes(Full(r, "notes.txt")));
    }

    [Fact(Skip = NotBuilt)]
    public async Task A_change_of_a_letter_in_a_file_that_is_not_utf8_is_a_change()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"), ("notes.txt", "x"));
        Write(r, "notes.txt", [0x63, 0xE9]);
        await r.History.CheckpointAsync("e acute");

        Write(r, "notes.txt", [0x63, 0xE8]);

        Assert.True(await r.History.IsDirtyAsync());
    }

    private static string Full(HistoryRig r, string path) => Path.Combine(r.Root, path);

    private static void Write(HistoryRig r, string path, byte[] bytes) => File.WriteAllBytes(Full(r, path), bytes);
}
