import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { keepAsUnsaved } from '../koda-keep.mjs';

const sha = (text) => createHash('sha256').update(text).digest('hex');

// a project on a fake server: the files, the working copies with their versions, and what is listed to the page (which can be older than the files)
function world(files, { listed = Object.keys(files), proposal, refuse } = {}) {
  const copies = {}, store = new Map();
  const copy = (path) => (copies[path] ??= { version: 1, text: files[path] ?? '' });
  const at = (url) => new URL(url, 'http://x').searchParams.get('path');
  const api = {
    get: async (url) => {
      if (url === '/api/project/files') return listed.map((path) => ({ path }));
      if (url.includes('/text?')) return { text: proposal[at(url)] };
      if (url.startsWith('/api/ai/tasks/')) return { staleFiles: [] };
      if (url.startsWith('/api/wc')) return { ...copy(at(url)) };
      return { text: files[at(url)] ?? '' };
    },
    put: async (url, body) => {
      refuse?.(url, body);
      if (url === '/api/file') {
        if (body.baseVersion !== undefined && body.baseVersion !== sha(files[body.path] ?? '')) throw Object.assign(new Error('changed'), { code: 'AMP5280' });
        files[body.path] = body.text;
        return {};
      }
      const now = copy(body.path);
      if (body.baseVersion !== now.version) throw Object.assign(new Error('changed'), { code: 'AMP5280' });
      now.text = body.text;
      return { version: ++now.version };
    },
  };
  const storage = { getItem: (k) => store.get(k) ?? null, setItem: (k, v) => store.set(k, v), removeItem: (k) => store.delete(k) };
  const ctx = { api, storage, project: () => ({ id: 'p', opening: 'o' }), Unavailable: Error };
  const run = () => keepAsUnsaved(ctx, { id: 't' }, Object.keys(proposal).map((path) => ({ path })));
  return { files, copies, store, run };
}

test('a new file is made empty and gets the proposal as unsaved text', async () => {
  const w = world({}, { proposal: { 'notes.txt': 'proposed' } });
  assert.deepEqual(await w.run(), ['notes.txt']);
  assert.equal(w.files['notes.txt'], '');
  assert.equal(w.copies['notes.txt'].text, 'proposed');
});

test('a file that was made after the list was read is not emptied, and nothing is said to be left', async () => {
  const w = world({ 'notes.txt': 'of another window' }, { listed: [], proposal: { 'notes.txt': 'proposed' } });
  await assert.rejects(w.run(), /Nothing was changed\.$/);
  assert.equal(w.files['notes.txt'], 'of another window');
  assert.equal(w.store.size, 0);
});

test('a write that fails takes back the file that already came in', async () => {
  const refuse = (url, body) => { if (body.path === 'b.txt') throw new Error('disk full'); };
  const w = world({ 'a.txt': 'a', 'b.txt': 'b' }, { proposal: { 'a.txt': 'new a', 'b.txt': 'new b' }, refuse });
  await assert.rejects(w.run(), /disk full\. Nothing was changed\.$/);
  assert.equal(w.copies['a.txt'].text, 'a');
  assert.equal(w.store.size, 0);
});

// localStorage is shared by the tabs: a draft that another tab wrote after this one read the files is not this one's to remove
test('a draft that another tab wrote stays when the file is refused', async () => {
  const files = {}, theirs = JSON.stringify({ path: 'notes.txt', text: 'typed in the other tab', updated: 1 });
  const w = world(files, { listed: [], proposal: { 'notes.txt': 'proposed' }, refuse: (url) => {
    if (url !== '/api/file') return;
    files['notes.txt'] = 'of the other tab';
    w.store.set('ample.source-draft:p:notes.txt', theirs);
  } });
  await assert.rejects(w.run(), /Nothing was changed\.$/);
  assert.equal(w.store.get('ample.source-draft:p:notes.txt'), theirs);
});
