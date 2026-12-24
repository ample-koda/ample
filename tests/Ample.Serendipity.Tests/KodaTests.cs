using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>Koda, the small helper (plan/pet/README.md, gap R3 first piece): what it feels, what it looks at, and that a question to it is read-only for Codex.</summary>
[Collection("Fake Codex (process-wide environment variables)")]
public sealed class KodaTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-koda-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try { Directory.Delete(temp, recursive: true); }
        catch (IOException) { /* a process still holds a file: the temp folder is left */ }
    }

    private static AssistantTask Task(string status, string answer = "", string summary = "") =>
        new("t1", status, "question", summary, answer, string.Empty, false, [], [], [], 0);

    [Theory]
    [InlineData(null, false, KodaEmotion.Rest)]
    [InlineData(null, true, KodaEmotion.Sleepy)]
    [InlineData("queued", false, KodaEmotion.Thinking)]
    [InlineData("preparing", false, KodaEmotion.Thinking)]
    [InlineData("running", false, KodaEmotion.Thinking)]
    [InlineData("waiting-approval", false, KodaEmotion.Asking)]
    [InlineData("failed", false, KodaEmotion.Sad)]
    [InlineData("cancelled", false, KodaEmotion.Rest)]
    [InlineData("rejected", false, KodaEmotion.Rest)]
    public void Koda_feels_what_the_task_behind_it_does(string? status, bool assistantBusy, KodaEmotion expected) =>
        Assert.Equal(expected, KodaMood.For(status is null ? null : Task(status), assistantBusy));

    [Fact]
    public void Koda_is_happy_only_when_there_is_an_answer()
    {
        Assert.Equal(KodaEmotion.Happy, KodaMood.For(Task("ready", answer: "It is a bass."), false));
        Assert.Equal(KodaEmotion.Happy, KodaMood.For(Task("ready", summary: "It is a bass."), false));
        Assert.Equal(KodaEmotion.Rest, KodaMood.For(Task("ready"), false));
    }

    [Fact]
    public void A_question_names_what_koda_looks_at_a_block_a_piece_of_text_or_the_file()
    {
        Assert.Equal("Looking at the block bass in song.amplet", new KodaSubject("song.amplet", "bass", string.Empty).Label);
        Assert.Equal("Looking at the selected text in song.amplet", new KodaSubject("song.amplet", string.Empty, "gain 3").Label);
        Assert.Equal("Looking at song.amplet", new KodaSubject("song.amplet", string.Empty, string.Empty).Label);
        Assert.Equal("No song is open", new KodaSubject(string.Empty, string.Empty, string.Empty).Label);
        Assert.Contains("the block `bass` in ./project/song.amplet", new KodaSubject("song.amplet", "bass", "ignored").Ask("What is this?"), StringComparison.Ordinal);
        Assert.Contains("gain 3", new KodaSubject("song.amplet", string.Empty, "gain 3").Ask("What is this?"), StringComparison.Ordinal);
        Assert.Equal("Hi", new KodaSubject(string.Empty, string.Empty, string.Empty).Ask("  Hi  "));
        string longText = new('x', KodaSubject.MaxSelection * 3);
        string asked = new KodaSubject("song.amplet", string.Empty, longText).Ask("Why?");
        Assert.True(asked.Length < KodaSubject.MaxSelection + 200);   // a big selection goes along only in part
    }

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(-300, -200, -300, -200)]
    [InlineData(-5000, -5000, -864, -532)]   // the window is 1000 x 700, Koda 100 x 124, margins 28 and 36, 8 of space: not past the left or top edge
    [InlineData(500, 500, 20, 28)]   // not past the right or bottom edge either (the margin minus the edge space)
    [InlineData(double.NaN, double.PositiveInfinity, 0, 0)]
    public void Koda_stays_inside_the_window_wherever_it_is_dragged(double x, double y, double expectedX, double expectedY) =>
        Assert.Equal((expectedX, expectedY), KodaPlacement.Clamp(x, y, 1000, 700, 100, 124, 28, 36));

    [Fact]
    public void The_place_of_koda_is_held_to_numbers_inside_a_sane_range()
    {
        AssistantSettings bad = new() { KodaX = double.NaN, KodaY = -1e12 };
        bad.Normalize();
        Assert.Equal((0, -20000), (bad.KodaX, bad.KodaY));
        AssistantSettings right = new() { KodaX = 300 };
        right.Normalize();
        Assert.Equal(0, right.KodaX);   // the offset only goes left and up from the corner spot
    }

    [Fact]
    public async Task A_question_to_koda_reaches_codex_read_only_with_the_instructions_of_koda_and_never_asks_to_approve()
    {
        string project = Path.Combine(temp, "project");
        Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project, "song.amplet"), "tempo 120\n");
        string log = Path.Combine(temp, "calls.jsonl");
        string fake = Path.Combine(temp, "fake-codex.js");
        File.WriteAllText(fake, FakeCodexThatRecords);
        Environment.SetEnvironmentVariable("FAKE_CODEX_LOG", log);
        try
        {
            await using CodexAssistantBackend backend = new(project, Path.Combine(temp, "work"), fake);
            AssistantTask started = await backend.StartAsync(new AssistantRequest("What is this?", "song.amplet", "file", null, "explain"), CancellationToken.None);
            DateTime end = DateTime.UtcNow.AddSeconds(30);
            AssistantTask task = started;
            while (task.Active && DateTime.UtcNow < end)
            {
                await System.Threading.Tasks.Task.Delay(50);
                task = await backend.GetAsync(started.Id, 0, CancellationToken.None);
            }

            Assert.Equal("ready", task.Status);
            Assert.Equal("It is a tempo line.", task.Summary);
            System.Text.Json.Nodes.JsonNode thread = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllLines(log).First(c => c.Contains("\"kind\":\"thread\"", StringComparison.Ordinal)))!;
            Assert.Equal(("never", "read-only"), ((string?)thread["params"]!["approvalPolicy"], (string?)thread["params"]!["sandbox"]));
            Assert.Contains("You are Koda", (string?)thread["params"]!["developerInstructions"], StringComparison.Ordinal);
            Assert.Equal("tempo 120\n", File.ReadAllText(Path.Combine(project, "song.amplet")));
            await backend.RejectAsync(started.Id, CancellationToken.None);   // Koda lets go of the finished question
            Assert.False(Directory.Exists(Path.Combine(temp, "work", started.Id)));
        }
        finally
        {
            Environment.SetEnvironmentVariable("FAKE_CODEX_LOG", null);
        }
    }

    // a stand-in Codex: records the thread it is asked to start and answers with one sentence, changing nothing
    private const string FakeCodexThatRecords = """
        const fs = require('fs');
        const NL = String.fromCharCode(10);
        let buffer = '';
        const send = (o) => process.stdout.write(JSON.stringify(o) + NL);
        process.stdin.setEncoding('utf8');
        process.stdin.on('data', (chunk) => {
          buffer += chunk;
          let i;
          while ((i = buffer.indexOf(NL)) >= 0) {
            const line = buffer.slice(0, i).trim();
            buffer = buffer.slice(i + 1);
            if (line) handle(JSON.parse(line));
          }
        });
        function handle(m) {
          if (m.id === undefined) return;
          const reply = (result) => send({ id: m.id, result });
          switch (m.method) {
            case 'account/read': return reply({ account: { type: 'chatgpt', email: 'person@example.org' } });
            case 'thread/start':
              fs.appendFileSync(process.env.FAKE_CODEX_LOG, JSON.stringify({ kind: 'thread', params: m.params }) + NL);
              return reply({ thread: { id: 't1' } });
            case 'turn/start':
              reply({ turn: { id: 'u1', status: 'inProgress' } });
              setTimeout(() => {
                send({ method: 'item/completed', params: { item: { type: 'agentMessage', text: 'It is a tempo line.' } } });
                send({ method: 'turn/completed', params: { turn: { id: 'u1', status: 'completed' } } });
              }, 20);
              return undefined;
            case 'config/read': return reply({ config: {}, origins: {}, layers: [] });
            case 'experimentalFeature/list':
            case 'mcpServerStatus/list': return reply({ data: [], nextCursor: null });
            default: return reply({});
          }
        }
        """;
}
