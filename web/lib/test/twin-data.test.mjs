// The data files of the browser twins (twin-data.mjs): the hash in the page is the hash of the file in the repository, the cap holds, changed or oversized
// bytes are refused, and each file is fetched once from its own fixed route.
import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash, webcrypto } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { TWIN_DATA, checkTwinData, loadTwinData, renderFramesFromBarOne, PAD_FRAMES } from '../twin-data.mjs';

const fileOf = (name) => readFileSync(new URL(`../../../${TWIN_DATA[name].file}`, import.meta.url));

test('the hash in the page is the hash of each file, and each file fits its cap', async () => {
  assert.deepEqual(Object.keys(TWIN_DATA).sort(), ['epiano-waves', 'macro-tables', 'mda-piano-waves', 'modal-samples']);
  for (const name of Object.keys(TWIN_DATA)) {
    const file = fileOf(name);
    assert.equal(createHash('sha256').update(file).digest('hex'), TWIN_DATA[name].sha256, name);
    assert.ok(file.length <= TWIN_DATA[name].maxBytes, `${name} ${file.length}`);
    assert.equal((await checkTwinData(name, file, webcrypto.subtle)).byteLength, file.length, name);
    assert.match(TWIN_DATA[name].url, /^\/api\/[a-z][a-z-]*\/[a-z]+$/, name);
  }
});

test('changed, empty or oversized bytes and an unknown name are refused', async () => {
  for (const name of Object.keys(TWIN_DATA)) {
    const changed = Uint8Array.from(fileOf(name));
    changed[100] ^= 1;
    await assert.rejects(checkTwinData(name, changed, webcrypto.subtle), /do not match/, name);
    await assert.rejects(checkTwinData(name, new Uint8Array(0), webcrypto.subtle), /bytes/, name);
    await assert.rejects(checkTwinData(name, new Uint8Array(TWIN_DATA[name].maxBytes + 1), webcrypto.subtle), /at most/, name);
  }
  await assert.rejects(checkTwinData('../x', new Uint8Array(4), webcrypto.subtle), /no twin data/);
  await assert.rejects(loadTwinData('../x', 't', async () => assert.fail('no fetch for an unknown name')), /no twin data/);
});

test('each file is fetched once from its fixed route; a declared size over the cap and a failed fetch are refused and tried again next time', async () => {
  const file = fileOf('modal-samples'), calls = [];
  const fail = async (url) => { calls.push(url); return { ok: false, status: 503, headers: new Headers() }; };
  await assert.rejects(loadTwinData('modal-samples', 't', fail), /503/);
  const tooBig = new Headers({ 'content-length': String(TWIN_DATA['modal-samples'].maxBytes + 1) });
  const big = async (url) => { calls.push(url); return { ok: true, status: 200, headers: tooBig, arrayBuffer: async () => file }; };
  await assert.rejects(loadTwinData('modal-samples', 't', big), /at most/);
  const copy = () => file.buffer.slice(file.byteOffset, file.byteOffset + file.length);
  const good = async (url, init) => {
    calls.push(url);
    assert.equal(init.headers['X-Ample-Token'], 't');
    return { ok: true, status: 200, headers: new Headers(), arrayBuffer: async () => copy() };
  };
  const first = await loadTwinData('modal-samples', 't', good), second = await loadTwinData('modal-samples', 't', good);
  assert.equal(first, second);
  assert.deepEqual(calls, ['/api/modal/samples', '/api/modal/samples', '/api/modal/samples']);
});

test('an instrument twin renders past the range by the pad, never past the song', () => {
  assert.equal(renderFramesFromBarOne({ firstBar: 2, bars: 1, samplesPerBar: 1000, songBars: 30 }), 2000 + PAD_FRAMES);
  assert.equal(renderFramesFromBarOne({ firstBar: 1, bars: 3, samplesPerBar: 1000, songBars: 3 }), 3000);
  assert.equal(renderFramesFromBarOne({ firstBar: 1, bars: 3, samplesPerBar: 1000 }), 3000 + PAD_FRAMES);
});
