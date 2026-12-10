using System.Net;
using Ample.Audio.Instruments;
using Ample.Audio.IO;
using Ample.Core.Tests.Instruments;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>
/// GET /api/soundfont/subset: the lazy loading of the browser twin of the SoundFont player. It sends a small .sf2 with the presets asked (and the General MIDI
/// fallbacks the build takes for a preset the font lacks), refuses a 24-bit or SF3 font, a bad preset list and a path that leaves the project.
/// </summary>
public sealed class SoundFontSubsetRouteTests : IDisposable
{
    private readonly List<string> folders = [];

    public void Dispose()
    {
        foreach (string folder in folders)
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }
            try { Directory.Delete(folder + "-library", true); } catch (IOException) { }
        }
    }

    [Fact]
    public void A_preset_list_is_bank_colon_program_and_at_most_sixteen()
    {
        Assert.Equal([(0, 5), (128, 0)], SoundFontSubsets.ParsePresets("0:5, 128:0"));
        foreach (string bad in new[] { "", "5", "0:128", "-1:0", "0:5:1", "a:b", "99999999999999999999:0", "0:+5", string.Join(',', Enumerable.Repeat("0:0", 17)) })
        {
            Ample.Core.Abstractions.AmpleException error = Assert.Throws<Ample.Core.Abstractions.AmpleException>(() => SoundFontSubsets.ParsePresets(bad));
            Assert.Equal("AMP5612", error.DiagnosticCode);
        }
    }

    [Fact]
    public async Task The_route_sends_the_presets_asked_and_the_fallbacks_and_refuses_what_it_cannot_send()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-sf2-subset-" + Guid.NewGuid().ToString("N"));
        folders.Add(folder);
        using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "p", null, CancellationToken.None)) { }
        Directory.CreateDirectory(Path.Combine(folder, "fonts"));
        await File.WriteAllBytesAsync(Path.Combine(folder, "fonts", "rich.sf2"), Sf2Songs.Rich());
        await File.WriteAllBytesAsync(Path.Combine(folder, "fonts", "deep.sf2"), Sf2Fixture.Build(
            [("tone", 512, (32u, 480u), 60)], [("lead", [new Sf2Fixture.Zone((Sf2Fixture.SampleId, 0))])],
            [("Lead", 0, 0, [new Sf2Fixture.Zone((Sf2Fixture.Instrument, 0))])], sm24: true));
        await File.WriteAllBytesAsync(Path.Combine(folder + "-outside.sf2"), Sf2Songs.Rich());
        folders.Add(folder + "-outside.sf2");
        await using RunningServer server = await AmpleServer.StartAsync(new ServerOptions(folder, FindAmpleRoot(), LibraryHome: folder + "-library"));
        using HttpClient http = new() { BaseAddress = new Uri(server.Url) };
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);

        // the preset asked: a font with only that preset, the same bytes the second time (kept by the font's hash and the presets)
        using HttpResponseMessage first = await http.GetAsync("/api/soundfont/subset?file=fonts/rich.sf2&presets=0:5");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("0:5", first.Headers.GetValues("X-Ample-Sf2-Presets").Single());
        byte[] bytes = await first.Content.ReadAsByteArrayAsync();
        Sf2Overview overview = Sf2Overview.Read(bytes);
        Assert.Equal([(0, 5)], overview.Presets.Select(p => (p.Bank, p.Program)).Distinct());
        Assert.True(bytes.Length < Sf2Songs.Rich().Length + 4096);
        using HttpResponseMessage again = await http.GetAsync("/api/soundfont/subset?file=fonts/rich.sf2&presets=0:5");
        Assert.Equal(bytes, await again.Content.ReadAsByteArrayAsync());

        // a preset the font lacks: the fallbacks the build would take (here 0:0) come with it, so the browser chooses as the build
        using HttpResponseMessage fallback = await http.GetAsync("/api/soundfont/subset?file=fonts/rich.sf2&presets=0:77,128:0");
        Assert.Equal(HttpStatusCode.OK, fallback.StatusCode);
        Assert.Equal("0:0", fallback.Headers.GetValues("X-Ample-Sf2-Presets").Single());

        // refused: a 24-bit font, a bad list, a file that is not .sf2 or leaves the project, a missing file
        foreach (string url in new[]
        {
            "/api/soundfont/subset?file=fonts/deep.sf2&presets=0:0",
            "/api/soundfont/subset?file=fonts/rich.sf2&presets=0:500",
            "/api/soundfont/subset?file=fonts/rich.sf2",
            "/api/soundfont/subset?file=.ample/project.json&presets=0:0",
            "/api/soundfont/subset?file=../" + Path.GetFileName(folder) + "-outside.sf2&presets=0:5",
            "/api/soundfont/subset?file=" + Uri.EscapeDataString(folder + "-outside.sf2") + "&presets=0:5",
            "/api/soundfont/subset?file=fonts/none.sf2&presets=0:5",
            "/api/soundfont/subset?presets=0:5",
        })
        {
            using HttpResponseMessage refused = await http.GetAsync(url);
            Assert.False(refused.IsSuccessStatusCode, url);
            Assert.True(refused.Content.Headers.ContentLength is null or < 8192, url);
        }

        using HttpResponseMessage deep = await http.GetAsync("/api/soundfont/subset?file=fonts/deep.sf2&presets=0:0");
        Assert.Contains("AMP5612", await deep.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    private static string FindAmpleRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "global.json"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("global.json not found.");
    }
}
