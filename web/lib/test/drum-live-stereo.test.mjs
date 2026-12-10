import test from 'node:test';
import assert from 'node:assert/strict';
import { kitHits, renderKitChannels } from '../drum-kits.mjs';
import { hitAudio } from '../drum-core.mjs';
import { deviationDb } from '../dsp-conformance.mjs';

const RATE = 22050, LIVE_LIMIT_DB = -100;
const params = (pattern) => ({ tempo: 120, pattern: `"${pattern}"` });
const args = (pattern, bars = 2) => ({ kit: 'ample-circuit', params: params(pattern), seed: '777', sampleRate: RATE, firstBar: 1, bars, activeBars: Array.from({ length: bars }, (_, k) => 1 + k) });

// what the live chain does with the hits: every hit is started at its time as a buffer of one or two channels, and the buffers add up
function liveBuffer(plan, channels) {
  const out = Array.from({ length: channels }, () => new Float32Array(plan.total));
  for (const hit of plan.hits) {
    const sides = [hitAudio(hit.samples), hit.right ? hitAudio(hit.right) : null];
    for (let c = 0; c < channels; c++) {
      const side = c === 1 && sides[1] ? sides[1] : sides[0];
      for (let i = 0; i < side.length && hit.start + i < plan.total; i++) if (hit.start + i >= 0) out[c][hit.start + i] += side[i];
    }
  }
  return out;
}

test('the live hits of a panned take are two channels that match the take of the server', () => {
  const pattern = 'kick:x...x...@p-30 snare:....x...@p25 hat:x.x.x.x.x.x.x.x.@p10,l-3 clap:..x.....';
  const plan = kitHits(args(pattern)), take = renderKitChannels(args(pattern));
  assert.equal(take.length, 2);
  assert.ok(plan.hits.every((h) => h.right), 'every hit has a right side when a voice is panned');
  const live = liveBuffer(plan, 2);
  for (let c = 0; c < 2; c++) {
    const dB = deviationDb([hitAudio(take[c])], [live[c]], RATE, 0);
    assert.ok(dB <= LIVE_LIMIT_DB, `channel ${c}: ${dB.toFixed(1)} dB from the take (limit ${LIVE_LIMIT_DB})`);
  }
  assert.notDeepEqual(live[0], live[1], 'left and right differ');
});

test('an unpanned take stays one channel in the live chain', () => {
  const pattern = 'kick:x...x... snare:....x... hat:x.x.x.x.';
  const plan = kitHits(args(pattern)), take = renderKitChannels(args(pattern));
  assert.equal(take.length, 1);
  assert.ok(plan.hits.every((h) => h.right === undefined));
  const live = liveBuffer(plan, 1);
  assert.ok(deviationDb([hitAudio(take[0])], [live[0]], RATE, 0) <= LIVE_LIMIT_DB);
});
