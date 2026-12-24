import test from 'node:test';
import assert from 'node:assert/strict';
import { loadVectors, offlineDeviations, OFFLINE_LIMITS_DB, serverChannels, quantizedInput, deviationDb } from '../dsp-conformance.mjs';
import { CONFORMANCE_PARAMS } from '../dsp-references.mjs';
import { sameSamples } from './sample-compare.mjs';

const vectors = loadVectors();

test('every block that is checked has a vector made by the server, with the same parameters', () => {
  for (const [type, params] of Object.entries(CONFORMANCE_PARAMS)) {
    assert.ok(vectors.cases[type], `${type} has no vector (run node tools/gen-dsp-vectors.mjs)`);
    assert.deepEqual(vectors.cases[type].params, params, `${type}: the vector was made with other parameters`);
    assert.equal(serverChannels(vectors.cases[type])[0].length, vectors.cases[type].frames);
  }
});

test('the offline JS port stays as close to the server as it is now', async () => {
  const deviations = await offlineDeviations(vectors);
  const worse = Object.entries(deviations).filter(([type, db]) => !(db <= OFFLINE_LIMITS_DB[type])).map(([type, db]) => `${type} ${db.toFixed(1)} dB (limit ${OFFLINE_LIMITS_DB[type]})`);
  assert.deepEqual(worse, []);
  assert.deepEqual(Object.keys(OFFLINE_LIMITS_DB).sort(), Object.keys(CONFORMANCE_PARAMS).sort());
});

test('the distance measure is zero-ish for the same signal and large for silence', () => {
  const input = quantizedInput();
  assert.ok(deviationDb(input.channels, input.channels, input.sampleRate) <= -150);
  assert.ok(deviationDb(input.channels, input.channels.map((c) => new Float32Array(c.length)), input.sampleRate) >= -1);
  // a silent server (a block that is off): silence matches it, any sound does not
  const silence = input.channels.map((c) => new Float32Array(c.length));
  assert.ok(deviationDb(silence, silence, input.sampleRate) <= -150);
  assert.ok(!(deviationDb(silence, input.channels, input.sampleRate) <= 0));
});

test('the vectors were made with the current engine sources (else: node tools/vectors-sync.mjs)', async (t) => {
  const { engineHash, isPrivateTree, staleness } = await import('../../../tools/vectors-sync.mjs');
  const stale = staleness(vectors.engineHash, engineHash(), { pendingOk: true, privateTree: isPrivateTree() });
  if (stale && !stale.fails) { t.skip(stale.text); return; }
  assert.equal(stale, null, stale?.text);
});

test('every reference gets the take the build hands over: the signal and silence to the end of the bar, cut back to the vector', async () => {
  const { buildTake } = await import('../dsp-conformance.mjs');
  const { OFFLINE_REFERENCES } = await import('../dsp-references.mjs');
  const input = quantizedInput(), take = buildTake(input, 120);
  // 120 bpm at 44.1 kHz: a bar of 4 * 60 * 44100 / 120 = 88200 frames, the 0.4 s (17640) first and silence after it
  assert.equal(take.channels[0].length, 88200);
  sameSamples(take.channels[1].subarray(0, input.channels[1].length), input.channels[1]);
  assert.ok(take.channels.every((c) => c.subarray(input.channels[0].length).every((v) => v === 0)));
  // the deviations feed every case through it: a reference that echoes its input, measured against the signal itself
  // (chop is an offline reference only: no parity reference comes first)
  const seen = [], chop = OFFLINE_REFERENCES.chop;
  OFFLINE_REFERENCES.chop = (audio) => { seen.push(audio.channels[0].length); return audio; };
  try {
    const channels = input.channels.map((c) => Buffer.from(Int16Array.from(c, (v) => Math.round(v * 32768)).buffer).toString('base64'));
    const out = await offlineDeviations({ cases: { chop: { params: {}, tempo: 120, sampleRate: input.sampleRate, channels } } });
    assert.deepEqual(seen, [88200]);
    assert.ok(out.chop <= -150);
  } finally { OFFLINE_REFERENCES.chop = chop; }
});
