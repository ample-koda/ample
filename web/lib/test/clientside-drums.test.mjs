import assert from 'node:assert/strict';
import test from 'node:test';
import { builtinDrumSongSupported, kitOf, liveDrumSongSupported, drumWorkingSetBytes, renderBuiltinDrumChannels } from '../clientside-drums.mjs';

const self = globalThis.self = { postMessage: (message) => { self.message = message; } };
await import('../clientside-drums-worker.js');

function render(params, seed = '17', activeBars = [1]) {
  self.onmessage({ data: { params, seed, sampleRate: 8000, firstBar: 1, bars: 1, activeBars } });
  return self.message.error ? self.message : new Float32Array(self.message.channels[0]);
}

test('built-in drum patterns are rendered locally from the exact seeded integer synthesis', () => {
  const common = { kit: 'builtin', pattern: 'beat-A', song: '', patterns: '', tempo: 120 };
  const a = render(common), again = render(common), b = render({ ...common, pattern: 'beat-B' });
  assert.deepEqual(a, again);
  assert.notDeepEqual(a, b);
  assert.ok(Math.max(...a) > 0.5);
});

test('built-in drum song sequencing maps the main pattern and validates unsupported named grids', () => {
  const common = { kit: 'builtin', pattern: 'beat-A', song: 'beat-B pattern', patterns: '', tempo: 120 };
  assert.equal(builtinDrumSongSupported(common), true);
  assert.equal(builtinDrumSongSupported({ ...common, kit: 'ample-legacy-v0.1.32' }), true);
  // no kit is ample-circuit; the kits made of voices, a sample pack, a project sample folder and an .sfz of the project play in the browser
  assert.equal(builtinDrumSongSupported({ ...common, kit: undefined }), true);
  for (const kit of ['ample-circuit', '808', '909', 'chip']) assert.equal(builtinDrumSongSupported({ ...common, kit }), true);
  for (const kit of ['pack:big-rusty', 'samples/mykit', 'pack:free/other/kit']) assert.equal(builtinDrumSongSupported({ ...common, kit }), true);
  assert.equal(builtinDrumSongSupported({ ...common, kit: 'drums/mine.ampledrum' }), true);
  assert.equal(builtinDrumSongSupported({ ...common, kit: 'samples/kit.sfz' }), true);
  assert.equal(kitOf({ kit: 'pack:free/some/kit.sfz' }), null);   // an .sfz of a pack is built by the server
  assert.equal(kitOf({ kit: 'pack:big-rusty' }), 'pack:free/big-rusty-drums/kit');
  assert.equal(kitOf({ kit: 'kit/tape' }), 'kit/tape');   // a project folder first; the loader falls back to the old sound when there is none
  assert.equal(kitOf({ kit: 'builtin' }), 'legacy');
  // the kit twin plays every feature of the block; a sample folder of the project (set, file, or a folder in map and fallback) is built by the server
  const played = [{ humanize: '10' }, { swing: '30 %' }, { choke: 'open:hat' }, { map: 'snare:808/snare' }, { fallback: '909' }, { seed: '3' }, { steps: '12' }, { patterns: 'a=kick:x...' }];
  for (const extra of played) assert.equal(builtinDrumSongSupported({ ...common, kit: '808', ...extra }), true);
  assert.equal(builtinDrumSongSupported({ ...common, kit: '808', file: 'x.wav' }), false);
  for (const extra of [{ map: 'snare:samples/mykit/snare' }, { fallback: 'samples/mykit' }]) assert.equal(builtinDrumSongSupported({ ...common, kit: '808', ...extra }), true);
  assert.equal(builtinDrumSongSupported({ ...common, kit: '808', humanize: '0' }), true);
  // the live chain plays the legacy sound only
  assert.equal(liveDrumSongSupported({ ...common, kit: '808' }), false);
  assert.equal(liveDrumSongSupported(common), true);
  assert.equal(builtinDrumSongSupported({ ...common, song: 'verse' }), false);
  assert.equal(builtinDrumSongSupported({ ...common, patterns: 'verse=kick:x...' }), false);
  // a grid in the pattern, or another number of steps in a bar, is rendered by the server (the built-in sound reads grids and steps there)
  assert.equal(builtinDrumSongSupported({ ...common, pattern: 'kick:x...x...' }), false);
  assert.equal(builtinDrumSongSupported({ ...common, steps: '8' }), false);
  assert.equal(builtinDrumSongSupported({ ...common, steps: '16' }), true);
  const output = render(common, '17', [1]);
  assert.ok(Math.max(...output.slice(3000, 4500)) > 0.5);
});

test('built-in drum buffers retain bounded working-set accounting', () => {
  assert.equal(drumWorkingSetBytes(100), 600);
});

test('built-in drum preview cancellation terminates its worker', async () => {
  const original = globalThis.Worker;
  class PendingWorker {
    static instance;
    constructor() { PendingWorker.instance = this; }
    postMessage() {}
    terminate() { this.terminated = true; }
  }
  globalThis.Worker = PendingWorker;
  try {
    const controller = new AbortController();
    const pending = renderBuiltinDrumChannels({ kit: 'builtin', tempo: 120 }, '17', 44100, 1, 1, [1], controller.signal);
    controller.abort();
    await assert.rejects(pending, { name: 'AbortError' });
    assert.equal(PendingWorker.instance.terminated, true);
  } finally { globalThis.Worker = original; }
});

test('the worker plays a built-in kit with the kit twin: no kit is ample-circuit and each kit sounds different', () => {
  const common = { pattern: 'beat-A', song: '', patterns: '', tempo: 120 };
  const circuit = render(common), named = render({ ...common, kit: 'ample-circuit' }), eight = render({ ...common, kit: '808' }), legacy = render({ ...common, kit: 'builtin' });
  assert.deepEqual(circuit, named);
  assert.notDeepEqual(circuit, eight);
  assert.notDeepEqual(circuit, legacy);
  assert.ok(Math.max(...eight) > 0.05);
});
