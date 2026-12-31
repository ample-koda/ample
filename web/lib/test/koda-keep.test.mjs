import test from 'node:test';
import assert from 'node:assert/strict';
import { keepAsUnsaved } from '../koda-keep.mjs';
import { getRecoveryDraft, saveRecoveryDraft } from '../recovery-drafts.mjs';

const KEY = (path) => `ample.source-draft:p:${path}`;
const refusal = (message = 'changed') => Object.assign(new Error(message), { code: 'AMP5280' });

// A project on a fake server with the rules of the real routes: the files, the working copies with their versions, the files that were made new and by whom, and
// what is listed to the page (which can be older than the files). before(call, body) runs before the server does a call, after(call, body) when it has done it
// and before its answer goes back: a throw there is an answer that was lost.
function world(files, { listed = Object.keys(files), proposal, before, after, dirty = {}, project = () => ({ id: 'p', opening: 'o' }) } = {}) {
  const copies = {}, store = new Map(), made = {};
  for (const [path, text] of Object.entries(dirty)) copies[path] = { version: 7, text, dirty: true };
  const copy = (path) => (copies[path] ??= { version: 1, text: files[path] ?? '', dirty: false });
  const at = (url) => new URL(url, 'http://x').searchParams.get('path');
  let words = 0;
  const api = {
    get: async (url) => {
      before?.(`GET ${url}`);
      if (url === '/api/project/files') return [...new Set([...listed, ...Object.keys(made)])].filter((path) => path in files).map((path) => ({ path }));
      if (url.includes('/text?')) return { text: proposal[at(url)] };
      if (url.startsWith('/api/ai/tasks/')) return { staleFiles: [] };
      if (url.startsWith('/api/wc')) return { ...copy(at(url)) };
      return { text: files[at(url)] ?? '' };
    },
    put: async (url, body) => {
      before?.(`PUT ${url}`, body);
      const now = copy(body.path);
      if (body.baseVersion !== now.version) throw refusal();
      if (body.fileText !== undefined && (files[body.path] ?? '') !== body.fileText) throw refusal();
      now.text = body.text;
      now.dirty = now.text !== (files[body.path] ?? '');
      const answer = { version: ++now.version };
      after?.(`PUT ${url}`, body);
      return answer;
    },
    post: async (url, body) => {
      before?.(`POST ${url}`, body);
      let answer;
      if (url === '/api/file/new') {
        if (body.path in files || copies[body.path]?.dirty) throw refusal('there already');
        files[body.path] = '';
        answer = { created: made[body.path] = `word${++words}` };
      } else if (url === '/api/file/remove-new') {
        const ok = made[body.path] === body.created && files[body.path] === '' && !copies[body.path]?.dirty;
        if (ok) { delete files[body.path]; delete made[body.path]; delete copies[body.path]; }
        answer = { removed: ok };
      } else if (url === '/api/wc/revert') {
        const now = copy(body.path);
        if (body.baseVersion !== now.version) throw refusal();
        now.text = files[body.path] ?? '';
        now.dirty = false;
        answer = { version: ++now.version };
      } else throw new Error(`no route ${url}`);
      after?.(`POST ${url}`, body);
      return answer;
    },
  };
  const storage = { getItem: (k) => store.get(k) ?? null, setItem: (k, v) => store.set(k, v), removeItem: (k) => store.delete(k) };
  const ctx = { api, storage, project, Unavailable: Error };
  const run = () => keepAsUnsaved(ctx, { id: 't' }, Object.keys(proposal).map((path) => ({ path })));
  // what another tab does: it writes its draft through the same function, so it has a stamp of its own
  const otherTabTypes = (path, text) => saveRecoveryDraft(storage, 'p', path, text, '', 99);
  // a page from before the stamps: its draft has none
  const oldPageTypes = (path, text) => store.set(KEY(path), JSON.stringify({ path, text, baseText: '', updated: 5 }));
  const draft = (path) => getRecoveryDraft(storage, 'p', path);
  return { files, copies, store, made, run, otherTabTypes, oldPageTypes, draft };
}
const failed = async (w) => (await w.run().then(() => null, (error) => error))?.message ?? null;

test('a new file is made empty and gets the proposal as unsaved text', async () => {
  const w = world({}, { proposal: { 'notes.txt': 'proposed' } });
  assert.deepEqual(await w.run(), ['notes.txt']);
  assert.equal(w.files['notes.txt'], '');
  assert.equal(w.copies['notes.txt'].text, 'proposed');
  assert.equal(w.draft('notes.txt').text, 'proposed');
});

