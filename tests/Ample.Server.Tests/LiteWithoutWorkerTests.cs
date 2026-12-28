using System.Net;
using System.Text;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>A public Remix that finds no program to build with refuses to build; it built in the process of the server before, so one song could end it (issue 3331).</summary>
public sealed class LiteWithoutWorkerTests
{
    [Theory]
    [InlineData("/api/remix/build")]
    [InlineData("/api/remix/build?stream=1")]
    public async Task A_public_remix_without_its_build_program_refuses_a_build(string address)
    {
        Assert.Null(Ample.Server.Lite.LiteIsolation.FindWorker());   // the test program is not one, and none stands next to it
        string folder = Path.Combine(Path.GetTempPath(), "ample-noworker-" + Guid.NewGuid().ToString("N")), home = folder + "-library";
        try
        {
            using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "none", null, CancellationToken.None))
            {
            }

            await using RunningServer server = await AmpleServer.StartAsync(new ServerOptions(folder, global::Ample.Testing.RepoRoot.Folder, LibraryHome: home) { LiteOnly = true });
            using HttpClient http = new() { BaseAddress = new Uri(server.Url) };
            using MultipartFormDataContent form = new() { { new StringContent("{}", Encoding.UTF8), "manifest" } };
            using HttpResponseMessage answer = await http.PostAsync(address, form);
            Assert.Equal(HttpStatusCode.InternalServerError, answer.StatusCode);
            string body = await answer.Content.ReadAsStringAsync();
            Assert.Contains("AMPL931", body, StringComparison.Ordinal);
            Assert.Contains("build program is missing", body, StringComparison.Ordinal);
            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/remix/limits")).StatusCode);   // the rest of Remix goes on
        }
        finally
        {
            foreach (string path in new[] { folder, home }) if (Directory.Exists(path)) Directory.Delete(path, true);
        }
    }
}
