import test from 'node:test';
import { createHash } from 'node:crypto';
import assert from 'node:assert/strict';
import { bringBackWorkingCopy, makeEmptyFile, putWorkingCopy } from '../working-copy.mjs';

// a fake server with the rule of WorkingTexts.Set (#2729): a write is taken for the version it read, and refused for any other
function server(start = 3) {
  const state = { version: start, text: 'old', file: 'old', copyOf: 'old', calls: [] };
  return {
    state,
    get: async (url) => {
      state.calls.push(['GET', url]);
      if (url.startsWith('/api/file')) return { text: state.file };
      if (state.text === state.copyOf && state.file !== state.copyOf) { state.text = state.copyOf = state.file; state.version++; }   // a copy without changes follows the file
      return { text: state.text, saved: state.copyOf, version: state.version, dirty: state.text !== state.copyOf };
    },
    put: async (url, body) => {
      state.calls.push(['PUT', url, body]);
      if (body.baseVersion !== state.version || (body.fileText !== undefined && body.fileText !== state.file)) throw Object.assign(new Error('changed'), { code: 'AMP5280' });
      state.text = body.text; state.version++;
      return { version: state.version };
    },
  };
}

test('the write carries the version that was read and is taken', async () => {
  const api = server(3);
  const answer = await putWorkingCopy(api, 'notes/a b.txt', 'new');
  assert.deepEqual(api.state.calls, [['GET', '/api/wc?path=notes%2Fa%20b.txt'], ['PUT', '/api/wc', { path: 'notes/a b.txt', text: 'new', baseVersion: 3 }]]);
  assert.equal(answer.version, 4);
  assert.equal(api.state.text, 'new');
});

test('a write that was read before another write came in is refused and leaves the newer text', async () => {
  const api = server(3);
  const realGet = api.get;
  api.get = async (url) => { const r = await realGet(url); api.state.text = 'newer'; api.state.version++; return r; };   // another tab writes right after the read
  await assert.rejects(() => putWorkingCopy(api, 'a.txt', 'mine'), { code: 'AMP5280' });
  assert.equal(api.state.text, 'newer');
});

const back = (api, mine = null) => bringBackWorkingCopy(api, 'a.txt', 'back', 'old', mine);
const NOT = { made: null, holds: false, newer: false };

test('text that comes back becomes the working copy of a file without unsaved text', async () => {
  const api = server(3);
  assert.deepEqual(await back(api), { made: 4, holds: true, newer: false });
  assert.equal(api.state.text, 'back');
});

test('the same text in the working copy is no sign that this draft made it: only the version is', async () => {
  const api = server(3);
  Object.assign(api.state, { text: 'back', version: 7 });
  assert.deepEqual(await back(api), { made: null, holds: true, newer: false });
  assert.deepEqual(await back(api, 6), { made: null, holds: true, newer: false });
  assert.equal(api.state.calls.filter(([verb]) => verb === 'PUT').length, 0);
  assert.equal((await back(api, 7)).made, api.state.version);   // its own
});

test('text that comes back leaves other unsaved text alone, and replaces only the version that it made itself', async () => {
  const api = server(3);
  Object.assign(api.state, { text: 'of another window', version: 7 });
  assert.deepEqual(await back(api), NOT);
  assert.deepEqual(await back(api, 6), NOT);
  assert.equal(api.state.text, 'of another window');
  assert.deepEqual(await back(api, 7), { made: 8, holds: true, newer: false });
  assert.equal(api.state.text, 'back');
});

test('text that comes back does not go over what is written right after the look', async () => {
  const api = server(3), realGet = api.get;
  api.get = async (url) => { const r = await realGet(url); if (url.startsWith('/api/wc')) { api.state.text = 'newer'; api.state.version++; } return r; };
  assert.deepEqual(await back(api), NOT);
  assert.equal(api.state.text, 'newer');
});

test('text that comes back is not the working copy of a newer file, whenever that was saved', async () => {
  const before = server(3);
  before.state.file = 'saved by another window';   // after the editor read the file, before this look
  assert.deepEqual(await back(before), { ...NOT, newer: true });
  const between = server(3), realPut = between.put;
  between.put = async (url, body) => { between.state.file = 'saved by another window'; return realPut(url, body); };
  assert.deepEqual(await back(between), { ...NOT, newer: true });
  const own = server(3);
  Object.assign(own.state, { text: 'an earlier text of this draft', version: 7, file: 'saved by another window' });   // the copy does not say that the file is newer
  assert.deepEqual(await back(own, 7), { ...NOT, newer: true });
  for (const { state } of [before, between, own]) assert.notEqual(state.text, 'back');
});

// the rule of PUT /api/file with a baseVersion: the hash of the text that is there now, of an empty text when there is no file
function disk(files = {}) {
  return {
    files,
    put: async (url, body) => {
      const now = files[body.path] ?? '';
      if (body.baseVersion !== undefined && body.baseVersion !== createHash('sha256').update(now).digest('hex')) throw Object.assign(new Error('changed'), { code: 'AMP5280' });
      files[body.path] = body.text;
      return {};
    },
  };
}

test('a new file is made empty when there is none', async () => {
  const api = disk();
  await makeEmptyFile(api, 'notes.txt');
  assert.deepEqual(api.files, { 'notes.txt': '' });
});

test('a file that was made in between is not emptied', async () => {
  const api = disk({ 'notes.txt': 'of another window' });
  await assert.rejects(makeEmptyFile(api, 'notes.txt'), { code: 'AMP5280' });
  assert.deepEqual(api.files, { 'notes.txt': 'of another window' });
});
