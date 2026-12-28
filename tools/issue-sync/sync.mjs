#!/usr/bin/env node
// Issue sync between the public repository and the private one, in two directions. It runs in the PUBLIC repository (workflow issue-sync.yml): free minutes there.
//
//   public -> private   every public issue is mirrored as an issue of its own in the private repository (title, text, labels, state, every comment, with the author named).
//                       Nothing flows back unless the private issue was made from a private one (see below): reply in the public issue itself.
//   private -> public   only a private issue that carries the label `public` is published (as an issue made by the sync account). Its title and text are scanned first;
//                       a hit blocks it (label `public-blocked` and a private comment with rule names and line numbers, never the text). A private comment that starts with
//                       `/public ` is posted as a comment too, after the same scan. Public comments on such an issue come back as comments of the private issue.
//
// Every run reconciles the whole state (the events of the workflow only say "something changed"), so a missed event is caught by the next run, and nothing of an event
// (a title, a text) is ever put in a command line. The numbers of the other side live in hidden markers: <!-- sync:pub#12 h:abc --> in the private mirror of public issue
// 12, <!-- sync:priv#7 h:abc --> in the public issue made from private issue 7, <!-- sync:c#99 h:abc --> in a mirrored comment (99 is the id of the source comment).
// Anybody can type such a marker in a public issue, so a marker counts only in an issue or comment that the sync account itself wrote, the last one of the text is the
// one that counts, and a marker in copied text is made harmless (security finding 175).
// What it needs (environment): SYNC_TOKEN (issues read/write on both repositories), SYNC_PRIVATE_REPO (owner/name), SYNC_SCAN_RULES (JSON, the rules of the private-to-public
// scan: the private side is never published without it), SYNC_BOT_LOGIN (the login of the sync account, so that it does not sync its own writing), GITHUB_REPOSITORY (the public repo).
// Usage: node tools/issue-sync/sync.mjs [--dry-run]

import crypto from 'node:crypto';
import { pathToFileURL } from 'node:url';

export const PUBLISH = 'public', MIRROR = 'from-public', BLOCKED = 'public-blocked';
const INTERNAL = new Set([PUBLISH, MIRROR, BLOCKED]);

const hash = (value) => crypto.createHash('sha1').update(JSON.stringify(value)).digest('hex').slice(0, 10);
const marker = (kind, id, h) => `<!-- sync:${kind}#${id}${h ? ` h:${h}` : ''} -->`;
const READ = (kind) => new RegExp(`<!-- sync:${kind}#(\\d+)(?: h:([0-9a-f]+))? -->`);
/** The last marker of a kind in a text (the sync writes its own at the end). It says nothing about who wrote it: use ownMarker for a decision. */
export const readMarker = (text, kind) => {
  const m = [...String(text ?? '').matchAll(new RegExp(READ(kind), 'g'))].at(-1);
  return m ? { id: Number(m[1]), hash: m[2] ?? '' } : null;
};
/** Is this login the sync account? GitHub logins have no case. */
export const isLogin = (login, bot) => Boolean(login && bot) && login.toLowerCase() === bot.toLowerCase();
/** The marker of an issue or a comment, only when the sync account wrote it: anybody else can type one (finding 175). */
export const ownMarker = (item, kind, bot) => (isLogin(item?.user?.login, bot) ? readMarker(item.body, kind) : null);
/** Copied text cannot hold a marker: the start of the hidden comment becomes text that a reader sees. */
export const defuse = (text) => String(text ?? '').replace(/<!--(?=\s*sync:)/gi, '&lt;!--');
const stripMarkers = (text) => String(text ?? '').replace(/\n*<!-- sync:[^>]*-->/g, '').trimEnd();
const neutral = (text) => defuse(text).replace(/@(?=[A-Za-z0-9])/g, '@​');   // a mention in mirrored text notifies nobody
const quote = (text) => String(text ?? '').split(/\r?\n/).map((l) => `> ${l}`).join('\n');
// The limits of GitHub: a longer title or text is refused with a 422 (security finding 211). It counts characters; the length here is never less than that.
export const TITLE_LIMIT = 256, BODY_LIMIT = 65536;
/** The first `max` units of a text, never half a character. */
const cut = (text, max) => (text.length <= max ? text : text.slice(0, max).replace(/[\ud800-\udbff]$/, ''));
const fitTitle = (title) => (title.length <= TITLE_LIMIT ? title : `${cut(title, TITLE_LIMIT - 3)}...`);
/** A text with what must stay at its end (the marker): the text is cut when both are longer than GitHub takes, and `where` says where the whole text is. */
export function fitBody(text, tail, where = '') {
  const end = `\n\n${tail}`;
  if (text.length + end.length <= BODY_LIMIT) return text + end;
  const note = `\n\n_This text is too long for GitHub and was cut here${where ? `; the whole text: ${where}` : ''}._`;
  return cut(text, BODY_LIMIT - end.length - note.length) + note + end;
}
const labelsOf = (issue) => (issue.labels ?? []).map((l) => (typeof l === 'string' ? l : l.name));
const isIssue = (issue) => !issue.pull_request;

