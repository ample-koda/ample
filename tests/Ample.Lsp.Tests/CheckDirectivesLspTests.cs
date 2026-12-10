using System.Text.Json.Nodes;

namespace Ample.Lsp.Tests;

/// <summary>The editor shows what <c>ample check</c> shows: a warning a directive switches off is not published, and strict (song or project) publishes the rest as errors.</summary>
public sealed class CheckDirectivesLspTests
{
    private const string Song = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\nlint { L001 off L002 off }\n"
        + "volume a {\n  #ample-check: disable-next-line AMP2021\n  gain 54 dB\n}\nvolume b {\n  gain 54 dB\n}\n";

    private static async Task<JsonNode[]> GainsAsync(string text, bool projectStrict = false)
    {
        await using LspClient client = await LspClient.StartAsync(projectStrict: () => projectStrict);
        JsonArray found = await client.DiagnosticsAfterOpenAsync("file:///directives.amplet", text);
        return [.. found.Where(d => (string?)d!["code"] == "AMP2021").Select(d => d!)];
    }

    [Fact]
    public async Task A_warning_a_directive_switches_off_is_not_published()
    {
        JsonNode left = Assert.Single(await GainsAsync(Song));
        Assert.Equal(7, (int)left["range"]!["start"]!["line"]!);   // 0-based: the gain of b
        Assert.Equal(2, (int)left["severity"]!);
    }

    [Fact]
    public async Task Strict_of_the_project_publishes_a_warning_as_an_error()
    {
        Assert.Equal(1, (int)Assert.Single(await GainsAsync(Song, projectStrict: true))["severity"]!);
    }

    [Fact]
    public async Task Strict_off_of_the_song_goes_before_the_project_in_the_editor()
    {
        string text = Song.Replace("tempo 100", "strict off  tempo 100", StringComparison.Ordinal);
        Assert.Equal(2, (int)Assert.Single(await GainsAsync(text, projectStrict: true))["severity"]!);
    }
}
