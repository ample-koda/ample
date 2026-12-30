using System.IO;
using FlaUI.Core.AutomationElements;

namespace Ample.Serendipity.UiTests;

/// <summary>Koda (plan/pet/README.md): off until View > Koda, then a question about the song gets an answer in the bubble. Only UI Automation patterns, never real input.</summary>
[StudioCloses]
public sealed class KodaUiTests
{
    // answers the calls of the Studio with one sentence and changes nothing
    private const string FakeCodex = """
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
            case 'thread/start': return reply({ thread: { id: 't1' } });
            case 'turn/start':
              reply({ turn: { id: 'u1', status: 'inProgress' } });
              setTimeout(() => {
                send({ method: 'item/completed', params: { item: { type: 'agentMessage', text: 'That is the tempo of your song.' } } });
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

    // live mode: a stand-in Codex that adds a comment to the song of its copy, so the change is taken over at once
    private const string EditingCodex = """
        const fs = require('fs');
        const path = require('path');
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
            case 'thread/start': return reply({ thread: { id: 't1' } });
            case 'turn/start':
              reply({ turn: { id: 'u1', status: 'inProgress' } });
              setTimeout(() => {
                const song = path.join(process.cwd(), 'project', 'song.amplet');
                fs.writeFileSync(song, fs.readFileSync(song, 'utf8') + '# a live comment' + NL);
                send({ method: 'item/completed', params: { item: { type: 'agentMessage', text: 'I added a comment.' } } });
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

    [UiFact]
    public void The_pill_switches_draft_live_and_bare_metal_after_one_acknowledgement_and_a_live_change_has_an_undo()
    {
        string fake = Path.Combine(Path.GetTempPath(), "ample-ui-koda-live-" + Guid.NewGuid().ToString("N")[..8] + ".js");
        File.WriteAllText(fake, EditingCodex);
        string? codexBefore = Environment.GetEnvironmentVariable("AMPLE_CODEX");
        Environment.SetEnvironmentVariable("AMPLE_CODEX", fake);
        try
        {
            using StudioApp studio = StudioApp.Start();
            studio.WaitForTab("song.amplet");
            string song = Path.Combine(studio.ProjectFolder, "song.amplet");
            string before = StudioApp.TextOf(song);
            studio.Menu("Assistance", "Koda", "Show Koda");
            studio.WaitFor("Koda helper").Patterns.Invoke.Pattern.Invoke();
            AutomationElement Pill() => FlaUI.Core.Tools.Retry.WhileNull(
                () => studio.Main.FindFirstDescendant(studio.By.ByAutomationId("KodaRiskPill")), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result!;
            Assert.Equal("Koda mode: draft", Pill().Name);
            Pill().Patterns.Invoke.Pattern.Invoke();
            AutomationElement yes = FlaUI.Core.Tools.Retry.WhileNull(
                () => studio.FindAnywhere("I understand, turn it on"), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result
                ?? throw new TimeoutException("the acknowledgement did not show");
            yes.Patterns.Invoke.Pattern.Invoke();
            UiAssert.True(FlaUI.Core.Tools.Retry.WhileFalse(() => Pill().Name == "Koda mode: live", TimeSpan.FromSeconds(10)).Result);
            AutomationElement question = studio.WaitFor("Ask Koda");
            question.AsTextBox().Text = "Add a comment.";
            studio.WaitFor("Ask").Patterns.Invoke.Pattern.Invoke();
            AutomationElement undo = studio.WaitFor("Nevermind, and undo", TimeSpan.FromSeconds(30));
            Assert.Contains("# a live comment", StudioApp.TextOf(song), StringComparison.Ordinal);   // taken over at once
            undo.Patterns.Invoke.Pattern.Invoke();
            UiAssert.True(FlaUI.Core.Tools.Retry.WhileFalse(() => StudioApp.TextOf(song) == before, TimeSpan.FromSeconds(10)).Result);
            studio.WaitFor("Thanks").Patterns.Invoke.Pattern.Invoke();
            studio.WaitFor("Koda helper").Patterns.Invoke.Pattern.Invoke();
            studio.WaitFor("New conversation").Patterns.Invoke.Pattern.Invoke();   // what Koda may do is fixed while a conversation goes on
            Pill().Patterns.Invoke.Pattern.Invoke();   // the acknowledgement is asked once only
            UiAssert.True(FlaUI.Core.Tools.Retry.WhileFalse(() => Pill().Name == "Koda mode: bare metal", TimeSpan.FromSeconds(10)).Result);
            Assert.Null(studio.FindAnywhere("I understand, turn it on"));
            Pill().Patterns.Invoke.Pattern.Invoke();
            UiAssert.True(FlaUI.Core.Tools.Retry.WhileFalse(() => Pill().Name == "Koda mode: draft", TimeSpan.FromSeconds(10)).Result);
            string settings = StudioApp.TextOf(Path.Combine(studio.ScratchFolder, "settings.json"));
            Assert.Contains("\"LiveAcknowledged\": true", settings, StringComparison.Ordinal);   // remembered
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_CODEX", codexBefore);
            File.Delete(fake);
        }
    }

    [UiFact]
    public void Koda_is_off_at_first_and_answers_a_question_in_its_bubble_after_View_Koda()
    {
        string fake = Path.Combine(Path.GetTempPath(), "ample-ui-koda-codex-" + Guid.NewGuid().ToString("N")[..8] + ".js");
        File.WriteAllText(fake, FakeCodex);
        string? codexBefore = Environment.GetEnvironmentVariable("AMPLE_CODEX");
        Environment.SetEnvironmentVariable("AMPLE_CODEX", fake);
        try
        {
            using StudioApp studio = StudioApp.Start();
            studio.WaitForTab("song.amplet");
            AutomationElement? before = studio.Main.FindFirstDescendant(studio.By.ByName("Koda helper"));
            UiAssert.True(before is null || before.IsOffscreen);   // off by default: nothing is drawn
            studio.Menu("Assistance", "Koda", "Show Koda");
            studio.WaitFor("Koda helper").Patterns.Invoke.Pattern.Invoke();
            AutomationElement question = studio.WaitFor("Ask Koda");
            question.AsTextBox().Text = "What is this?";
            studio.WaitFor("Ask").Patterns.Invoke.Pattern.Invoke();
            string? said = null;
            UiAssert.True(FlaUI.Core.Tools.Retry.WhileFalse(
                () => (said = studio.FindAnywhere("Koda's answer")?.Patterns.Text.PatternOrDefault?.DocumentRange.GetText(-1).Trim()) == "That is the tempo of your song.",
                TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(200)).Result, "Koda says: " + said);
            studio.Need(studio.FindAnywhere("Thanks"));
            studio.WaitFor("Thanks").Patterns.Invoke.Pattern.Invoke();
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_CODEX", codexBefore);
            File.Delete(fake);
        }
    }
}
