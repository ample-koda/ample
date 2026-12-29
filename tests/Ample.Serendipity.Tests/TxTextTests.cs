using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests;

/// <summary>M3: the export and import windows say in words what the shared .ampletx code returns.</summary>
public sealed class TxTextTests
{
    [Fact]
    public void An_export_preview_names_its_files_size_and_derived_parts()
    {
        JsonObject impact = JsonNode.Parse("""
            {"mode":"derived","song":"song.amplet","approximateBytes":2048,"build":{"blocksInFinalResult":3,"blocksInSong":5},
             "master":{"included":true},"assets":[{"path":"audio/a.wav","kind":"audio","size":1024}],
             "leftOut":{"files":2,"bytes":10},"derived":{"editableBlocks":["mix"],"droppedBlocks":["synth"]},"warnings":["careful"]}
            """)!.AsObject();
        string text = string.Join("\n", TxText.Impact(impact));
        Assert.Contains("A Derived package of song.amplet: 1 file(s), about 2 KB", text, StringComparison.Ordinal);
        Assert.Contains("audio/a.wav", text, StringComparison.Ordinal);
        Assert.Contains("Editable after import: mix", text, StringComparison.Ordinal);
        Assert.Contains("Baked into audio (not in the package as blocks): synth", text, StringComparison.Ordinal);
        Assert.Contains("2 file(s) of sample sets", text, StringComparison.Ordinal);
        Assert.Contains("Warning: careful", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_derived_part_with_the_sound_of_plugins_is_called_frozen()
    {
        JsonObject impact = JsonNode.Parse("""
            {"mode":"derived","song":"song.amplet","derived":{"paths":[{"output":"t.audio","frozen":true},{"output":"kick.audio","frozen":false}]}}
            """)!.AsObject();
        string line = Assert.Single(TxText.Impact(impact), l => l.StartsWith("Frozen", StringComparison.Ordinal));
        Assert.EndsWith(": t.audio", line, StringComparison.Ordinal);
    }

    [Fact]
    public void An_import_plan_lists_differences_files_and_which_modes_it_allows()
    {
        JsonObject plan = JsonNode.Parse("""
            {"package":"p.ampletx","kind":"full","target":"C:/x","song":{"to":"song 2.amplet"},
             "summary":{"same":1,"relink":0,"extract":1,"extractBytes":5},
             "differences":[{"severity":"error","message":"The plugin z is not installed.","impact":"Blocks fail."}],
             "conversions":[{"description":"a becomes b in the song"}],
             "assets":[{"path":"audio/a.wav","action":"extract","destination":"audio/a.wav","note":""}],
             "compatible":false,"options":{"anyway":false,"convert":false,"newProject":true}}
            """)!.AsObject();
        string text = string.Join("\n", TxText.Plan(plan));
        Assert.Contains("the song becomes song 2.amplet", text, StringComparison.Ordinal);
        Assert.Contains("Error: The plugin z is not installed.", text, StringComparison.Ordinal);
        Assert.Contains("With convert: a becomes b", text, StringComparison.Ordinal);
        Assert.Contains("audio/a.wav: extract -> audio/a.wav", text, StringComparison.Ordinal);
        Assert.Contains("cannot be imported here", text, StringComparison.Ordinal);
        Assert.Equal((false, false, true), TxText.Options(plan));
    }

    [Fact]
    public void An_import_plan_asks_where_the_samples_go_and_shows_the_lines_that_change()
    {
        JsonObject plan = JsonNode.Parse("""
            {"package":"p.ampletx","kind":"full","target":"C:/x","song":{"to":"s.amplet"},"summary":{"same":0,"relink":0,"extract":2,"extractBytes":2048},
             "samples":{"count":2,"bytes":2048,"reused":0,"folder":null,"suggested":"samples/p"},
             "changes":[{"file":"s.amplet","to":"s.amplet","count":3,"lines":[{"line":7,"before":"file a.wav","after":"file samples/p/a.wav"}]}],"options":{}}
            """)!.AsObject();
        (string question, string suggested) = TxText.Samples(plan)!.Value;
        Assert.StartsWith("The package has 2 samples (2 KB).", question, StringComparison.Ordinal);
        Assert.Equal("samples/p", suggested);
        IReadOnlyList<string> lines = TxText.Plan(plan);
        int at = lines.ToList().IndexOf("What changes in s.amplet (3 line(s)):");
        Assert.Equal(["  line 7  - file a.wav", "  line 7  + file samples/p/a.wav", "  and 2 more"], lines.Skip(at + 1).Take(3));
        plan["samples"]!["count"] = 0;
        Assert.Null(TxText.Samples(plan));
    }

    [Fact]
    public void An_import_result_names_the_song_and_the_reference_changes()
    {
        JsonObject result = JsonNode.Parse("""
            {"project":"C:/x","song":"s.amplet","writtenCount":2,"identicalAlreadyThere":1,"referenceChanges":[{"from":"a","to":"b"}],"record":".ample/imports/r.json"}
            """)!.AsObject();
        string text = string.Join("\n", TxText.Imported(result));
        Assert.Contains("the song is s.amplet, 2 file(s) written, 1 already there", text, StringComparison.Ordinal);
        Assert.Contains("a became b", text, StringComparison.Ordinal);
    }
}
