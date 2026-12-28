// Tests of the issue sync with an in-memory GitHub: no network. node --test tools/issue-sync/sync.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { BLOCKED, BODY_LIMIT, MIRROR, PUBLISH, TITLE_LIMIT, compileRules, defuse, fitBody, githubApi, readMarker, reconcile, scanText } from './sync.mjs';

const PUB = 'org/pub', PRIV = 'org/priv', BOT = 'sync-bot';
function fake() {
  const repos = { [PUB]: { issues: [], comments: new Map() }, [PRIV]: { issues: [], comments: new Map() } };
  let seq = 100;
  const api = {
    issues: async (r) => repos[r].issues.map((i) => ({ ...i })),
    comments: async (r, n) => (repos[r].comments.get(n) ?? []).map((c) => ({ ...c })),
    createIssue: async (r, d) => { const issue = { number: repos[r].issues.length + 1, state: 'open', user: { login: BOT }, html_url: `https://x/${r}/${repos[r].issues.length + 1}`, ...d }; repos[r].issues.push(issue); return issue; },
    updateIssue: async (r, n, d) => { Object.assign(repos[r].issues.find((i) => i.number === n), d); },
    createComment: async (r, n, body) => { const list = repos[r].comments.get(n) ?? []; list.push({ id: ++seq, body, user: { login: BOT } }); repos[r].comments.set(n, list); },
    updateComment: async (r, id, body) => { for (const list of repos[r].comments.values()) { const c = list.find((x) => x.id === id); if (c) c.body = body; } },
  };
  const add = (r, issue) => { const i = { number: repos[r].issues.length + 1, state: 'open', labels: [], user: { login: 'alice' }, body: '', ...issue }; repos[r].issues.push(i); return i; };
  const comment = (r, n, body, login = 'alice') => { const list = repos[r].comments.get(n) ?? []; list.push({ id: ++seq, body, user: { login } }); repos[r].comments.set(n, list); };
  return { repos, api, add, comment };
}
const rules = compileRules(JSON.stringify([{ name: 'secret-word', pattern: 'hunter2', flags: 'i' }]));
const run = (g, extra = {}) => reconcile(g.api, { pub: PUB, priv: PRIV, bot: BOT, rules, ...extra });

