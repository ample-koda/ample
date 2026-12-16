import test from 'node:test';
import assert from 'node:assert/strict';
import { putWorkingCopy } from '../working-copy.mjs';

// a fake server with the rule of WorkingTexts.Set (#2729): a write is taken for the version it read, and refused for any other
function server(start = 3) {
  const state = { version: start, text: 'old', calls: [] };
  return {
    state,
    get: async (url) => { state.calls.push(['GET', url]); return { text: state.text, version: state.version }; },
    put: async (url, body) => {
      state.calls.push(['PUT', url, body]);
      if (body.baseVersion !== state.version) throw Object.assign(new Error('changed'), { code: 'AMP5280' });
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
