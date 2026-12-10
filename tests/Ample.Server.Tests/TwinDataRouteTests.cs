using System.Net;
using System.Security.Cryptography;
using Ample.Audio.IO;
using Ample.Audio.Mutable;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>GET /api/macro/tables, /api/modal/samples, /api/epiano/waves and /api/mda-piano/waves: the data files of the browser twins, from fixed routes that take no path.</summary>
public sealed class TwinDataRouteTests : IDisposable
{
    private static readonly (TwinDataFile.Kind Kind, string Route, string File)[] Files =
    [
        (TwinDataFile.Kind.MacroTables, "/api/macro/tables", Path.Combine("src", "Ample.Audio", "Mutable", "Plaits", "PlaitsTables.bin")),
        (TwinDataFile.Kind.ModalSamples, "/api/modal/samples", Path.Combine("src", "Ample.Audio", "Instruments", "ModalSamples.bin")),
        (TwinDataFile.Kind.EPianoWaves, "/api/epiano/waves", Path.Combine("src", "Ample.Audio", "Instruments", "MdaEPianoWaves.bin")),
        (TwinDataFile.Kind.MdaPianoWaves, "/api/mda-piano/waves", Path.Combine("src", "Ample.Audio", "Instruments", "MdaPianoWaves.bin")),
    ];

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
    public void The_embedded_files_are_the_files_of_the_repository_and_fit_the_cap()
    {
        foreach ((TwinDataFile.Kind kind, _, string file) in Files)
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(FindAmpleRoot(), file));
            Assert.Equal(bytes, TwinDataFile.Bytes(kind).ToArray());
            Assert.True(bytes.Length <= TwinDataFile.MaxBytes, file);
        }
    }

    [Fact]
    public async Task The_routes_send_the_files_and_ignore_any_path_in_the_query()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-twin-data-" + Guid.NewGuid().ToString("N"));
        folders.Add(folder);
        using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "p", null, CancellationToken.None)) { }
        await using RunningServer server = await AmpleServer.StartAsync(new ServerOptions(folder, FindAmpleRoot(), LibraryHome: folder + "-library"));
        using HttpClient http = new() { BaseAddress = new Uri(server.Url) };
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
        string page = await File.ReadAllTextAsync(Path.Combine(FindAmpleRoot(), "web", "lib", "twin-data.mjs"));

        foreach ((TwinDataFile.Kind kind, string route, _) in Files)
        {
            string expected = Convert.ToHexStringLower(SHA256.HashData(TwinDataFile.Bytes(kind).Span));
            foreach (string url in new[] { route, route + "?path=..%2F..%2F.ample%2Fproject.json" })
            {
                using HttpResponseMessage response = await http.GetAsync(url);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal(expected, Convert.ToHexStringLower(SHA256.HashData(await response.Content.ReadAsByteArrayAsync())));
            }

            // the hash the page checks (web/lib/twin-data.mjs) is the hash of these bytes, next to this route
            Assert.Contains($"url: '{route}'", page, StringComparison.Ordinal);
            Assert.Contains($"sha256: '{expected}'", page, StringComparison.Ordinal);
        }
    }

    private static string FindAmpleRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "global.json"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("global.json not found.");
    }
}