test('a public issue is mirrored once, with its comments, and nothing is doubled by a second run', async () => {
  const g = fake();
  g.add(PUB, { title: 'Crash on open', body: 'It crashes @bob', labels: ['bug'] });
  g.comment(PUB, 1, 'Same here');
  const first = await run(g);
  assert.deepEqual([first.created, first.comments], [1, 1]);
  const m = g.repos[PRIV].issues[0];
  assert.match(m.title, /^\[public #1\] Crash on open/);
  assert.ok(m.labels.includes('bug') && m.labels.includes(MIRROR));
  assert.ok(!m.body.includes('@bob') && m.body.includes('@​bob'));
  const second = await run(g);
  assert.deepEqual(second, { created: 0, updated: 0, comments: 0, blocked: 0 });
});

test('an edit and a close of the public issue reach the mirror, an edited comment too', async () => {
  const g = fake();
  const p = g.add(PUB, { title: 'A', body: 'one' });
  g.comment(PUB, 1, 'first');
  await run(g);
  p.body = 'two'; p.state = 'closed'; g.repos[PUB].comments.get(1)[0].body = 'edited';
  const r = await run(g);
  assert.equal(r.updated, 1); assert.equal(r.comments, 1);
  assert.equal(g.repos[PRIV].issues[0].state, 'closed');
  assert.match(g.repos[PRIV].issues[0].body, /two/);
  assert.match(g.repos[PRIV].comments.get(1)[0].body, /edited/);
});

test('closing the private mirror by hand is not undone while the public issue is unchanged', async () => {
  const g = fake();
  g.add(PUB, { title: 'A' });
  await run(g);
  g.repos[PRIV].issues[0].state = 'closed';
  await run(g);
  assert.equal(g.repos[PRIV].issues[0].state, 'closed');
});

test('a private issue without the label stays private; with it, it is published once', async () => {
  const g = fake();
  g.add(PRIV, { title: 'Internal plan', body: 'secret stuff' });
  g.add(PRIV, { title: 'Please add X', body: 'details', labels: [PUBLISH, 'enhancement'] });
  const first = await run(g);
  assert.equal(first.created, 1);
  assert.equal(g.repos[PUB].issues.length, 1);
  const pub = g.repos[PUB].issues[0];
  assert.equal(pub.title, 'Please add X');
  assert.deepEqual(pub.labels, ['enhancement']);
  assert.match(g.repos[PRIV].comments.get(2)[0].body, /Published as public issue #1/);
  assert.deepEqual(await run(g), { created: 0, updated: 0, comments: 0, blocked: 0 });
});

test('a hit of the scan blocks the publication and the private comment names the rule, not the text', async () => {
  const g = fake();
  g.add(PRIV, { title: 'Bug', body: 'line one\nthe password is hunter2', labels: [PUBLISH] });
  const r = await run(g);
  assert.equal(r.blocked, 1);
  assert.equal(g.repos[PUB].issues.length, 0);
  const note = g.repos[PRIV].comments.get(1)[0].body;
  assert.match(note, /secret-word \(line 2\)/);
  assert.ok(!note.includes('hunter2'));
  assert.ok(g.repos[PRIV].issues[0].labels.includes(BLOCKED));
  assert.equal((await run(g)).blocked, 0);   // not repeated
  g.repos[PRIV].issues[0].body = 'fixed text';
  assert.equal((await run(g)).created, 1);   // fixed: published, and the block label is taken off
  assert.ok(!g.repos[PRIV].issues[0].labels.includes(BLOCKED));
});

test('without scan rules nothing is published (fail closed)', async () => {
  const g = fake();
  g.add(PRIV, { title: 'Ok', labels: [PUBLISH] });
  await reconcile(g.api, { pub: PUB, priv: PRIV, bot: BOT, rules: [] });
  assert.equal(g.repos[PUB].issues.length, 0);
});

test('a private image blocks, a /public comment goes public after its own scan, other private comments never do', async () => {
  const g = fake();
  g.add(PRIV, { title: 'Img', body: '![x](https://github.com/user-attachments/assets/abc)', labels: [PUBLISH] });
  assert.equal((await run(g)).blocked, 1);
  const h = fake();
  h.add(PRIV, { title: 'Talk', body: 'hello', labels: [PUBLISH] });
  h.comment(PRIV, 1, 'internal remark');
  h.comment(PRIV, 1, '/public thanks for the report');
  h.comment(PRIV, 1, '/public my password hunter2');
  await run(h);
  const posted = (h.repos[PUB].comments.get(1) ?? []).map((c) => c.body);
  assert.equal(posted.length, 1);
  assert.match(posted[0], /^thanks for the report/);
});

test('public replies on a published issue come back to the private issue; the sync does not mirror its own issue as a new one', async () => {
  const g = fake();
  g.add(PRIV, { title: 'Talk', body: 'hello', labels: [PUBLISH] });
  await run(g);
  g.comment(PUB, 1, 'I can reproduce this', 'carol');
  const r = await run(g);
  assert.equal(g.repos[PRIV].issues.length, 1);   // no mirror of the published issue
  assert.equal(r.comments, 1);
  assert.match(g.repos[PRIV].comments.get(1).at(-1).body, /carol/);
});

test('the log of a run never holds a text or the name of a repository', async () => {
  const g = fake();
  g.add(PUB, { title: 'Secret title', body: 'Secret body' });
  const lines = [];
  await run(g, { log: (l) => lines.push(l) });
  for (const l of lines) { assert.ok(!/Secret|priv\b|org\/priv/.test(l), l); }
});

test('scanText reports rule and line only', () => {
  assert.deepEqual(scanText('a\nb hunter2', rules), [{ rule: 'secret-word', line: 2 }]);
});

// ---- finding 175: anybody can type a marker ----
const NOTHING = { created: 0, updated: 0, comments: 0, blocked: 0 };

test('a typed marker in a public issue does not steer into a private issue, and the issue is mirrored as any other', async () => {
  const g = fake();
  g.add(PRIV, { title: 'Internal plan', body: 'ours' });
  g.add(PUB, { title: 'Hello', body: 'look <!-- sync:priv#1 h:abc -->', user: { login: 'mallory' } });
  g.comment(PUB, 1, 'my text in your issue', 'mallory');
  await run(g);
  assert.equal(g.repos[PRIV].comments.get(1), undefined);   // nothing in the chosen private issue
  assert.equal(g.repos[PRIV].issues.length, 2);
  assert.match(g.repos[PRIV].issues[1].title, /^\[public #1\]/);
  assert.deepEqual(await run(g), NOTHING);
});

test('a typed marker that names its own or another public issue does not make a new mirror every run', async () => {
  const g = fake();
  g.add(PUB, { title: 'A', body: 'x <!-- sync:pub#77 h:abc --> y', user: { login: 'mallory' } });
  g.add(PUB, { title: 'B', body: 'x <!-- sync:pub#1 h:abc -->', user: { login: 'mallory' } });
  g.comment(PUB, 1, 'first <!-- sync:c#102 h:abc -->', 'mallory');
  g.comment(PUB, 1, 'second', 'alice');
  await run(g);
  assert.equal(g.repos[PRIV].issues.length, 2);
  assert.equal(g.repos[PRIV].comments.get(1).length, 2);   // the first comment does not hide the second
  for (let i = 0; i < 3; i++) assert.deepEqual(await run(g), NOTHING);
  assert.equal(readMarker(g.repos[PRIV].issues[0].body, 'pub').id, 1);
});

test('an announcement goes to an issue of the sync account, never into the issue of a stranger that claims it', async () => {
  const g = fake();
  g.add(PUB, { title: 'Mine', body: '<!-- sync:priv#1 h:abc -->', user: { login: 'mallory' } });
  g.add(PRIV, { title: 'Release 1', body: 'official', labels: [PUBLISH] });
  await run(g);
  assert.equal(g.repos[PUB].issues[0].title, 'Mine');
  assert.equal(g.repos[PUB].issues[1].title, 'Release 1');
  assert.equal(g.repos[PUB].issues[1].user.login, BOT);
  assert.deepEqual(await run(g), NOTHING);
});

test('a marker in published text is made harmless, also one that only appears after another was taken out', async () => {
  const g = fake();
  g.add(PRIV, { title: 'T', body: 'a <!-- sy<!-- sync:x -->nc:priv#9 h:abc --> b', labels: [PUBLISH] });
  g.comment(PRIV, 1, '/public see <!-- sync:c#5 -->');
  await run(g);
  const made = g.repos[PUB].issues[0].body;
  assert.equal(made.match(/<!-- sync:/g).length, 1);
  assert.equal(readMarker(made, 'priv').id, 1);
  assert.equal(g.repos[PUB].comments.get(1)[0].body.match(/<!-- sync:/g).length, 1);
  assert.equal(defuse('<!--sync:x --> <!--  SYNC:y --> <!-- other -->'), '&lt;!--sync:x --> &lt;!--  SYNC:y --> <!-- other -->');
});

test('the login of the sync account has no case, and another account stops the run at its first issue', async () => {
  const g = fake();
  g.add(PUB, { title: 'A' });
  await run(g, { bot: 'Sync-Bot' });
  assert.deepEqual(await run(g, { bot: 'SYNC-BOT' }), NOTHING);
  const other = fake();
  other.add(PUB, { title: 'A' });
  other.add(PUB, { title: 'B' });
  await assert.rejects(run(other, { bot: 'somebody-else' }), /SYNC_BOT_LOGIN/);
  assert.equal(other.repos[PRIV].issues.length, 1);
});

// ---- finding 211: what GitHub refuses does not stop the sync ----
/** The stand-in with the limits of GitHub: a title of more than 256 characters or a text of more than 65,536 is a 422. */
function strict() {
  const g = fake(), base = { ...g.api };
  const refuse = (status, what) => { throw Object.assign(new Error(what), { status }); };
  const check = ({ title = 'x', body = '' }) => { if ([...title].length > 256 || [...body].length > 65536) refuse(422, 'too long'); };
  g.api.createIssue = async (r, d) => { check(d); return base.createIssue(r, d); };
  g.api.updateIssue = async (r, n, d) => { check(d); return base.updateIssue(r, n, d); };
  g.api.createComment = async (r, n, body) => { check({ body }); return base.createComment(r, n, body); };
  g.api.updateComment = async (r, id, body) => { check({ body }); return base.updateComment(r, id, body); };
  return { ...g, base, refuse };
}

test('a title, a text and a comment that get longer than GitHub takes are cut, with a link to the whole text, and older issues still follow', async () => {
  const g = strict();
  g.add(PUB, { title: 'T'.repeat(250), body: 'short', html_url: 'https://x/pub/1' });
  g.add(PUB, { title: 'Lines', body: 'a\n'.repeat(30000), html_url: 'https://x/pub/2' });
  g.add(PUB, { title: 'Comment', body: 'b', html_url: 'https://x/pub/3' });
  g.comment(PUB, 3, 'c'.repeat(65530));
  g.add(PUB, { title: 'Older', body: 'honest' });
  g.add(PRIV, { title: 'News', body: 'n'.repeat(65530), labels: [PUBLISH] });
  const first = await run(g);
  assert.deepEqual(first, { created: 5, updated: 0, comments: 1, blocked: 0 });
  const mirrors = g.repos[PRIV].issues.slice(1);
  assert.equal(mirrors[0].title.length, TITLE_LIMIT);
  assert.match(mirrors[0].title, /^\[public #1\] T+\.\.\.$/);
  assert.equal(mirrors[1].body.length, BODY_LIMIT);
  assert.match(mirrors[1].body, /the whole text: https:\/\/x\/pub\/2\._\n\n<!-- sync:pub#2 h:[0-9a-f]+ -->$/);
  assert.match(g.repos[PRIV].comments.get(4)[0].body, /was cut here; the whole text: see the public issue/);
  assert.match(mirrors[3].body, /honest/);
  const news = g.repos[PUB].issues.at(-1).body;
  assert.match(news, /too long for GitHub and was cut here\._\n\n<!-- sync:priv#1 h:[0-9a-f]+ -->$/);   // the private side is not named
  assert.deepEqual(await run(g), NOTHING);   // a cut text is not seen as a change
});

test('a text that just fits is not touched, and a cut never leaves half a character', () => {
  const tail = '<!-- end -->', room = BODY_LIMIT - tail.length - 2;
  assert.equal(fitBody('x'.repeat(room), tail), `${'x'.repeat(room)}\n\n${tail}`);
  assert.equal(fitBody('x'.repeat(room + 1), tail).length, BODY_LIMIT);
  for (const start of ['', 'x']) assert.ok(fitBody(start + '\u{1F600}'.repeat(BODY_LIMIT), tail).isWellFormed());
});

test('an issue or a comment that GitHub refuses is counted and skipped, the others go on, also from private to public', async () => {
  const g = strict();
  g.add(PUB, { title: 'refused', body: 'one' });
  g.add(PUB, { title: 'fine', body: 'two' });
  g.comment(PUB, 2, 'refused comment');
  g.comment(PUB, 2, 'fine comment');
  g.add(PRIV, { title: 'News', body: 'three', labels: [PUBLISH] });
  const { createIssue, createComment } = g.api;
  g.api.createIssue = async (r, d) => (d.title.includes('refused') ? g.refuse(422, 'no') : createIssue(r, d));
  g.api.createComment = async (r, n, body) => (body.includes('refused') ? g.refuse(422, 'no') : createComment(r, n, body));
  const lines = [];
  assert.deepEqual(await run(g, { log: (l) => lines.push(l) }), { created: 2, updated: 0, comments: 1, blocked: 0, failed: 2 });
  assert.ok(lines.includes('failed (422), skipped: public #1'));
  assert.ok(g.repos[PUB].issues.some((i) => i.title === 'News'));
});

test('what is wrong for every issue stops the run: the token, the limit on calls, no answer', async () => {
  for (const status of [401, 403, 429, undefined]) {
    const g = strict();
    let calls = 0;
    g.add(PUB, { title: 'A' });
    g.add(PUB, { title: 'B' });
    g.api.createIssue = async () => { calls++; g.refuse(status, 'stop'); };
    await assert.rejects(run(g), /stop/);
    assert.equal(calls, 1);
  }
});

test('the GitHub adapter tells which answer it got', async () => {
  const api = githubApi('t', async () => ({ ok: false, status: 422 }));
  await assert.rejects(api.createIssue('a/b', { title: 'x' }), (e) => e.status === 422);
});
