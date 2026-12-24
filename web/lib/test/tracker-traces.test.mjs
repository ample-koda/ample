// The ticks that libopenmpt made of the cases (tools/tracker-oracle/run.mjs --write), next to those of the engine. The traces are in the repository, so this
// needs no other player. Until the oracle has run for the first time there are none, and the test says so.
import test from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readFileSync } from 'node:fs';
import { brotliDecompressSync } from 'node:zlib';
import { TrackerPlayer, trackerFormats } from '../tracker/index.mjs';
import { TRACE_RATE, ownTrace, parseTrace, traceProblem, voiceDifference } from './tracker-trace-compare.mjs';
import { corpusJson } from './tracker-fixtures.mjs';
import { optionsOfCase } from './tracker-tracer.mjs';

const folder = new URL('../../../spec-tests/tracker/traces/', import.meta.url), list = new URL('index.json', folder);
const none = existsSync(list) ? false : 'there are no traces yet: tools/tracker-oracle/run.mjs --write makes them';

test('KP-12 the ticks of the other player', { skip: none }, async (t) => {
  const [modules, texts] = ['modules.br', 'traces.br'].map((file) => brotliDecompressSync(readFileSync(new URL(file, folder))));
  let atModule = 0, atTrace = 0;
  for (const { name, ticks, options, ...length } of corpusJson('traces/index.json').traces) {
    const bytes = Uint8Array.from(modules.subarray(atModule, atModule += length.module)), text = texts.subarray(atTrace, atTrace += length.trace);
    await t.test(name, () => {
      const read = trackerFormats.read(bytes), other = parseTrace(text.toString('latin1'));
      assert.ok(read.module);
      assert.equal(other.length, ticks);
      assert.equal(traceProblem(ownTrace(read.module, { ...optionsOfCase({ options }), sampleRate: TRACE_RATE }), other, read.module.channels.length), null);
    });
  }
});

// The two players stand at the same place in the same tick, also at the end of a loop or a sample: nothing of that is allowed for. What is left is an FM voice without
// a channel of the chip, which OpenMPT shows in the middle, and the sides of an Amiga, which it shows at a quarter. A wrong voice of each kind must be found.
test('the compare finds a wrong pan, a wrong place and a voice that should not sound', () => {
  const its = { sample: 1, position: 70.5, hertz: 8363, volume: 0.5, pan: 0.5, cutoff: 127, resonance: 0, flags: 0 };
  const own = { ...its, seconds: 1, loop: 64, fm: false };
  assert.equal(voiceDifference(own, its), '');
  assert.match(voiceDifference({ ...own, flags: 1, position: 57.5 }, its), /flags 1, not 0/, 'a voice that turned round too early');
  assert.match(voiceDifference({ ...own, position: 70.8 }, its), /place/, 'a third of a frame');
  assert.match(voiceDifference({ ...own, volume: 0, position: 71 }, { ...its, volume: 0 }), /place/, 'a silent voice as well');
  assert.equal(voiceDifference({ ...own, fm: true, pan: 0 }, its), '', 'an FM voice without a channel of the chip');
  assert.match(voiceDifference({ ...own, fm: true, pan: 0 }, { ...its, pan: 1 }), /pan/, 'an FM voice at the wrong side');
  assert.match(voiceDifference({ ...own, fm: true, position: 3, loop: 0 }, { ...its, position: 0 }), /place/, 'the place of an FM sample');
  assert.match(voiceDifference({ ...own, pan: 0 }, its), /pan/, 'only an FM voice is let through');
  assert.equal(voiceDifference({ ...own, pan: 0, pan2: 0.25 }, { ...its, pan: 0.25 }), '', 'the left of an Amiga');
  assert.match(voiceDifference({ ...own, pan: 0, pan2: 0.25 }, { ...its, pan: 0.75 }), /pan/, 'the other side of an Amiga');
  const at = (voices) => [{ tick: 0, order: 0, row: 0, speed: 3, tempo: 125, frames: 100, voices }];
  assert.match(traceProblem(at([]), at([{ ...its, channel: 1, position: 256 }]), 4), /channel 1 is silent and must not be/, 'a voice that ended a tick too early');
  assert.match(traceProblem(at([{ ...own, channel: 1 }]), at([]), 4), /channel 1 sounds and must not/);
  assert.match(traceProblem(at([]), at([{ ...its, channel: 1, sample: 0 }]), 4), /silent and must not be/, 'also one without a sample');
});

test('the compare itself finds what is wrong', () => {
  const line = 'T 0 1 0 2 6 125.0000 960\nV 1 0 3 10.5 8363 0.5 0.25 127 0 0\nV 9 1 3 5 100 0.25 0.5 127 0 4\n', other = parseTrace(line);
  assert.equal(other.length, 1);
  assert.equal(other[0].voices[1].owner, 1);
  const own = parseTrace(line);
  for (const voice of own[0].voices) Object.assign(voice, { seconds: 0, loop: 0, fm: false });
  assert.equal(traceProblem(own, other, 4), null);
  assert.equal(voiceDifference({ ...own[0].voices[0], volume: 0.9, pan: 0.9 }, other[0].voices[0], ['volume', 'pan']), '');
  assert.match(voiceDifference({ ...own[0].voices[0], volume: 0.9, hertz: 9 }, other[0].voices[0], ['volume']), /Hz/);
  assert.match(traceProblem([...own, own[0]], other, 4), /2 ticks, not 1/);
  for (const [change, says] of [[{ sample: 4 }, /sample/], [{ volume: 0.51 }, /volume/], [{ pan: 0.26 }, /pan/], [{ hertz: 8364 }, /Hz/], [{ position: 12 }, /place/], [{ flags: 2 }, /flags/]]) {
    assert.match(voiceDifference({ ...own[0].voices[0], ...change }, other[0].voices[0]), says);
  }
  assert.equal(voiceDifference({ ...own[0].voices[0], position: 74.5, loop: 64 }, other[0].voices[0]), '');
  assert.match(traceProblem([{ ...own[0], voices: own[0].voices.slice(0, 1) }], other, 4), /0 voices in the background, not 1/);
  assert.match(traceProblem([{ ...own[0], voices: own[0].voices.slice(1) }], other, 4), /channel 1 is silent/);
  assert.match(traceProblem([{ ...own[0], row: 3 }], other, 4), /row 3, not 2/);
  assert.throws(() => parseTrace('V 1 2 3'));
  assert.ok(TrackerPlayer.engineRevision > 0);
});
