using System.Diagnostics;
using System.Text.Json.Nodes;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>What a plugin prints reaches nobody (Dexed and OB-Xf do at their start): the scan reads as a list, and a plugin that plays gives its own answers only.</summary>
public sealed class PluginThatPrintsTests
{
    [WindowsTheory("the plugin program runs on Windows")]
    [InlineData("clap")]
    [InlineData("vst3")]
    public async Task The_scan_of_a_plugin_that_prints_is_its_list_and_nothing_else(string format)
    {
        ProcessStartInfo info = new("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string word in Words("--scan", "test." + format)) info.ArgumentList.Add(word);
        using Process process = Process.Start(info)!;
        Task<string> errors = process.StandardError.ReadToEndAsync();
        string output = await process.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(60));
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
        Assert.StartsWith("[{", output, StringComparison.Ordinal);
        Assert.Equal(format, (string?)Assert.Single(JsonNode.Parse(output)!.AsArray())!["format"]);
        Assert.Equal((0, string.Empty), (process.ExitCode, await errors));
    }

    [WindowsTheory("the plugin program runs on Windows")]
    [InlineData("clap")]
    [InlineData("vst3")]
    public async Task A_plugin_that_prints_all_the_time_plays_and_its_text_is_no_answer(string format)
    {
        InstalledPlugin plugin = new(
            "x.y", "XY", "1.0.0", string.Empty, AppContext.BaseDirectory, "dotnet", [], new Dictionary<string, IReadOnlyDictionary<string, double>>(), null)
        {
            Arguments = Words("--run", format, "test." + format),
            Kind = "instrument",
        };
        using IDisposable open = PluginApprovals.AllowAllHere();
        PluginSetup setup = new(44100, 512, 120, 0, new Dictionary<string, double>(), null);
        using PluginProcess running = await PluginProcess.StartAsync(plugin, setup, TimeSpan.FromSeconds(30), CancellationToken.None);
        Assert.NotEqual(StandInProgram.FalseLatency, running.Latency);
        for (int i = 0; i < 20; i++)
        {
            float[] sound = await running.ProcessAsync(512, i == 0 ? [PluginRender.NoteEvent(0, true, 60, 100)] : [], null, null, CancellationToken.None);
            Assert.Equal((1024, 0.5f), (sound.Length, sound[^2]));
        }

        await running.ResetAsync(CancellationToken.None);
        Assert.All(await running.ProcessAsync(512, [], null, null, CancellationToken.None), v => Assert.Equal(0, v));
        Assert.NotEqual(StandInProgram.FalseLatency, running.Latency);
    }

    private static string[] Words(params string[] words) => [typeof(StandInProgram).Assembly.Location, StandInProgram.Word, .. words];
}