/** The rules of the scan from their JSON form: [{name, pattern, flags}]. */
export const compileRules = (json) => (json ? JSON.parse(json) : []).map((r) => ({ name: r.name, pattern: new RegExp(r.pattern, r.flags ?? '') }));

/** Hits of the scan in a text: [{ rule, line }] (the matching text is never kept). Images of a private issue cannot be seen publicly: that is a hit too. */
export function scanText(text, rules) {
  const hits = [];
  const lines = String(text ?? '').split(/\r?\n/);
  lines.forEach((line, i) => {
    for (const r of rules) if (r.pattern.test(line)) hits.push({ rule: r.name, line: i + 1 });
    if (/!\[[^\]]*\]\(https:\/\/(github\.com\/user-attachments|private-user-images\.githubusercontent\.com)/.test(line) || /<img [^>]*src="https:\/\/(github\.com\/user-attachments|private-user-images)/.test(line)) hits.push({ rule: 'private-image', line: i + 1 });
  });
  return hits;
}

/** One run. `api` is the adapter (GitHub in production, a fake in the tests); `log` gets one line for each thing done, never a text. Returns the counts. */
export async function reconcile(api, { pub, priv, bot, rules = [], dryRun = false, log = () => {} }) {
  const count = { created: 0, updated: 0, comments: 0, blocked: 0 };
  const side = (repo) => (repo === pub ? 'public' : 'private');   // the log is public: never the name of the private repository
  let failed = 0;
  /** One issue or comment that GitHub refuses does not stop the others. What is wrong for all of them (the token, a limit on calls, no answer) does stop the run. */
  const alone = async (what, fn) => {
    try { await fn(); } catch (e) {
      if (!e?.status || [401, 403, 429].includes(e.status)) throw e;
      failed++;
      log(`failed (${e.status}), skipped: ${what}`);
    }
  };
  const act = async (what, fn) => { log(`${dryRun ? '[dry-run] ' : ''}${what}`); if (!dryRun) await fn(); };
  const pubIssues = (await api.issues(pub)).filter(isIssue);
  const privIssues = (await api.issues(priv)).filter(isIssue);
  const mirrorOf = new Map(), madeFrom = new Map();   // public number -> private mirror; private number -> public issue made from it
  for (const q of privIssues) { const m = ownMarker(q, 'pub', bot); if (m) mirrorOf.set(m.id, q); }
  for (const p of pubIssues) { const m = ownMarker(p, 'priv', bot); if (m) madeFrom.set(m.id, p); }

  /** A new issue must be the sync account's own: with another account every run would make it again, because its marker would not count. */
  async function create(repo, data) {
    const issue = await api.createIssue(repo, data);
    if (!isLogin(issue.user?.login, bot)) throw new Error('SYNC_BOT_LOGIN is not the account of SYNC_TOKEN: the sync stops');
    return issue;
  }

  /** Comments of one issue become comments of another (the author named, mentions silenced); `filter` says which ones; `format` makes the text. */
  async function mirrorComments(srcRepo, src, dstRepo, dst, { take, format, link = () => '' }) {
    const from = await api.comments(srcRepo, src.number), have = await api.comments(dstRepo, dst.number);
    const seen = new Map();
    for (const c of have) { const m = ownMarker(c, 'c', bot); if (m) seen.set(m.id, { c, hash: m.hash }); }
    for (const c of from) {
      if (isLogin(c.user?.login, bot) || !take(c)) continue;
      const text = format(c), h = hash(text), old = seen.get(c.id);
      const body = fitBody(text, marker('c', c.id, h), link(c));
      const from1 = `${side(srcRepo)}#${src.number}/${c.id}`;
      await alone(`comment ${from1}`, async () => {
        if (!old) await act(`comment ${from1} -> ${side(dstRepo)}#${dst.number}`, () => api.createComment(dstRepo, dst.number, body));
        else if (old.hash !== h) await act(`edit comment ${side(dstRepo)}#${dst.number}/${old.c.id}`, () => api.updateComment(dstRepo, old.c.id, body));
        else return;
        count.comments++;
      });
    }
  }

  // ---- public -> private ----
  const publicLink = (c) => c.html_url ?? 'see the public issue';
  async function toPrivate(p) {
    const made = ownMarker(p, 'priv', bot);
    if (made) {   // an issue that the sync made from a private one: only what people write there comes back
      const q = privIssues.find((x) => x.number === made.id);
      if (q) await mirrorComments(pub, p, priv, q, {
        take: () => true,
        link: publicLink,
        format: (c) => `**${neutral(c.user?.login ?? 'someone')}** wrote in the public issue:\n\n${quote(neutral(c.body))}`,
      });
      return;
    }
    if (isLogin(p.user?.login, bot)) return;
    const state = { title: p.title, body: p.body ?? '', labels: labelsOf(p).sort(), state: p.state };
    const h = hash(state), mirror = mirrorOf.get(p.number);
    const where = p.html_url ?? `#${p.number}`, title = fitTitle(`[public #${p.number}] ${p.title}`);
    const text = fitBody(`Public issue by **${neutral(p.user?.login ?? 'someone')}**: ${where}\n\n${quote(neutral(p.body))}`, marker('pub', p.number, h), where);
    let target = mirror;
    if (!mirror) {
      await act(`create private mirror of public #${p.number}`, async () => {
        target = await create(priv, { title, body: text, labels: [...labelsOf(p), MIRROR] });
        if (p.state === 'closed') await api.updateIssue(priv, target.number, { state: 'closed' });
      });
      count.created++;
    } else if (readMarker(mirror.body, 'pub')?.hash !== h) {
      const labels = [...new Set([...labelsOf(mirror), ...labelsOf(p), MIRROR])];
      await act(`update private mirror #${mirror.number} of public #${p.number}`, () => api.updateIssue(priv, mirror.number, { title, body: text, labels, state: p.state }));
      count.updated++;
    }
    if (target) await mirrorComments(pub, p, priv, target, {
      take: () => true,
      link: publicLink,
      format: (c) => `**${neutral(c.user?.login ?? 'someone')}** wrote:\n\n${quote(neutral(c.body))}`,
    });
  }
  for (const p of pubIssues) await alone(`public #${p.number}`, () => toPrivate(p));

  // ---- private -> public: only what carries the label ----
  async function toPublic(q) {
    const labels = labelsOf(q);
    const body = defuse(stripMarkers(q.body)), existing = madeFrom.get(q.number);
    const hits = [...scanText(q.title, rules).map((h) => ({ ...h, line: 'title' })), ...scanText(body, rules)];
    if (hits.length) {
      if (!labels.includes(BLOCKED)) {
        const places = [...new Set(hits.map((h) => `${h.rule} (${h.line === 'title' ? 'title' : `line ${h.line}`})`))];
        const list = places.slice(0, 100).join(', ') + (places.length > 100 ? ' and more' : '');
        await act(`block private #${q.number}: ${hits.length} hit(s)`, async () => { await api.updateIssue(priv, q.number, { labels: [...labels, BLOCKED] }); await api.createComment(priv, q.number, `Not published: the scan found ${hits.length} hit(s): ${list}. Fix the title or the text, then it is tried again on the next run.`); });
        count.blocked++;
      }
      return;
    }
    const publicLabels = labels.filter((l) => !INTERNAL.has(l));
    const h = hash({ title: q.title, body, labels: publicLabels.sort(), state: q.state });
    const text = fitBody(body, marker('priv', q.number, h));   // no link: the private issue is not named in public
    let target = existing;
    if (!existing) {
      await act(`publish private #${q.number}`, async () => {
        target = await create(pub, { title: fitTitle(q.title), body: text, labels: publicLabels });
        if (q.state === 'closed') await api.updateIssue(pub, target.number, { state: 'closed' });
        await api.createComment(priv, q.number, `Published as public issue #${target.number}${target.html_url ? `: ${target.html_url}` : ''}. A comment that starts with \`/public \` is posted there too.`);
      });
      count.created++;
    } else if (readMarker(existing.body, 'priv')?.hash !== h) {
      await act(`update public #${existing.number} from private #${q.number}`, () => {
        const change = { title: fitTitle(q.title), body: text, labels: publicLabels, state: q.state };
        return api.updateIssue(pub, existing.number, change);
      });
      count.updated++;
    }
    if (labels.includes(BLOCKED)) await act(`unblock private #${q.number}`, () => api.updateIssue(priv, q.number, { labels: labels.filter((l) => l !== BLOCKED) }));
    if (target) {
      // the comments that start with /public are scanned one by one: a hit keeps that comment private
      const ok = (c) => /^\/public\s/.test(c.body ?? '') && scanText(c.body.replace(/^\/public\s+/, ''), rules).length === 0;
      await mirrorComments(priv, q, pub, target, { take: ok, format: (c) => defuse(c.body.replace(/^\/public\s+/, '')) });
    }
  }
  for (const q of privIssues) {
    const labels = labelsOf(q);
    if (!labels.includes(PUBLISH) || labels.includes(MIRROR) || ownMarker(q, 'pub', bot)) continue;
    if (!rules.length) { log('no scan rules (SYNC_SCAN_RULES): nothing is published'); break; }
    await alone(`private #${q.number}`, () => toPublic(q));
  }
  return failed ? { ...count, failed } : count;
}

// ---- GitHub ----
export function githubApi(token, fetchFn = fetch) {
  const call = async (method, path, body) => {
    const response = await fetchFn(`https://api.github.com${path}`, { method, headers: { Authorization: `Bearer ${token}`, Accept: 'application/vnd.github+json', 'X-GitHub-Api-Version': '2022-11-28', 'User-Agent': 'ample-issue-sync', ...(body ? { 'Content-Type': 'application/json' } : {}) }, body: body ? JSON.stringify(body) : undefined });
    if (!response.ok) throw Object.assign(new Error(`${method} ${path.replace(/\?.*/, '')}: ${response.status}`), { status: response.status });
    return response.status === 204 ? null : response.json();
  };
  const all = async (path) => { const out = []; for (let page = 1; ; page++) { const part = await call('GET', `${path}${path.includes('?') ? '&' : '?'}per_page=100&page=${page}`); out.push(...part); if (part.length < 100) return out; } };
  return {
    issues: (repo) => all(`/repos/${repo}/issues?state=all`),
    comments: (repo, number) => all(`/repos/${repo}/issues/${number}/comments`),
    createIssue: (repo, data) => call('POST', `/repos/${repo}/issues`, data),
    updateIssue: (repo, number, data) => call('PATCH', `/repos/${repo}/issues/${number}`, data),
    createComment: (repo, number, body) => call('POST', `/repos/${repo}/issues/${number}/comments`, { body }),
    updateComment: (repo, id, body) => call('PATCH', `/repos/${repo}/issues/comments/${id}`, { body }),
    me: async () => (await call('GET', '/user')).login,
  };
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const env = process.env;
  if (!env.SYNC_TOKEN) { console.log('SYNC_TOKEN is not set: the issue sync is not set up here'); process.exit(0); }   // a quiet no-op until the secrets exist
  const need = (name) => { if (!env[name]) { console.error(`${name} is not set`); process.exit(2); } return env[name]; };
  const api = githubApi(need('SYNC_TOKEN'));
  const me = await api.me().catch(() => '');   // a token without a user (an app) gives nothing here
  const bot = env.SYNC_BOT_LOGIN || me;
  if (!bot) { console.error('SYNC_BOT_LOGIN is not set and the token has no user'); process.exit(2); }
  if (me && !isLogin(me, bot)) { console.error('SYNC_BOT_LOGIN is not the account of SYNC_TOKEN'); process.exit(2); }
  const result = await reconcile(api, { pub: need('GITHUB_REPOSITORY'), priv: need('SYNC_PRIVATE_REPO'), bot, rules: compileRules(env.SYNC_SCAN_RULES), dryRun: process.argv.includes('--dry-run'), log: (line) => console.log(line.replace(/[\r\n]/g, ' ')) });
  console.log(JSON.stringify(result));
  if (result.failed) process.exitCode = 1;   // the others are done, but a refused one is still seen as a red run
}
