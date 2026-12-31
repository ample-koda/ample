using System.Globalization;
using System.Text.Json;
using Ample.Engine.Tracker;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Core.Tests;

/// <summary>
/// The lists of a tracker block that stands on one line, after a command (<see cref="TrackerBlockFollow.Patches"/>): the shared table
/// spec-tests/tracker-block/follow-one-line.json, which web/lib/test/tracker-block-follow-one-line.test.mjs holds the web to as well.
/// </summary>
public sealed class TrackerBlockFollowOneLineTests
{
    private static List<JsonElement> Cases()
    {
        using JsonDocument read = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "tracker-block", "follow-one-line.json")));
        return [.. read.RootElement.GetProperty("cases").EnumerateArray().Select(c => c.Clone())];
    }

    public static TheoryData<string> Names() => [.. Cases().Select(c => c.GetProperty("name").GetString()!)];

    [Theory]
    [MemberData(nameof(Names))]
    public void A_tracker_block_on_one_line_follows(string name)
    {
        JsonElement c = Cases().Single(x => x.GetProperty("name").GetString() == name);
        string before = c.GetProperty("before").GetString()!, after = c.GetProperty("after").GetString()!;
        string text = before + c.GetProperty("block").GetString() + after;
        TrackerNewNumbers numbers = new(ByTable(c, "channel"), n => n, ByTable(c, "plugin"), n => n)
        {
            ChannelName = Unknown,
            InstrumentName = Unknown,
            SequenceName = Unknown,
            Moves = true,
        };

        IReadOnlyList<TextPatch> patches = TrackerBlockFollow.Patches(text, before.Count(ch => ch == '\n'), numbers);

        Assert.NotEmpty(patches);
        for (int i = 1; i < patches.Count; i++) Assert.True(patches[i].Start >= patches[i - 1].Start + patches[i - 1].Length, "the changes are sorted and apart");
        // the whole text: what stands before and behind the block is as it was, character for character
        Assert.Equal(before + c.GetProperty("want").GetString() + after, TrackerEdit.Patched(text, patches));
    }

    // the new number of an old one: null for one that is gone, itself when the table does not name it
    private static Func<int, int?> ByTable(JsonElement c, string kind) => n =>
        c.TryGetProperty(kind, out JsonElement table) && table.TryGetProperty(n.ToString(CultureInfo.InvariantCulture), out JsonElement to)
            ? to.ValueKind == JsonValueKind.Null ? null : to.GetInt32()
            : n;

    private static bool Unknown(string name, out string? written)
    {
        written = null;
        return false;
    }
}
