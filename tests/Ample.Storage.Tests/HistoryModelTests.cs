using System.Text.Json;
using Ample.Serendipity;
using Ample.Storage.History;
using Ample.Testing;

namespace Ample.Storage.Tests;

/// <summary>The native side of the shared vectors of the history views (spec-tests/history-model); the web side is web/lib/test/history-model.test.mjs.</summary>
public sealed class HistoryModelTests
{
    /// <summary>Gets the names of the histories in the vectors.</summary>
    public static TheoryData<string> Histories
    {
        get
        {
            TheoryData<string> names = [];
            foreach (JsonElement c in Read("histories.json").EnumerateArray()) names.Add(c.GetProperty("name").GetString()!);
            return names;
        }
    }

    [Theory]
    [MemberData(nameof(Histories))]
    public void The_model_gives_the_answers_of_the_web(string name)
    {
        JsonElement c = Read("histories.json").EnumerateArray().Single(x => x.GetProperty("name").GetString() == name);
        JsonElement want = c.GetProperty("expect");
        HistoryModel m = new(HistoryOf(c.GetProperty("history")));
        void Same(string key, object? got) => Assert.Equal(Canonical(want.GetProperty(key)), Canonical(JsonSerializer.SerializeToElement(got)));
        Dictionary<string, object?> Each(Func<string, object?> rule) => m.Lines.ToDictionary(l => l.Name, l => rule(l.Name));

        Same("lines", m.Lines.Select(l => l.Name));
        Same("here", m.HereId);
        Same("studio", m.StudioId);
        Same("lineOf", m.History.Nodes.ToDictionary(n => n.NodeId, n => m.LineOf(n.NodeId)));
        Same("tagsAt", m.History.Tags.Select(t => t.NodeId).Distinct().ToDictionary(id => id, id => m.TagsAt(id)));
        Same("recent", m.VisibleNodes(advanced: false).Select(n => n.NodeId));
        Same("advanced", m.VisibleNodes(advanced: true).Select(n => n.NodeId));
        Same("parent", Each(m.Parent));
        Same("chain", Each(m.Chain));
        Same("children", Each(l => m.Children(l, withArchived: false)));
        Same("childrenWithDropped", Each(l => m.Children(l, withArchived: true)));
        Same("comparable", m.ComparableNodes().Select(n => n.NodeId));
        foreach (JsonElement asked in want.GetProperty("compareRefs").EnumerateArray())
        {
            IReadOnlyList<CompareRef> refs = m.CompareRefs(asked.GetProperty("a").GetString(), asked.GetProperty("b").GetString());
            Assert.Equal(Canonical(asked.GetProperty("refs")), Canonical(JsonSerializer.SerializeToElement(refs.Select(r => new[] { r.Reference, r.Label }))));
        }

        foreach (JsonElement go in want.GetProperty("go").EnumerateArray())
        {
            HistoryGo got = m.GoTargets(go.GetProperty("node").GetString()!);
            Assert.Equal(go.GetProperty("kind").GetString(), got.Kind.ToString().ToLowerInvariant());
            string[] names = go.TryGetProperty("name", out JsonElement one) ? [one.GetString()!]
                : go.TryGetProperty("names", out JsonElement many) ? [.. many.EnumerateArray().Select(x => x.GetString()!)] : [];
            Assert.Equal(names, got.Names);
        }
    }

    [Fact]
    public void The_short_id_the_time_and_the_songs_of_a_revision_are_the_webs()
    {
        JsonElement texts = Read("texts.json");
        foreach (JsonElement x in texts.GetProperty("shortId").EnumerateArray())
            Assert.Equal(x.GetProperty("text").GetString(), HistoryModel.ShortId(x.GetProperty("id").GetString()));
        foreach (JsonElement x in texts.GetProperty("time").EnumerateArray())
        {
            TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(x.TryGetProperty("zone", out JsonElement named) ? named.GetString()! : "UTC");
            Assert.Equal(x.GetProperty("text").GetString(), HistoryModel.TimeText(x.GetProperty("at").GetString(), zone));
        }

        foreach (JsonElement x in texts.GetProperty("peekSongs").EnumerateArray())
            Assert.Equal(Strings(x.GetProperty("songs")), HistoryModel.PeekSongs(Strings(x.GetProperty("paths")), x.GetProperty("current").GetString()));
        Assert.Empty(HistoryModel.PeekSongs(null, "x.amplet"));
    }