test('a file that was made after the list was read is not emptied, and nothing is said to be left', async () => {
  const w = world({ 'notes.txt': 'of another window' }, { listed: [], proposal: { 'notes.txt': 'proposed' } });
  assert.match(await failed(w), /it was made in the meantime\. Nothing was changed\.$/);
  assert.equal(w.files['notes.txt'], 'of another window');
  assert.equal(w.store.size, 0);
});

test('a write that fails takes back the file that already came in', async () => {
  const before = (call, body) => { if (call === 'PUT /api/wc' && body.path === 'b.txt') throw new Error('disk full'); };
  const w = world({ 'a.txt': 'a', 'b.txt': 'b' }, { proposal: { 'a.txt': 'new a', 'b.txt': 'new b' }, before });
  assert.match(await failed(w), /disk full\. Nothing was changed\.$/);
  assert.equal(w.copies['a.txt'].text, 'a');
  assert.equal(w.store.size, 0);
});

// ---- the recovery draft: the storage is shared by the tabs, and only the stamp of a write says whose a draft is

test('a draft that another tab wrote after Koda wrote its own stays when a later file fails', async () => {
  const w = world({ 'a.txt': 'a', 'b.txt': 'b' }, { proposal: { 'a.txt': 'new a', 'b.txt': 'new b' }, before: (call, body) => {
    if (call !== 'PUT /api/wc' || body.path !== 'b.txt') return;
    w.otherTabTypes('a.txt', 'typed in the other tab');
    throw new Error('disk full');
  } });
  await failed(w);
  assert.equal(w.draft('a.txt').text, 'typed in the other tab');   // before: removed, because this operation had once written a draft there
});

test('a draft that another tab wrote is not replaced by the older one that Koda found', async () => {
  const w = world({ 'a.txt': 'a', 'b.txt': 'b' }, { proposal: { 'a.txt': 'new a', 'b.txt': 'new b' }, before: (call, body) => {
    if (call !== 'PUT /api/wc' || body.path !== 'b.txt') return;
    w.otherTabTypes('a.txt', 'typed later in the other tab');
    throw new Error('disk full');
  } });
  saveRecoveryDraft({ getItem: (k) => w.store.get(k) ?? null, setItem: (k, v) => w.store.set(k, v) }, 'p', 'a.txt', 'an older draft', 'a', 1);
  await failed(w);
  assert.equal(w.draft('a.txt').text, 'typed later in the other tab');
});

test('the draft that Koda found comes back as it was when nobody wrote in between', async () => {
  const w = world({ 'a.txt': 'a', 'b.txt': 'b' }, { proposal: { 'a.txt': 'new a', 'b.txt': 'new b' }, before: (call, body) => {
    if (call === 'PUT /api/wc' && body.path === 'b.txt') throw new Error('disk full');
  } });
  const stamp = w.otherTabTypes('a.txt', 'a draft of this tab');
  await failed(w);
  assert.equal(w.draft('a.txt').text, 'a draft of this tab');
  assert.equal(w.draft('a.txt').stamp, stamp);   // the same write, not a new one with the same text
});

test('a draft that another tab wrote after Koda looked is not written over, and nothing of the file is made', async () => {
  const w = world({ 'a.txt': 'a' }, { proposal: { 'a.txt': 'new a' }, before: (call) => {
    if (call === 'GET /api/ai/tasks/t') w.otherTabTypes('a.txt', 'typed in the other tab');   // after the files were read
  } });
  assert.match(await failed(w), /unsaved text of another tab.*Nothing was changed\.$/);
  assert.equal(w.draft('a.txt').text, 'typed in the other tab');
  assert.equal(w.copies['a.txt'].text, 'a');
});

test('the same text is not the same draft: two tabs with one text are told apart by the stamp', async () => {
  const w = world({ 'a.txt': 'a', 'b.txt': 'b' }, { proposal: { 'a.txt': 'new a', 'b.txt': 'new b' }, before: (call, body) => {
    if (call !== 'PUT /api/wc' || body.path !== 'b.txt') return;
    w.otherTabTypes('a.txt', 'new a');   // the other tab took the same proposal in, or typed the same
    throw new Error('disk full');
  } });
  await failed(w);
  assert.equal(w.draft('a.txt').text, 'new a');
});

