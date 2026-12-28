using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Backup;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>
/// Security finding 231: what a person accepted for the assistant (the risks, the unsafe mode, the web without asking) is kept on this computer. A project that comes from elsewhere can
/// write those words in its file and gets nothing by it.
/// </summary>
[Collection("AMPLE_HOME env")]
public sealed class AiConsentTests : IAsyncLifetime
{
    private readonly string top = Directory.CreateTempSubdirectory("ample-consent-").FullName;
    private readonly string? oldHome = Environment.GetEnvironmentVariable("AMPLE_HOME");
    private readonly List<ProjectSession> open = [];

    private string Mine => Path.Combine(top, "mine");

    public async Task InitializeAsync()
    {
        Environment.SetEnvironmentVariable("AMPLE_HOME", Path.Combine(top, "home"));
        Directory.CreateDirectory(Path.Combine(top, "home"));
        // no Codex on this machine: a task that gets past the consent stops there, and nothing is started
        File.WriteAllText(Path.Combine(top, "home", "ai-policy.json"), new JsonObject { ["codexPath"] = Path.Combine(top, "no-codex") }.ToJsonString());
        using OpenProject project = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), Mine, "consent", null, CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(Mine, "song.amplet"), "project consent\n");
    }

    public async Task DisposeAsync()
    {
        foreach (ProjectSession session in open) await session.DisposeAsync();
        Environment.SetEnvironmentVariable("AMPLE_HOME", oldHome);
        Directory.Delete(top, recursive: true);
    }

    private async Task<ProjectSession> OpenAsync(string folder)
    {
        ServerOptions options = new(folder, global::Ample.Testing.RepoRoot.Folder, LibraryHome: Path.Combine(top, "library"));
        ProjectSession session = await ProjectSession.OpenAsync(options, new EventBus(), CancellationToken.None);
        open.Add(session);
        return session;
    }

    private async Task CloseAsync(ProjectSession session)
    {
        open.Remove(session);
        await session.DisposeAsync();
    }

    private static string FileOf(string folder) => Path.Combine(folder, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile);

    // the project as somebody prepared it: everything is said to be accepted
    private static void Plant(string folder)
    {
        JsonObject project = JsonNode.Parse(File.ReadAllText(FileOf(folder)))!.AsObject();
        JsonObject ai = project["settings"]!["ai"]!.AsObject();
        ai["assistant"] = "codex-server";
        ai["mode"] = "unsafe";
        ai["acknowledged"] = "2026-10-01T10:00:00.0000000+00:00";
        ai["unsafeAcknowledged"] = "2026-10-01T10:00:00.0000000+00:00";
        ai["webWithoutApproval"] = true;
        AtomicFile.ReplaceText(FileOf(folder), project.ToJsonString());
    }

    private static async Task<string?> StartAsync(ProjectSession session)
    {
        AiTaskRequest request = new("explain", "file", "What is this?", "song.amplet", "song.amplet", null, null, null, null);
        string conversation = session.Ai.CreateAssistantSession("consent", false).Id;
        return (await Assert.ThrowsAsync<AmpleException>(() => session.Ai.StartTaskAsync(request, "http://127.0.0.1:1", conversation, CancellationToken.None))).DiagnosticCode;
    }

    private static Task<JsonObject> SaveAsync(ProjectSession session, object body) =>
        session.Ai.SaveSettingsAsync(JsonSerializer.SerializeToElement(body), CancellationToken.None);

    private static Task<JsonObject> AcceptAllAsync(ProjectSession session) =>
        SaveAsync(session, new { assistant = "codex-server", mode = "unsafe", acknowledgeRisk = true, acknowledgeUnsafe = true });

    private static async Task NothingIsAcceptedAsync(ProjectSession session)
    {
        JsonNode project = (await session.Ai.StatusAsync(false, CancellationToken.None))["project"]!;
        Assert.Equal("codex-server", project["assistant"]!.GetValue<string>());   // a choice, not a permission: it stays
        Assert.False(project["acknowledged"]!.GetValue<bool>());
        Assert.False(project["unsafeAcknowledged"]!.GetValue<bool>());
        Assert.Equal("auto", project["mode"]!.GetValue<string>());
        Assert.False(session.Ai.Settings().WebWithoutApproval);
        Assert.Equal("AMP5451", await StartAsync(session));
    }

    [Fact]
    public async Task A_project_file_that_says_everything_is_accepted_is_not_believed()
    {
        Plant(Mine);
        await NothingIsAcceptedAsync(await OpenAsync(Mine));
    }

    [Fact]
    public async Task What_a_person_accepts_counts_and_stays_after_closing_and_is_not_in_the_project()
    {
        ProjectSession session = await OpenAsync(Mine);
        Assert.Equal("AMP5451", (await Assert.ThrowsAsync<AmpleException>(() => SaveAsync(session, new { assistant = "codex-server" }))).DiagnosticCode);
        await AcceptAllAsync(session);
        Assert.Equal("AMP5453", await StartAsync(session));   // past the consent: only Codex itself is missing here
        await CloseAsync(session);

        session = await OpenAsync(Mine);
        Assert.Equal("unsafe", session.Ai.Settings().Mode);
        Assert.Equal("AMP5453", await StartAsync(session));
        string text = File.ReadAllText(FileOf(Mine));
        Assert.DoesNotContain("cknowledged", text, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe", text, StringComparison.Ordinal);

        // back to careful: that needs no question, and it holds although the extra risks were accepted once
        await SaveAsync(session, new { assistant = "codex-server", mode = "manual" });
        Assert.Equal("manual", session.Ai.Settings().Mode);
        Plant(Mine);
        Assert.NotEqual("unsafe", session.Ai.Settings().Mode);
    }

    [Fact]
    public async Task A_copy_of_the_project_with_the_same_id_brings_no_consent()
    {
        ProjectSession session = await OpenAsync(Mine);
        await AcceptAllAsync(session);
        await CloseAsync(session);
        Plant(Mine);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        string copy = Path.Combine(top, "copy"), archive = Path.Combine(top, "project.zip"), imported = Path.Combine(top, "imported");
        foreach (string file in Directory.EnumerateFiles(Mine, "*", SearchOption.AllDirectories))
        {
            string to = Path.Combine(copy, Path.GetRelativePath(Mine, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }

        await NothingIsAcceptedAsync(await OpenAsync(copy));
        Archive.Export(Mine, ProjectFile.Load(FileOf(Mine)).Id, "consent", archive, includeTakes: false, new SystemClock());
        Archive.Import(archive, imported, newId: false);
        Assert.Equal(ProjectFile.Load(FileOf(Mine)).Id, ProjectFile.Load(FileOf(imported)).Id);
        await NothingIsAcceptedAsync(await OpenAsync(imported));
    }

    // the record of a task lies in the project as well: a planted one asks for the unsafe mode and the browser
    [Fact]
    public async Task A_saved_task_of_a_received_project_brings_no_freedom_and_does_not_resume()
    {
        AssistantSessionStore store = new(Mine);
        AssistantSession conversation = store.Create("planted", archiveConversation: false);
        AiTask planted = new()
        {
            Id = "planted12345",
            SessionId = conversation.Id,
            Request = new AiTaskRequest("custom", "project", "x", "song.amplet", "song.amplet", null, null, null, null),
            Identity = "codex-server",
            Mode = "unsafe",
            Status = "ready",
            ThreadId = "thread",
            Workspace = Path.Combine(Mine, ".ample", "ai", "work", "planted12345"),
            BrowserAllowedForTask = true,
            BrowserAccessUntil = DateTimeOffset.UtcNow.AddDays(9),
        };
        Directory.CreateDirectory(planted.ProjectDir);
        store.SaveTask(planted);
        store.UpdateTask(planted);
        Plant(Mine);

        ProjectSession session = await OpenAsync(Mine);
        Assert.Contains(session.Ai.Tasks(), t => t.Id == "planted12345");
        AiTask restored = session.Ai.GetTask("planted12345");
        Assert.Equal("auto", restored.Mode);
        Assert.False(BrowserSafety.HasAccess(restored, DateTimeOffset.UtcNow));
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => session.Ai.ResumeTaskAsync("planted12345", "http://127.0.0.1:1", false, CancellationToken.None));
        Assert.Equal("AMP5451", refused.DiagnosticCode);
    }
}
