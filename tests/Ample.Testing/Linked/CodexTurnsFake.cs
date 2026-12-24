#pragma warning disable IDE0005 // the Studio tests have no implicit System.IO
using System.IO;
#pragma warning restore IDE0005
using System.Text.Json.Nodes;

namespace Ample.Tests.Common;

/// <summary>
/// A node script that stands in for Codex in the tests of conversations of more than one turn, for both hosts. It has one tool server of the person ("own") and writes down
/// for every thread and turn whether that server was on in its process. Files next to it hold it back: <c>hold</c> (a turn does not end), <c>slow-start</c> (it does not say
/// which turn it began), <c>slow-resume</c> (it does not give a conversation back yet), <c>no-turn</c> (it does not know the turn a message is for) and
/// <c>break</c> (it leaves a song with an error). Linked only into the test projects that use it.
/// </summary>
internal sealed class CodexTurnsFake
{
    private const string Script = """
        const fs = require('fs'), path = require('path');
        const home = path.dirname(process.argv[1]), args = process.argv.slice(2).join('\n');
        if (args.includes('--version')) { console.log('codex-cli 0.0.0'); process.exit(0); }
        const who = process.env.CODEX_HOME ? path.basename(process.env.CODEX_HOME) : 'user';
        const own = !args.includes('"own"={enabled=false}');
        const is = (flag) => fs.existsSync(path.join(home, flag));
        const log = (o) => fs.appendFileSync(path.join(home, 'codex.log'), JSON.stringify({ pid: process.pid, who, own, ...o }) + '\n');
        const send = (o) => console.log(JSON.stringify(o));
        const until = (flag, then) => { const t = setInterval(() => { if (!is(flag)) { clearInterval(t); then(); } }, 20); return t; };
        let turns = 0, active = null;
        const end = (id, status) => { if (active === id) { active = null; log({ ended: id, status }); send({ method: 'turn/completed', params: { turn: { id, status } } }); } };
        require('readline').createInterface({ input: process.stdin }).on('line', (l) => {
          const m = JSON.parse(l), p = m.params || {};
          if (m.id === undefined) return;
          const text = (p.input || []).map((i) => i.text || '').join('');
          if (m.method.startsWith('thread/') || m.method.startsWith('turn/')) {
            const pictures = (p.input || []).filter((i) => i.path).map((i) => i.path);
            log({ method: m.method, sandbox: p.sandbox, approval: p.approvalPolicy, text, pictures });
          }
          const reply = (result) => send({ id: m.id, result });
          if (m.method === 'account/read') return reply({ account: { type: 'apikey' } });
          if (m.method === 'config/read') {
            const servers = { own: { command: 'x', enabled: own } };
            return reply({ config: { mcp_servers: servers }, layers: [], origins: { 'mcp_servers.ample.command': { name: { type: 'sessionFlags' } } } });
          }
          if (m.method === 'experimentalFeature/list') return reply({ data: [], nextCursor: null });
          if (m.method === 'mcpServerStatus/list') return reply({ data: [{ name: 'own', runtimeStatus: own ? 'connected' : 'disabled' }], nextCursor: null });
          if (m.method === 'thread/start') return reply({ thread: { id: 't1' } });
          if (m.method === 'thread/resume') return until('slow-resume', () => reply({ thread: { id: p.threadId } }));
          if (m.method === 'turn/interrupt') { reply({}); return end(p.turnId, 'interrupted'); }
          if (m.method === 'turn/steer') {
            if (is('no-turn')) return send({ id: m.id, error: { message: 'no active turn to steer' } });
            return reply({ turnId: active });
          }
          if (m.method === 'turn/start') {
            if (active) log({ twoTurns: true });
            const id = process.pid + '-' + ++turns;
            active = id;
            return until('slow-start', () => {
              reply({ turn: { id } });
              fs.appendFileSync(path.join(process.cwd(), 'project', 'notes.txt'), 'turn\n');
              if (is('break')) fs.appendFileSync(path.join(process.cwd(), 'project', 'song.amplet'), 'THIS IS NOT AMPLE\n');
              until('hold', () => end(id, 'completed'));
            });
          }
          reply({});
        });
        """;

    private static readonly string[] Flags = ["hold", "slow-start", "slow-resume", "no-turn", "break"];
    private readonly string folder;

    public CodexTurnsFake(string folder)
    {
        this.folder = folder;
        Directory.CreateDirectory(folder);
        Program = Path.Combine(folder, "fake-codex.js");
        File.WriteAllText(Program, Script);
    }

    public string Program { get; }

    public void Flag(string name, bool on)
    {
        if (on) File.WriteAllText(Path.Combine(folder, name), string.Empty);
        else File.Delete(Path.Combine(folder, name));
    }

    /// <summary>Nothing is held back any more, so that every process can end.</summary>
    public void LetGo()
    {
        foreach (string flag in Flags) Flag(flag, false);
    }

    /// <summary>What it wrote down so far.</summary>
    public JsonObject[] Log()
    {
        string file = Path.Combine(folder, "codex.log");
        if (!File.Exists(file)) return [];
        using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using StreamReader reader = new(stream);
        string text = reader.ReadToEnd();
        return [.. text[..(text.LastIndexOf('\n') + 1)].Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!.AsObject())];
    }

    public JsonObject[] Asked(string method) => [.. Log().Where(l => l["method"]?.GetValue<string>() == method)];

    /// <summary>Whether the person's own tool server was on in the process that got this.</summary>
    public static bool Own(JsonObject line) => line["own"]!.GetValue<bool>();

    public static string Said(JsonObject line) => line["text"]!.GetValue<string>();
}