    [Fact]
    public void The_lines_that_differ_are_those_of_the_web()
    {
        int compared = 0;
        foreach (JsonElement x in Read("diff-counts.json").EnumerateArray())
        {
            string before = x.GetProperty("before").GetString()!, after = x.GetProperty("after").GetString()!;
            // the web takes a line with another end for another line; here only what the line says counts (DiffTableTests)
            if (new[] { before, after }.Any(t => t.Contains('\r', StringComparison.Ordinal) || (t.Length > 0 && !t.EndsWith('\n')))) continue;
            DiffCount count = DiffTable.CountOf(before, after);
            Assert.Equal((before, after, x.GetProperty("added").GetInt32(), x.GetProperty("removed").GetInt32()), (before, after, count.Changed + count.Added, count.Changed + count.Removed));
            compared++;
        }

        Assert.Equal(6, compared);
    }

    [Fact]
    public void Now_is_the_open_text_before_the_file_on_the_disk()
    {
        Dictionary<string, string> disk = new() { ["song.amplet"] = "a\r\n", ["notes.txt"] = "n\n", ["same.txt"] = "s\r\n" };
        Dictionary<string, string> open = new() { ["song.amplet"] = "b\r\n", ["same.txt"] = "s\n", ["gone.txt"] = "g\n", ["never.txt"] = "x\n" };
        IReadOnlyDictionary<string, string> now = CompareModel.NowOf(disk, open, path => path == "gone.txt");
        Assert.Equal(["gone.txt=g\n", "notes.txt=n\n", "same.txt=s\r\n", "song.amplet=b\r\n"], now.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => $"{f.Key}={f.Value}"));
        Dictionary<string, string> then = new() { ["song.amplet"] = "b\r\n", ["notes.txt"] = "old\n", ["old.txt"] = "o\n" };
        Assert.Equal(
            ["gone.txt added", "notes.txt changed", "old.txt removed", "same.txt added"], CompareModel.Differences(then, now).Select(c => $"{c.Path} {c.Change}"));
    }

    [Fact]
    public void A_comparison_lists_its_files_with_counts_and_says_when_one_is_binary()
    {
        FileChange[] changes = [new("song.amplet", "changed"), new("new.txt", "added"), new("old.txt", "removed"), new("odd.txt", "changed")];
        Dictionary<string, string> before = new() { ["song.amplet"] = "a\nb\n", ["old.txt"] = "x\ny\n", ["odd.txt"] = "a" };
        Dictionary<string, string> after = new() { ["song.amplet"] = "a\nc\nd\n", ["new.txt"] = "one\n", ["odd.txt"] = "a\0b" };
        IReadOnlyList<ComparedFile> files = CompareModel.Files(changes, before, after);
        Assert.Equal(["song.amplet 1 line changed, 1 added", "new.txt added, 1 line", "old.txt removed, 2 lines", "odd.txt changed, binary file"], files.Select(f => $"{f.Path} {f.What}"));
        Assert.Equal((string.Empty, "one\n"), (files[1].Before, files[1].After));
        Assert.True(files[3].Binary);
    }

    private static JsonElement Read(string name) =>
        JsonDocument.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot.Folder, "spec-tests", "history-model", name))).RootElement;

    private static string[] Strings(JsonElement list) => [.. list.EnumerateArray().Select(x => x.GetString()!)];

    private static OutlineHistory HistoryOf(JsonElement h) => new(
        h.GetProperty("current").GetString()!,
        [.. h.GetProperty("lines").EnumerateArray().Select(l => new OutlineLine(l.GetProperty("name").GetString()!, l.GetProperty("head").GetString()!, l.GetProperty("archived").GetBoolean()))],
        [.. h.GetProperty("tags").EnumerateArray().Select(t => new OutlineTag(t.GetProperty("name").GetString()!, t.GetProperty("nodeId").GetString()!, t.GetProperty("reason").GetString()!))],
        [.. h.GetProperty("nodes").EnumerateArray().Select(n => new OutlineNode(
            n.GetProperty("nodeId").GetString()!, n.GetProperty("parentId").GetString(), n.GetProperty("message").GetString()!,
            n.GetProperty("at").GetString()!, n.GetProperty("kind").GetString()!))]);

    // the same text for the same value: the keys of an object in order, lists as they are
    private static string Canonical(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", e.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => p.Name + ":" + Canonical(p.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", e.EnumerateArray().Select(Canonical)) + "]",
        JsonValueKind.String => e.GetString()!,
        _ => e.GetRawText(),
    };
}
