using System.IO;
using System.Text.Json.Nodes;
using Ample.Audio.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The memory and file tools of the assistant.</summary>
public sealed class AssistantFileToolTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-assistant-files-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string copy;
    private readonly string real;
    private readonly AssistantTools tools;

    public AssistantFileToolTests()
    {
        copy = Path.Combine(temp, "copy");
        real = Path.Combine(temp, "real");
        Directory.CreateDirectory(copy);
        Directory.CreateDirectory(real);
        File.WriteAllText(Path.Combine(copy, "a.amplet"), "a");
        File.WriteAllText(Path.Combine(temp, "outside.txt"), "x");
        tools = new AssistantTools(copy, StudioSession.FindAmpleRoot(), real);
    }

    public void Dispose()
    {
        try { Directory.Delete(temp, recursive: true); }
        catch (IOException) { /* left for the next clean-up */ }
    }

    private (string Text, bool Error) Call(string tool, params (string Key, string Value)[] arguments)
    {
        JsonObject given = [];
        foreach ((string key, string value) in arguments) given[key] = value;
        JsonObject request = new() { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = given } };
        JsonNode result = JsonNode.Parse(tools.HandleLine(request.ToJsonString())!)!["result"]!;
        return ((string)result["content"]![0]!["text"]!, (bool)result["isError"]!);
    }

    [Fact]
    public void A_note_is_kept_in_the_real_project()
    {
        Assert.False(Call("ample_memory_write", ("scope", "project"), ("text", "warm voices")).Error);
        Assert.Contains("warm voices", Call("ample_memory_read", ("scope", "project")).Text, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(real, ".ample", "ai", "memory", "project.md")));
        Assert.False(Directory.Exists(Path.Combine(copy, ".ample")));
    }

    [Fact]
    public void A_notes_folder_that_is_a_link_is_refused()
    {
        string away = Path.Combine(temp, "away");
        Directory.CreateDirectory(away);
        Directory.CreateDirectory(Path.Combine(real, ".ample"));
        Assert.True(Junction.TryCreate(Path.Combine(real, ".ample", "ai"), away), "junction");
        Assert.True(Call("ample_memory_write", ("scope", "project"), ("text", "x")).Error);
        Assert.Empty(Directory.EnumerateFileSystemEntries(away));
        Directory.Delete(Path.Combine(real, ".ample", "ai"));
    }

    [Fact]
    public void Files_are_copied_and_moved_inside_the_copy_only()
    {
        Assert.False(Call("ample_copy_file", ("source", "a.amplet"), ("destination", "b/c.amplet")).Error);
        Assert.False(Call("ample_move_file", ("source", "a.amplet"), ("destination", "d.amplet")).Error);
        Assert.False(File.Exists(Path.Combine(copy, "a.amplet")));
        foreach (string bad in (string[])["../outside.txt", ".ample/x", "CLAUDE.md", ".claude/settings.json", Path.Combine(temp, "e.txt")])
        {
            Assert.True(Call("ample_copy_file", ("source", "d.amplet"), ("destination", bad)).Error, bad);
        }

        Assert.True(Call("ample_copy_file", ("source", "d.amplet"), ("destination", "b/c.amplet")).Error);   // never over a file
        Assert.True(Call("ample_import_score", ("source", "../outside.txt"), ("destination", "s.txt")).Error);
    }

    [Fact]
    public void One_block_can_be_built_by_itself()
    {
        File.WriteAllText(
            Path.Combine(copy, "beat.amplet"),
            "composition \"b\" { ample 1  tempo 120  master-seed 1 }\n\ndrums d at 1 for 1 {\n  bars 1\n  pattern kick:x...x...x...x...\n}\n\nmixer mix {\n  from d.audio -> audio1\n}\n");
        (string text, bool error) = Call("ample_build", ("path", "beat.amplet"), ("block", "d"));
        Assert.False(error, text);
        Assert.Contains("d: ", text, StringComparison.Ordinal);
        Assert.Contains("LUFS", text, StringComparison.Ordinal);
        Assert.Contains("Analysis: {", text, StringComparison.Ordinal);

        (string heard, bool failed) = Call("ample_present", ("path", "beat.amplet"), ("block", "d"), ("label", "kick only"));
        Assert.False(failed, heard);
        AssistantClip clip = Assert.Single(AssistantClips.Read(temp));
        Assert.Equal("kick only", clip.Label);
        Assert.True(new FileInfo(clip.File).Length > 1000);
    }

    [Fact]
    public void Notes_are_resolved_and_compared()
    {
        File.WriteAllText(Path.Combine(copy, "n.amplet"), "composition \"n\" { ample 1  tempo 120  master-seed 1 }\n\nmidi-clip m at 1 for 1 {\n  melody c4:1 d4:1 e4:1 f4:1\n}\n");
        (string text, bool error) = Call("ample_resolve_notes", ("path", "n.amplet"), ("expression", "1:0:1:60:96 1:1:1:62:96"), ("compare_expression", "1:0:1:60:96 1:1:1:62:96"));
        Assert.False(error, text);
        Assert.Contains("\"same\":true", text, StringComparison.Ordinal);
        Assert.True(Call("ample_find_patterns", ("path", "n.amplet"), ("block", "nothing")).Error);
    }

    [Fact]
    public void What_the_person_changed_since_the_copy_is_named()
    {
        File.WriteAllText(Path.Combine(real, "song.amplet"), "one");
        AssistantWorkspace workspace = AssistantWorkspace.Create(real, Path.Combine(temp, "task"));
        AssistantTools mine = new(workspace.CopyRoot, StudioSession.FindAmpleRoot(), real);
        string Ask() => mine.HandleLine("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"ample_changes_since\",\"arguments\":{}}}")!;
        Assert.Contains("No file", Ask(), StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(real, "song.amplet"), "two");
        Assert.Contains("changed: song.amplet", Ask(), StringComparison.Ordinal);
        Assert.True(Call("ample_hum", ("source", "../outside.wav")).Error);
    }
}
