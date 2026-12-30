using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// The Assistant panel (plan/native-studio-gaps.md R1) with a stand-in Codex: View > Assistant, a request is sent, the proposal shows up, and accepting it puts the change
/// into the song on disk. Only UI Automation patterns are used, never real mouse or key input.
/// </summary>
[StudioCloses]
public sealed class AssistantUiTests
{
    // answers the calls of the Studio and appends one comment line to project/song.amplet of its working folder
    private const string FakeCodex = """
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
            case 'model/list': return reply({ data: [{ model: 'fake-1' }] });
            case 'thread/start': return reply({ thread: { id: 't1' } });
            case 'turn/start':
              reply({ turn: { id: 'u1', status: 'inProgress' } });
              setTimeout(() => {
                const song = path.join(process.cwd(), 'project', 'song.amplet');
                fs.writeFileSync(song, fs.readFileSync(song, 'utf8') + NL + '# a comment from the fake Codex' + NL);
                send({ method: 'item/completed', params: { item: { type: 'agentMessage', text: 'Added a comment.' } } });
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
    public void A_request_to_the_assistant_gives_a_proposal_and_accepting_it_changes_the_song_on_disk()
    {
        string fake = Path.Combine(Path.GetTempPath(), "ample-ui-fake-codex-" + Guid.NewGuid().ToString("N")[..8] + ".js");
        File.WriteAllText(fake, FakeCodex);
        string? codexBefore = Environment.GetEnvironmentVariable("AMPLE_CODEX");
        Environment.SetEnvironmentVariable("AMPLE_CODEX", fake);   // the machine names Codex; the Studio starts it with node
        try
        {
            using StudioApp studio = StudioApp.Start();
            studio.WaitForTab("song.amplet");
            string song = Path.Combine(studio.ScratchFolder, "project", "song.amplet");
            string before = StudioApp.TextOf(song);
            studio.Menu("Assistance", "Assistant");
            AutomationElement message = studio.WaitFor("Assistant message");
            // the status, asked when the tab is looked at: the button that says which assistant has it as its help text, and shows a line only when something is wrong
            UiAssert.True(Retry.WhileFalse(
                () => studio.Main.FindAllDescendants().Any(e => e.Properties.HelpText.ValueOrDefault == "Codex · person@example.org"),
                TimeSpan.FromSeconds(20),
                TimeSpan.FromMilliseconds(250)).Result, "the assistant did not say who is signed in");
            message.AsTextBox().Text = "Add a comment.";
            studio.WaitFor("Send to assistant").Patterns.Invoke.Pattern.Invoke();
            AutomationElement accept = studio.WaitFor("Accept proposal", TimeSpan.FromSeconds(30));
            string[] changes = [.. studio.Main.FindAllDescendants().Select(e => e.Properties.Name.ValueOrDefault ?? string.Empty).Where(n => n.StartsWith("Change ", StringComparison.Ordinal))];
            UiAssert.True(changes.Contains("Change song.amplet, +2 -0"), "the changes shown: " + string.Join(", ", changes));
            Assert.Equal(before, StudioApp.TextOf(song));   // nothing changes before Accept
            accept.Patterns.Invoke.Pattern.Invoke();
            UiAssert.True(Retry.WhileFalse(
                () => StudioApp.TextOf(song).Contains("# a comment from the fake Codex", StringComparison.Ordinal),
                TimeSpan.FromSeconds(10),
                TimeSpan.FromMilliseconds(200)).Result);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_CODEX", codexBefore);
            File.Delete(fake);
        }
    }
}