test('a draft of a page from before the stamps is somebody else\'s: not written over and not taken back', async () => {
  const there = world({ 'a.txt': 'a' }, { proposal: { 'a.txt': 'new a' } });
  there.oldPageTypes('a.txt', 'typed in the old page');
  const kept = there.store.get(KEY('a.txt'));
  assert.match(await failed(there), /before an update.*Nothing was changed\.$/);
  assert.equal(there.store.get(KEY('a.txt')), kept);

  // an old page beside this one: it writes over the draft of Koda, without a stamp, and a later failure leaves that alone
  const beside = world({ 'a.txt': 'a', 'b.txt': 'b' }, { proposal: { 'a.txt': 'new a', 'b.txt': 'new b' }, before: (call, body) => {
    if (call !== 'PUT /api/wc' || body.path !== 'b.txt') return;
    beside.oldPageTypes('a.txt', 'typed in the old page');
    throw new Error('disk full');
  } });
  await failed(beside);
  assert.equal(beside.draft('a.txt').text, 'typed in the old page');
});

// ---- a file that is not there: an empty file is not a missing file

test('unsaved text of another window in a file that was made empty in the meantime is not written over', async () => {
  // the list had no notes.txt; since then another window made it (empty on the disk) and typed in it (its working copy)
  const w = world({ 'notes.txt': '' }, { listed: [], proposal: { 'notes.txt': 'proposed' }, dirty: { 'notes.txt': 'typed in the other window' } });
  assert.match(await failed(w), /it was made in the meantime\. Nothing was changed\.$/);
  assert.equal(w.copies['notes.txt'].text, 'typed in the other window');
  assert.equal(w.store.size, 0);
});

test('two windows that make the same new file at the same moment: one makes it, the other is refused and changes nothing', async () => {
  const proposal = { 'notes.txt': 'proposed' };
  const w = world({}, { listed: [], proposal, before: (call) => {
    if (call === 'POST /api/file/new' && !('notes.txt' in w.files)) w.files['notes.txt'] = '';   // the other window was first by an instant
  } });
  assert.match(await failed(w), /it was made in the meantime\. Nothing was changed\.$/);
  assert.equal(w.files['notes.txt'], '');   // the other window's file stays
  assert.equal(w.store.size, 0);
});

test('unsaved text that comes into the new file between its making and the working copy stays, with its file', async () => {
  const w = world({}, { listed: [], proposal: { 'notes.txt': 'proposed' }, after: (call) => {
    if (call === 'POST /api/file/new') w.copies['notes.txt'] = { version: 4, text: 'typed at once in the other window', dirty: true };
  } });
  assert.match(await failed(w), /another window has unsaved text in it\. Look at notes\.txt/);
  assert.equal(w.copies['notes.txt'].text, 'typed at once in the other window');
  assert.equal(w.files['notes.txt'], '');
});

// ---- what stays after a step that failed

test('a new file of a proposal that failed later is taken away again: it was made here, is empty and nobody touched it', async () => {
  const w = world({ 'b.txt': 'b' }, { proposal: { 'new.txt': 'proposed', 'b.txt': 'new b' }, before: (call, body) => {
    if (call === 'PUT /api/wc' && body.path === 'b.txt') throw new Error('disk full');
  } });
  assert.match(await failed(w), /disk full\. Nothing was changed\.$/);
  assert.ok(!('new.txt' in w.files));
  assert.equal(w.store.size, 0);
});

test('a new file that got a text or a writer since stays, and is named', async () => {
  for (const touch of [(w) => { w.files['new.txt'] = 'saved by another window'; }, (w) => { delete w.made['new.txt']; }]) {
    const w = world({ 'b.txt': 'b' }, { proposal: { 'new.txt': 'proposed', 'b.txt': 'new b' }, before: (call, body) => {
      if (call !== 'PUT /api/wc' || body.path !== 'b.txt') return;
      touch(w);
      throw new Error('disk full');
    } });
    assert.match(await failed(w), /Look at new\.txt: that could not be put back\.$/);
    assert.ok('new.txt' in w.files);
  }
});

test('a newer working copy that appears while the proposal is taken back stays', async () => {
  const w = world({ 'a.txt': 'a', 'b.txt': 'b' }, { proposal: { 'a.txt': 'new a', 'b.txt': 'new b' }, before: (call, body) => {
    if (call !== 'PUT /api/wc' || body.path !== 'b.txt') return;
    Object.assign(w.copies['a.txt'], { text: 'typed over the proposal in another window', version: w.copies['a.txt'].version + 1 });
    throw new Error('disk full');
  } });
  await failed(w);
  assert.equal(w.copies['a.txt'].text, 'typed over the proposal in another window');
});

// ---- answers that did not come: the server did it, the page does not know

