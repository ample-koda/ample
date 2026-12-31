using System.IO;
using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests;

/// <summary>The reading tools, the batch, the remarks, taking a sound back and writing outside the project.</summary>
public sealed class AssistantRestToolTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-assistant-rest-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string copy;
    private readonly string outside;
    private readonly AssistantSettings settings = new();
    private readonly AssistantTools tools;
    private bool answer;

    public AssistantRestToolTests()
    {
        copy = Path.Combine(temp, "task", "project");
        // under the profile: an ordinary folder that can be given (the profile itself and AppData can never be)
        outside = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "ample-test-outside-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(copy);
        File.WriteAllText(Path.Combine(copy, "s.amplet"), "composition \"s\" { ample 1  tempo 100  master-seed 1 }\n\ndrums d at 1 for 1 {\n  bars 1\n}\n\nmixer m {\n  from d.audio -> audio1\n}\n");
        tools = new AssistantTools(copy, StudioSession.FindAmpleRoot(), copy) { Permissions = () => settings, ConfirmWrite = _ => answer };
    }

    public void Dispose()
    {
        foreach (string folder in (string[])[temp, outside])
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
            catch (IOException) { /* left for the next clean-up */ }
        }
    }

    private (string Text, bool Error) Call(string tool, JsonObject? arguments = null)
    {
        JsonObject request = new() { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = arguments ?? [] } };
        JsonNode result = JsonNode.Parse(tools.HandleLine(request.ToJsonString())!)!["result"]!;
        return ((string)result["content"]![0]!["text"]!, (bool)result["isError"]!);
    }

    [Fact]
    public void The_project_a_song_a_block_and_a_file_can_be_read_also_in_one_batch()
    {
        Assert.Contains("s.amplet", Call("ample_project").Text, StringComparison.Ordinal);
        Assert.Contains("--- text ---", Call("ample_song", new() { ["path"] = "s.amplet" }).Text, StringComparison.Ordinal);
        string block = Call("ample_block", new() { ["path"] = "s.amplet", ["name"] = "d" }).Text;
        Assert.Contains("drums d", block, StringComparison.Ordinal);
        Assert.DoesNotContain("mixer m {", block, StringComparison.Ordinal);
        Assert.True(Call("ample_file", new() { ["path"] = "../x.txt" }).Error);

        JsonArray calls =
        [
            new JsonObject { ["tool"] = "ample_file", ["arguments"] = new JsonObject { ["path"] = "s.amplet" } },
            new JsonObject { ["tool"] = "ample_write_outside" },
            new JsonObject { ["tool"] = "ample_batch" },
        ];
        string batch = Call("ample_batch", new() { ["calls"] = calls }).Text;
        Assert.Contains("master-seed", batch, StringComparison.Ordinal);
        Assert.Equal(2, batch.Split("Only read-only").Length - 1);
    }

    // Pins: braces were counted by hand from the line above the block, so a brace in a text moved its end and a block right above it left only the header
    [Theory]
    [InlineData("speech v {\n  text \"x {\"\n  rate 2\n}")]
    [InlineData("speech v {\n  text \"x }\"\n  rate 2\n}")]
    [InlineData("speech v {\n  # } not the end\n  rate 2\n}")]
    [InlineData("speech v { rate 2 }")]
    public void A_block_is_read_whole_and_alone(string block)
    {
        const string head = "composition \"b\" { ample 4  tempo 100  master-seed 1 }\n\n";
        foreach (string ends in new[] { "\n", "\r\n" })
        {
            string song = head + "drums d {\n  bars 1\n}\n" + block + "\nvolume w {\n  gain 1 dB\n}\n";
            File.WriteAllText(Path.Combine(copy, "b.amplet"), song.Replace("\n", ends, StringComparison.Ordinal));
            (string text, bool error) = Call("ample_block", new() { ["path"] = "b.amplet", ["name"] = "v" });
            Assert.False(error, text);
            Assert.StartsWith(block + "\n\n", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Remarks_land_in_the_copy_and_a_sound_can_be_taken_back()
    {
        Assert.False(Call("ample_findings", new() { ["text"] = "a remark" }).Error);
        Assert.Single(Directory.EnumerateFiles(Path.Combine(copy, "notes", "ai-findings")));
        int number = AssistantClips.Add(Path.Combine(temp, "task"), "one", new byte[100]);
        Assert.False(Call("ample_obsolete_sample", new() { ["number"] = number.ToString(System.Globalization.CultureInfo.InvariantCulture) }).Error);
        Assert.Empty(AssistantClips.Read(Path.Combine(temp, "task")));
        Assert.Equal(2, AssistantClips.Add(Path.Combine(temp, "task"), "two", new byte[100]));
    }

    [Fact]
    public void Writing_outside_needs_the_person_and_never_overwrites()
    {
        JsonObject To(string file) => new() { ["path"] = Path.Combine(outside, file), ["text"] = "x" };
        Assert.Contains("Not allowed", Call("ample_write_outside", To("a.txt")).Text, StringComparison.Ordinal);
        answer = true;
        Assert.False(Call("ample_write_outside", To("a.txt")).Error);
        Assert.True(Call("ample_write_outside", To("a.txt")).Error);
        Assert.True(Call("ample_write_outside", To("run.bat")).Error);
        Assert.True(Call("ample_write_outside", To("CLAUDE.md")).Error);
        // a settings folder (AppData) is never given; named directly, as TEMP may point elsewhere (another drive)
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string appData = Path.Combine(local, "ample-test-outside-" + Guid.NewGuid().ToString("N")[..8], "b.txt");
        Assert.True(Call("ample_write_outside", new() { ["path"] = appData, ["text"] = "x" }).Error);
        Assert.False(File.Exists(appData));

        settings.Risk = KodaRisk.Unsafe;
        Assert.Contains("Not allowed", Call("ample_write_outside", To("b.txt")).Text, StringComparison.Ordinal);
        settings.Grants = [new() { Project = copy, Folder = outside }];
        answer = false;
        Assert.Contains("Created", Call("ample_write_outside", To("c.txt")).Text, StringComparison.Ordinal);   // allowed before: no question, also in live mode
        settings.WriteOutside = AssistantSettings.OutsideNever;
        Assert.Contains("never", Call("ample_write_outside", To("d.txt")).Text, StringComparison.Ordinal);
    }
}
