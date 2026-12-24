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
