using System.Net;
using System.Text;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Server.Tests;

/// <summary>SA-05 through the server: the folders are listed, a decision counts, and saving another option neither accepts nor loses a folder.</summary>
public sealed class StorageFoldersRouteTests : IAsyncLifetime, IDisposable
{
    private readonly string work = Directory.CreateTempSubdirectory("ample-folder-routes-").FullName;
    private RunningServer server = null!;
    private HttpClient http = null!;

    private string Project => Path.Combine(work, "p");

    private string Theirs => Path.Combine(work, "theirs");

    public async Task InitializeAsync()
    {
        using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), Project, "demo", null, CancellationToken.None))
        {
        }

        Directory.CreateDirectory(Theirs);
        await File.WriteAllTextAsync(Path.Combine(Project, ".ample", "storage.json"), JsonSerializer.Serialize(new { dataPath = Theirs }));
        server = await AmpleServer.StartAsync(new ServerOptions(Project, Ample.Testing.RepoRoot.Folder, LibraryHome: Path.Combine(work, "home")));
        http = new HttpClient { BaseAddress = new Uri(server.Url) };
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
    }

    public void Dispose() => http?.Dispose();

    public async Task DisposeAsync()
    {
        Dispose();
        await server.DisposeAsync();
        try
        {
            Directory.Delete(work, true);
        }
        catch (IOException)
        {
            // a file that is still open on Windows must not fail the run
        }
    }

    private async Task<(HttpStatusCode Status, string Text)> Post(string path, object body)
    {
        using StringContent content = new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await http.PostAsync(path, content);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_folder_waits_for_the_person_and_saving_another_option_does_not_answer_for_them()
    {
        using JsonDocument before = JsonDocument.Parse(await http.GetStringAsync("/api/storage/folders"));
        Assert.True(before.RootElement.GetProperty("pending").GetBoolean());
        Assert.Equal("pending", before.RootElement.GetProperty("folders")[0].GetProperty("use").GetString());

        Assert.Equal(HttpStatusCode.OK, (await Post("/api/storage/settings", new { softLimitGb = 5, dataPath = Theirs })).Status);
        Assert.Equal(Theirs, StorageSettings.LoadProject(Project).DataPath);
        Assert.Null(StorageSettings.Load(Project).DataPath);

        (HttpStatusCode bad, string why) = await Post("/api/storage/folders", new { choices = new[] { new { path = Theirs, use = "maybe" } } });
        Assert.Equal(HttpStatusCode.BadRequest, bad);
        Assert.Contains("AMP5285", why, StringComparison.Ordinal);
        Assert.True(StorageFolders.HasPending(Project));

        (HttpStatusCode ok, string after) = await Post("/api/storage/folders", new { choices = new[] { new { path = Theirs, use = "accept" } } });
        Assert.Equal(HttpStatusCode.OK, ok);
        Assert.Contains("\"pending\":false", after, StringComparison.Ordinal);
        Assert.Equal(Theirs, StorageSettings.Load(Project).DataPath);
    }

    [Theory]
    [InlineData(" ", null)]
    [InlineData("/", null)]
    [InlineData("\n", null)]
    [InlineData(" ", "project")]
    [InlineData("/", "project")]
    [InlineData("\n", "project")]
    public async Task Saving_another_option_never_accepts_a_folder_whose_text_came_back_trimmed(string end, string? answer)
    {
        string theirs = Theirs + end, file = Path.Combine(Project, ".ample", "storage.json");
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(new { archivePath = theirs, dataPath = theirs }));
        if (answer is not null) Assert.Equal(HttpStatusCode.OK, (await Post("/api/storage/folders", new { choices = new[] { new { path = theirs, use = answer } } })).Status);

        Assert.Equal(HttpStatusCode.OK, (await Post("/api/storage/settings", new { softLimitGb = 5, archivePath = Theirs, dataPath = Theirs })).Status);

        StorageSettings stored = StorageSettings.LoadProject(Project), used = StorageSettings.Load(Project);
        Assert.Equal(5, stored.SoftLimitGb);
        Assert.Equal((theirs, theirs), (stored.ArchivePath, stored.DataPath));   // the text of the project stays as it is
        Assert.Null(used.ArchivePath);
        Assert.Null(used.DataPath);
        Assert.Equal(answer is null, StorageFolders.HasPending(Project));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("project")]
    public async Task Saving_another_option_never_accepts_a_whole_share(string? answer)
    {
        const string share = "//nas.invalid/takes", theirs = share + " ";
        await File.WriteAllTextAsync(Path.Combine(Project, ".ample", "storage.json"), JsonSerializer.Serialize(new { archivePath = theirs }));
        if (answer is not null) Assert.Equal(HttpStatusCode.OK, (await Post("/api/storage/folders", new { choices = new[] { new { path = theirs, use = answer } } })).Status);

        Assert.Equal(HttpStatusCode.OK, (await Post("/api/storage/settings", new { softLimitGb = 5, archivePath = share })).Status);

        Assert.Equal(theirs, StorageSettings.LoadProject(Project).ArchivePath);
        Assert.Null(StorageSettings.Load(Project).ArchivePath);
        StorageFolder named = Assert.Single(StorageFolders.List(Project));
        Assert.Equal((true, null), (named.Network, named.Exists));   // nobody looked at the other computer
    }

    [Fact]
    public async Task Sending_back_the_folder_that_is_used_in_its_place_changes_nothing_and_a_new_folder_counts()
    {
        string mine = Path.Combine(work, "mine"), other = Path.Combine(work, "other");
        Assert.Equal(HttpStatusCode.OK, (await Post("/api/storage/folders", new { choices = new[] { new { path = Theirs, use = "replace", target = mine } } })).Status);
        Assert.Equal(HttpStatusCode.OK, (await Post("/api/storage/settings", new { softLimitGb = 5, dataPath = mine })).Status);
        Assert.Equal(Theirs, StorageSettings.LoadProject(Project).DataPath);
        Assert.Equal(mine, StorageSettings.Load(Project).DataPath);

        Assert.Equal(HttpStatusCode.OK, (await Post("/api/storage/settings", new { archivePath = other })).Status);
        Assert.Equal(other, StorageSettings.Load(Project).ArchivePath);
    }
}
