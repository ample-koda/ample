import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { CASE_INPUTS, CONFORMANCE_PARAMS, OFFLINE_REFERENCES } from '../dsp-references.mjs';
import { OFFLINE_LIMITS_DB } from '../dsp-conformance.mjs';

// the vector cases of the bus and mixer fader (#2174): the generator wires the signal to lane 1, and the offline reference is the browser mix with the fader
test('the bus and mixer cases are wired to the first lane and have a limit', () => {
  assert.deepEqual(CASE_INPUTS, { bus: 'audio1', mixer: 'audio1' });
  const generator = readFileSync(new URL('../../../tools/gen-dsp-vectors.mjs', import.meta.url), 'utf8');
  assert.match(generator, /from src\.audio -> \$\{CASE_INPUTS\[type\] \?\? 'audio'\}/);
  for (const key of ['bus~fader-nectar', 'bus~fader-fixed', 'mixer~fader-fixed', 'mixer~fader-linear']) {
    assert.ok(CONFORMANCE_PARAMS[key], key);
    assert.equal(typeof OFFLINE_LIMITS_DB[key], 'number', key);
  }
});

test('the offline reference of a bus and a mixer applies the gain and the fader as the build', async () => {
  const rate = 44100, flat = { sampleRate: rate, channels: [new Float32Array(rate).fill(8000 / 32768), new Float32Array(rate).fill(8000 / 32768)] };
  const int = (v) => Math.floor(v * 32768 + 1e-9);
  // 42.19 % nectar is 5735 in Q15: 8000 * 5735 / 32768 = 1400.1
  assert.equal(int((await OFFLINE_REFERENCES.mixer(flat, { fader: '42.19 %', 'fader-curve': 'nectar' }, 120, 1)).channels[0][100]), 1400);
  // bus -6 dB (16423) times 75 % linear (24576): 12317, 8000 * 12317 / 32768 = 3007.1
  assert.equal(int((await OFFLINE_REFERENCES.bus(flat, { gain: '-6', fader: '75 %' }, 120, 1)).channels[0][100]), 3007);
  // a moving fader is read on the song's bars (120 bpm at 44.1 kHz: 88200 frames a bar): auto(1:100, 2:0) at frame 22050 is knob 7500, 24576
  assert.equal(int((await OFFLINE_REFERENCES.mixer(flat, { fader: 'auto(1:100, 2:0)' }, 120, 1)).channels[1][22050]), 6000);
});
