import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { gateAudio } from '../clientside-gate.mjs';
import { gateReduction, gateGain } from '../clientside-gate-two.mjs';

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/gate.json', import.meta.url), 'utf8')).sections;
const base = { threshold: '-30 dB', attack: '2 ms', hold: '10 ms', release: '20 ms' };
const two = (channels, params, key = null) => gateAudio({ sampleRate: 8000, channels }, { ...base, ...params }, undefined, key, 120, 1, { specs });
// 200 Hz sine: loud for 4000 frames, quiet for 4000, loud again
const phrase = (loud, quiet) => Float32Array.from({ length: 12000 }, (_, i) => (Math.floor(i / 4000) === 1 ? quiet : loud) * Math.sin(2 * Math.PI * 200 * i / 8000));
const peak = (x, from, to) => x.slice(from, to).reduce((m, v) => Math.max(m, Math.abs(v)), 0);

test('range 80 closes the gate, a smaller range turns the sound down by that much', async () => {
  const closed = await two([phrase(0.4, 0.003)], { $sections: 'curve { range 80 dB }' });
  assert.equal(peak(closed.channels[0], 4600, 7900), 0);
  assert.ok(Math.abs(peak(closed.channels[0], 1000, 3900) - 0.4) < 0.002);
  const twelve = await two([phrase(0.4, 0.01)], { $sections: 'curve { range 12 dB }' });
  assert.ok(Math.abs(peak(twelve.channels[0], 5000, 7900) - 0.01 * Math.pow(10, -12 / 20)) < 0.0005);
});

test('hysteresis keeps the gate open for a hovering sound', async () => {
  const body = (h) => `curve { hysteresis ${h} dB }`, params = { threshold: '-12 dB', hold: '0 ms' };
  assert.equal(peak((await two([phrase(0.4, 0.15)], { ...params, $sections: body(0) })).channels[0], 5000, 7900), 0);
  assert.ok(peak((await two([phrase(0.4, 0.15)], { ...params, $sections: body(10) })).channels[0], 5000, 7900) > 0.14);
});

test('the look-ahead opens early, a key opens the gate, mix zero is the input, the reduction output', async () => {
  const input = new Float32Array(8000);
  for (let i = 3000; i < 5000; i++) input[i] = 0.3 * Math.sin(2 * Math.PI * 200 * i / 8000);
  const slow = { attack: '20 ms', hold: '0 ms', release: '5 ms', threshold: '-30 dB' };
  const plain = await two([input], { ...slow, $sections: 'curve { range 80 dB }' });
  const ahead = await two([input], { ...slow, $sections: 'detector { lookahead 20 ms }' });
  assert.ok(peak(ahead.channels[0], 3000, 3040) > 3 * peak(plain.channels[0], 3000, 3040));
  const quiet = new Float32Array(4000).fill(0.01), keyed = await two([quiet], { $sections: 'curve { range 80 dB }' }, { sampleRate: 8000, channels: [new Float32Array(4000).fill(0.5)] });
  assert.ok(keyed.channels[0][3000] > 0.0099);
  const own = phrase(0.4, 0.003), same = await two([own], { $sections: 'output { mix 0 % }' });
  assert.ok(same.channels[0].every((v, i) => Math.abs(v - own[i]) < 1e-7));
  const red = await two([phrase(0.4, 0.003)], { $sections: 'curve { range 24 dB }' });
  assert.equal(red.reduction[200], 0);
  assert.ok(Math.abs(red.reduction[700] - 24000) < 50);
});

test('the transfer function and the old ranges', async () => {
  assert.equal(gateReduction(-10, -30, 4, 0, 80), 0);
  assert.ok(Math.abs(gateReduction(-40, -30, 4, 0, 80) - 30) < 1e-9);
  assert.ok(Math.abs(gateReduction(-30, -30, 4, 8, 80) - 3) < 1e-9);
  assert.equal(gateGain(80), 0);
  const quiet = new Float32Array(100);
  await assert.rejects(() => gateAudio({ sampleRate: 8000, channels: [quiet] }, { attack: '0 ms' }), /outside/);
  await assert.rejects(() => gateAudio({ sampleRate: 8000, channels: [quiet] }, { hold: '2000 ms' }), /outside/);
  // a curve on the flat threshold follows per sample (curves step 8), also without sections
  assert.equal((await gateAudio({ sampleRate: 8000, channels: [quiet] }, { threshold: 'auto(1:-30, 2:-30)' })).channels[0].length, 100);
  assert.equal((await gateAudio({ sampleRate: 8000, channels: [quiet] }, { attack: '5 ms', hold: '80 ms', release: '150 ms' })).channels[0].length, 100);
});