test('a file that the server did make while its answer was lost is not reported as "Nothing was changed"', async () => {
  const w = world({}, { listed: [], proposal: { 'notes.txt': 'proposed' }, after: (call) => { if (call === 'POST /api/file/new') throw new Error('the connection was lost'); } });
  const message = await failed(w);
  assert.equal(w.files['notes.txt'], '');
  assert.match(message, /Look at notes\.txt/);
  assert.doesNotMatch(message, /Nothing was changed/);
});

test('a making that was refused or never arrived leaves nothing, and says so', async () => {
  const w = world({}, { listed: [], proposal: { 'notes.txt': 'proposed' }, before: (call) => { if (call === 'POST /api/file/new') throw new Error('the connection was lost'); } });
  assert.match(await failed(w), /the connection was lost\. Nothing was changed\.$/);
  assert.ok(!('notes.txt' in w.files));
});

test('a working copy that the server did write while its answer was lost is named, for an old file and for a new one', async () => {
  const lost = (path) => (call, body) => { if (call === 'PUT /api/wc' && body.path === path) throw new Error('the connection was lost'); };
  const old = world({ 'a.txt': 'a' }, { proposal: { 'a.txt': 'new a' }, after: lost('a.txt') });
  assert.match(await failed(old), /Look at a\.txt/);
  assert.equal(old.copies['a.txt'].text, 'new a');   // the proposal is in the working copy, and nothing proves that it is of here
  const fresh = world({}, { listed: [], proposal: { 'notes.txt': 'proposed' }, after: lost('notes.txt') });
  assert.match(await failed(fresh), /Look at notes\.txt/);
  assert.equal(fresh.files['notes.txt'], '');
});

test('a taking back whose answer was lost is named too', async () => {
  const w = world({ 'a.txt': 'a', 'b.txt': 'b' }, { proposal: { 'a.txt': 'new a', 'b.txt': 'new b' }, before: (call, body) => {
    if (call === 'PUT /api/wc' && body.path === 'b.txt') throw new Error('disk full');
  }, after: (call, body) => {
    if (call === 'PUT /api/wc' && body.path === 'a.txt' && body.text === 'a') throw new Error('the connection was lost');
  } });
  assert.match(await failed(w), /Look at a\.txt/);
});

test('a second try after a lost answer does not take the file of the first try for its own', async () => {
  const proposal = { 'notes.txt': 'proposed', 'b.txt': 'new b' };
  let tries = 0;
  const w = world({ 'b.txt': 'b' }, { listed: ['b.txt'], proposal, before: (call, body) => {
    if (call === 'GET /api/project/files') tries++;
    if (tries >= 3 && call === 'PUT /api/wc' && body.path === 'b.txt') throw new Error('disk full');   // the second try fails at its second file
  }, after: (call) => { if (call === 'POST /api/file/new') throw new Error('the connection was lost'); } });
  assert.match(await failed(w), /Look at notes\.txt/);   // the first try: made, answer lost
  // the second try reads the list again and finds the file: an old file to it. Its failure puts the working copy back and leaves the file, which it did not make
  assert.match(await failed(w), /disk full\. Nothing was changed\.$/);
  assert.equal(w.files['notes.txt'], '');
  assert.equal(w.copies['notes.txt'].text, '');
});

test('two proposals of one page that make the same new file: one makes it, the other changes nothing of it', async () => {
  const w = world({}, { listed: [], proposal: { 'notes.txt': 'proposed' } });
  const results = await Promise.allSettled([w.run(), w.run()]);
  assert.deepEqual(results.map((r) => r.status).sort(), ['fulfilled', 'rejected']);
  assert.match(results.find((r) => r.status === 'rejected').reason.message, /Nothing was changed\.$/);
  assert.equal(w.files['notes.txt'], '');
  assert.equal(w.copies['notes.txt'].text, 'proposed');   // of the one that made it
  assert.equal(w.draft('notes.txt').text, 'proposed');
});

// ---- the project of the page

test('the drafts are written for the project that the page had when the proposal came in, and nothing more is written when that changes', async () => {
  let now = { id: 'p', opening: 'o' };
  const w = world({ 'a.txt': 'a', 'b.txt': 'b' }, { proposal: { 'a.txt': 'new a', 'b.txt': 'new b' }, project: () => now, after: (call, body) => {
    if (call === 'PUT /api/wc' && body.path === 'a.txt') now = { id: 'q', opening: 'other' };
  } });
  assert.match(await failed(w), /the project was opened again.*Nothing was changed\.$/);
  assert.deepEqual([...w.store.keys()], []);   // nothing under the other project, and the draft of this one is taken back
  assert.equal(w.copies['a.txt'].text, 'a');
  assert.equal(w.copies['b.txt'].text, 'b');
});
