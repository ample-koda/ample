using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Runs with the real assistants of this machine, only when asked: AMPLE_CODEX_REAL=1 (a song through the MCP tools), AMPLE_BROWSER_REAL=1 (Claude reads one page in the real
/// browser). They use the person's account. A question is answered yes only for the browser test and only when it names the test's own page.
/// </summary>
public sealed class RealAssistantTests : IDisposable
{
    private const string Page = "example.com";
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-real-" + Guid.NewGuid().ToString("N")[..8]);

    private string Project
    {
        get
        {
            string project = Path.Combine(temp, "project");
            Directory.CreateDirectory(project);
            string starter = Path.Combine(project, "starter.amplet");
            if (!File.Exists(starter)) File.WriteAllText(starter, "composition \"starter\" { ample 1  tempo 100  master-seed 1 }\n");
            return project;
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(temp, recursive: true); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { /* left for the next clean-up */ }
    }

    [Fact]
    public async Task Codex_makes_a_song_through_the_tools_and_it_builds()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_CODEX_REAL") is not { Length: > 0 }) return;
        string project = Project;
        await using CodexAssistantBackend backend = Codex(project);
        AssistantStatus status = await backend.StatusAsync(default);
        Assert.True(status.Ready, status.Message);
        const string Ask = "Make a new song beat.amplet: a 4 bar house groove with drums and bass, only built-in sounds. Use the ample tools: check it, build it with "
            + "ample_build, fix what fails, and call ample_present once. Do not run shell commands.";
        AssistantTask task = await Run(backend, await backend.StartAsync(new AssistantRequest(Ask, string.Empty, "project"), default), _ => false);
        string said = Said(task, status.Message);
        string song = task.Changes.FirstOrDefault(c => c.Path == "beat.amplet")?.Text ?? string.Empty;
        Report(said + "\n----\n" + song + "\n----\nclips: " + string.Join(", ", (task.Clips ?? []).Select(c => c.Label)));
        Assert.True(task.Status == "ready", said);
        Assert.NotEmpty(song);
        await backend.AcceptAsync(task.Id, task.Changes, default);
        using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
        BuildOutcome built = await session.BuildAsync(Path.Combine(project, "beat.amplet"), song);
        Assert.True(built.Audio is not null, built.Message);
        await built.Audio!.DisposeAsync();
    }

    [Fact]
    public async Task The_assistant_reads_one_page_in_the_real_browser()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_BROWSER_REAL") is not { Length: > 0 }) return;
        string project = Project;
        await using ClaudeAssistantBackend backend = new(project, Path.Combine(temp, "work"), () => new ClaudeOptions("sonnet", "low", false, true, true, Browser: true));
        const string Ask = "This is a browser test. In my real browser open a NEW tab, go to https://example.com, read the main heading, close only that tab, and answer with "
            + "the heading. Do not look at or touch any other tab, window or program. If you cannot use a browser, say exactly why.";
        AssistantTask task = await Run(
            backend, await backend.StartAsync(new AssistantRequest(Ask, string.Empty, "project"), default), a => a.Summary.Contains(Page, StringComparison.OrdinalIgnoreCase));
        string said = Said(task, "claude");
        Report(said);
        Assert.True(task.Status == "ready", said);
    }

    [Fact]
    public async Task A_thirty_second_demo()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_DEMO_REAL") is not { Length: > 0 } which) return;
        string project = Project;
        string exe = Path.Combine(AppContext.BaseDirectory, "Ample.Serendipity.exe");
        IAssistantBackend backend = which == "codex"
            ? Codex(project)
            : new ClaudeAssistantBackend(
                project,
                Path.Combine(temp, "work"),
                () => new ClaudeOptions("sonnet", "low", false, true, true),
                copy => ClaudeAssistantBackend.McpConfig(exe, copy, project));
        await using IAsyncDisposable closing = (IAsyncDisposable)backend;
        const string Ask = "Make a new song demo.amplet: a demo of about 30 seconds in a style you like, with drums, bass, chords and a melody, and some build-up. "
            + "Give it its own composition line with a fitting name and tempo. Use the ample tools: check it, build it with ample_build, make sure the true peak stays "
            + "below -1 dBTP, and call ample_present once. Do not run shell commands.";
        AssistantTask task = await Run(backend, await backend.StartAsync(new AssistantRequest(Ask, string.Empty, "project"), default), _ => false);
        string said = Said(task, which);
        string song = task.Changes.FirstOrDefault(c => c.Path == "demo.amplet")?.Text ?? string.Empty;
        Report(said + "\n----\n" + song);
        Assert.True(task.Status == "ready" && song.Length > 0, said);
    }

    private CodexAssistantBackend Codex(string project)
    {
        string exe = Path.Combine(AppContext.BaseDirectory, "Ample.Serendipity.exe");
        return new CodexAssistantBackend(
            project,
            Path.Combine(temp, "work"),
            null,
            () => new AssistantOptions("auto", null, "low", null, KodaRisk.Safe),
            copy => AssistantTools.CodexArguments(exe, copy, project));
    }

    private static async Task<AssistantTask> Run(IAssistantBackend backend, AssistantTask task, Func<AssistantApproval, bool> allow)
    {
        for (int i = 0; i < 1200 && task.Active; i++)
        {
            await Task.Delay(400);
            task = await backend.GetAsync(task.Id, 0, default);
            foreach (AssistantApproval ask in task.Approvals)
            {
                task = await backend.AnswerAsync(task.Id, ask.Id, allow(ask) ? "accept" : "decline", default);
            }
        }

        return await backend.GetAsync(task.Id, 0, default);
    }

    private static string Said(AssistantTask task, string status) =>
        status + "\n" + task.Status + " " + task.Error + "\n" + string.Join("\n", task.Lines.Select(l => l.Kind + ": " + l.Text));

    private static void Report(string text)
    {
        if (Environment.GetEnvironmentVariable("AMPLE_REAL_REPORT") is { Length: > 0 } file) File.WriteAllText(file, text);
    }
}
