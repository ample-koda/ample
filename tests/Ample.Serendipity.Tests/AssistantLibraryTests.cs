using System.IO;
using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests;

/// <summary>The shared tools of the web's assistant in the Studio's own tool server.</summary>
public sealed class AssistantLibraryTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-assistant-library-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly AssistantTools tools;

    public AssistantLibraryTests()
    {
        string copy = Path.Combine(temp, "copy"), real = Path.Combine(temp, "real");
        Directory.CreateDirectory(copy);
        Directory.CreateDirectory(Path.Combine(real, "samples"));
        Directory.CreateDirectory(Path.Combine(real, ".ample"));
        File.WriteAllBytes(Path.Combine(real, "samples", "tone.wav"), Wav());
        File.WriteAllBytes(Path.Combine(real, ".ample", "hidden.wav"), Wav());
        File.WriteAllText(Path.Combine(real, "notes.txt"), "no audio");
        File.WriteAllText(Path.Combine(temp, "outside.wav"), "x");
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

    [Theory]
    [InlineData("ample_beats", "overview", "true")]
    [InlineData("ample_generate", "kind", "euclid")]
    [InlineData("ample_mix_hints", "instruments", "kick,bass")]
    [InlineData("ample_sample_sources", "text", "scratch")]
    [InlineData("ample_random_seed", "count", "3")]
    public void The_plain_tools_answer(string tool, string key, string value)
    {
        (string text, bool error) = Call(tool, (key, value));
        Assert.False(error, text);
        Assert.NotEmpty(text);
    }

    [Fact]
    public void The_assets_are_the_audio_of_the_real_project_without_its_private_folder()
    {
        (string text, bool error) = Call("ample_assets");
        Assert.False(error, text);
        Assert.Contains("samples/tone.wav", text, StringComparison.Ordinal);
        Assert.DoesNotContain("hidden", text, StringComparison.Ordinal);
        Assert.DoesNotContain("notes.txt", text, StringComparison.Ordinal);

        (string analysis, bool failed) = Call("ample_analyze_audio", ("source", "samples/tone.wav"));
        Assert.False(failed, analysis);
    }

    [Theory]
    [InlineData("../outside.wav")]
    [InlineData("samples/../../outside.wav")]
    [InlineData(".ample/hidden.wav")]
    [InlineData("notes.txt")]
    [InlineData("C:/Windows/Media/ding.wav")]
    public void Only_audio_inside_the_project_is_analysed(string source) => Assert.True(Call("ample_analyze_audio", ("source", source)).Error, source);

    // half a second of a 440 Hz tone, mono 16 bit
    private static byte[] Wav()
    {
        const int Rate = 44100, Frames = Rate / 2;
        using MemoryStream bytes = new();
        using BinaryWriter writer = new(bytes);
        writer.Write("RIFF"u8);
        writer.Write(36 + (Frames * 2));
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(Rate);
        writer.Write(Rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(Frames * 2);
        for (int i = 0; i < Frames; i++) writer.Write((short)(12000 * Math.Sin(2 * Math.PI * 440 * i / Rate)));
        writer.Flush();
        return bytes.ToArray();
    }
}
