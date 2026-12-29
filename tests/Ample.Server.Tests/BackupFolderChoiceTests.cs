using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Backup;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>The note of a project (.ample/backups/last.json) comes with the project: the folder it names gets nothing until the person chose it on this computer.</summary>
public sealed class BackupFolderChoiceTests : IAsyncLifetime, IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-backup-choice-").FullName;
    private RunningServer server = null!;
    private HttpClient http = null!;

    private string Root => Path.Combine(folder, "project");

    private string Home => Path.Combine(folder, "home");

    private string Theirs => Path.Combine(folder, "theirs");

    public async Task InitializeAsync()
    {
        using (OpenProject project = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), Root, "received", null, CancellationToken.None))
        {
        }

        await File.WriteAllTextAsync(Path.Combine(Root, "song.amplet"), "project received\n");
        Directory.CreateDirectory(Theirs);
        BackupPolicy.SetAuto(Root, Theirs, true);
        server = await AmpleServer.StartAsync(new ServerOptions(Root, global::Ample.Testing.RepoRoot.Folder, LibraryHome: Home), CancellationToken.None);
        http = new HttpClient { BaseAddress = new Uri(server.Url) };
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
    }

    public void Dispose() => http?.Dispose();

    public async Task DisposeAsync()
    {
        await server.DisposeAsync();
        try { Directory.Delete(folder, true); }
        catch (IOException) { /* a file of the project is still held */ }
    }

    private async Task<JsonElement> Status() => await http.GetFromJsonAsync<JsonElement>("/api/backup");

    private sealed class Act : DangerousAct
    {
        public bool Ran { get; private set; }

        public override string Title => "Test";

        public override string Acceptance => "yes";

        protected override string Kind => "test.act";

        public override ValueTask<DryRunResult> DryRunAsync(CommandContext context, CancellationToken cancellationToken) => ValueTask.FromResult(new DryRunResult([], string.Empty));

        protected override ValueTask ExecuteCoreAsync(CommandContext context, CancellationToken cancellationToken)
        {
            Ran = true;
            return ValueTask.CompletedTask;
        }

        public ValueTask RunAsync(ProjectSession s) => ExecuteAsync(s.Journal, s.Context, "test", Acceptance, "test");
    }

    [Fact]
    public async Task Looking_at_the_backups_of_a_received_project_makes_nothing_in_the_folder_it_names()
    {
        JsonElement status = await Status();
        Assert.False(status.GetProperty("chosen").GetBoolean());
        Assert.Equal(0, status.GetProperty("backups").GetArrayLength());
        Assert.Empty(Directory.GetFileSystemEntries(Theirs));
    }

    [Fact]
    public async Task A_backup_or_a_check_without_a_folder_does_not_use_the_one_of_the_project()
    {
        foreach (string route in new[] { "/api/backup/create", "/api/backup/verify" })
        {
            using HttpResponseMessage r = await http.PostAsJsonAsync(route, new { });
            Assert.False(r.IsSuccessStatusCode, route);
            Assert.Contains("AMP5285", await r.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.Empty(Directory.GetFileSystemEntries(Theirs));
    }

    [Fact]
    public async Task A_dangerous_act_stops_and_names_the_folder_until_the_person_chose_it()
    {
        Act act = new();
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(async () => await act.RunAsync(server.Session));
        Assert.Equal("AMP5305", refused.DiagnosticCode);
        Assert.Contains(Theirs, refused.Message, StringComparison.Ordinal);
        Assert.False(act.Ran);
        Assert.Empty(Directory.GetFileSystemEntries(Theirs));

        // chosen: the same act makes its backup there, without opening the project again
        using HttpResponseMessage chosen = await http.PostAsJsonAsync("/api/backup/policy", new { target = Theirs, auto = true });
        Assert.Equal(HttpStatusCode.OK, chosen.StatusCode);
        await act.RunAsync(server.Session);
        Assert.True(act.Ran);
        Assert.True((await Status()).GetProperty("chosen").GetBoolean());
        Assert.Single(new BackupStore(Theirs, new SystemClock()).List());

        // and switched off: the act runs without one
        BackupPolicy.SetAuto(Root, Path.Combine(folder, "other"), false);
        await new Act().RunAsync(server.Session);
        Assert.Single(new BackupStore(Theirs, new SystemClock()).List());
    }

    [Fact]
    public void A_chosen_folder_is_found_in_another_spelling_and_a_damaged_list_has_none()
    {
        string home = Path.Combine(folder, "home2"), mine = Path.Combine(folder, "mine");
        BackupPolicy.Choose(home, mine);
        BackupPolicy.Choose(home, mine + Path.DirectorySeparatorChar);
        Assert.Equal(mine, BackupPolicy.Chosen(home, Path.Combine(folder, "x", "..", "mine")));
        Assert.Null(BackupPolicy.Chosen(home, Path.Combine(mine, "deeper")));
        Assert.Null(BackupPolicy.Chosen(home, "mine"));
        Assert.Null(BackupPolicy.Chosen(home, null));
        File.WriteAllText(Path.Combine(home, "backup-folders.json"), "{");
        Assert.Null(BackupPolicy.Chosen(home, mine));
    }
}
