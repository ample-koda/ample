// Curves group 4 in the browser twins (CurvesGroupFourTests in the build): flanger feedback, de-esser threshold and ratio and compressor knee follow a
// curve per sample. Two bars of 2 s at 16 kHz (tempo 120). auto(1:a, 2:a, 3:b) holds a through bar 1; a curve that holds the default is the parameter left out.
import assert from 'node:assert/strict';
import test from 'node:test';
import { flangerAudio } from '../clientside-flanger.mjs';
import { deesserAudio } from '../clientside-deesser.mjs';
import { compressorAudio } from '../clientside-compressor.mjs';

const rate = 16000, bar = 2 * rate;
const input = () => {
  const x = new Float32Array(2 * bar);
  for (let i = 0; i < x.length; i++) {
    x[i] = (9000 * (((i * 220 / rate) % 1) - 0.5) + 6000 * Math.abs(Math.sin(Math.PI * i / (rate / 4))) * Math.sin(2 * Math.PI * 7000 * i / rate)) / 32768;
  }
  return { sampleRate: rate, channels: [x] };
};
const part = (a, from, count) => Array.from(a.subarray(from, from + count));
// Compares sample by sample and reports the first difference only: a deepEqual diff of whole takes takes gigabytes.
const same = (actual, expected, what) => {
  assert.equal(actual.length, expected.length, `${what}: length`);
  const at = actual.findIndex((v, i) => v !== expected[i]);
  assert.equal(at, -1, `${what}: first difference at sample ${at} (${actual[at]} vs ${expected[at]})`);
};
const timing = { tempo: 120, beatsPerBar: 4, firstBar: 1 };
const run = {
  flanger: async (params) => (await flangerAudio(input(), params, null, 120, 1)).channels[0],
  deesser: async (params) => (await deesserAudio(input(), params, null, timing)).channels[0],
  compressor: async (params) => (await compressorAudio(input(), params, null, null, null, 120, 1)).channels[0],
};

for (const [type, name, fallback, first, last, base] of [
  ['flanger', 'feedback', '50', '0', '80', {}],
  ['deesser', 'threshold', '-30', '-30', '0', {}],
  ['deesser', 'ratio', '4', '4', '20', {}],
  ['compressor', 'knee', '6', '0', '24', { threshold: '-10 dB', ratio: '8', reduction: 'db' }],
]) {
  test(`a ${type} ${name} curve follows per sample`, async () => {
    const r = run[type];
    const fixedFallback = await r({ ...base, [name]: fallback });
    same(await r({ ...base, [name]: `auto(1:${fallback}, 3:${fallback})` }), fixedFallback, `${name} default as a curve`);
    const curved = await r({ ...base, [name]: `auto(1:${first}, 2:${first}, 3:${last})` }), atFirst = await r({ ...base, [name]: first });
    same(part(curved, 0, bar), part(atFirst, 0, bar), `${name} bar 1`);
    assert.notDeepEqual(part(curved, bar + bar / 2, bar / 2), part(atFirst, bar + bar / 2, bar / 2));
  });
}

test('a knee curve that stays at 0 is the plain compressor', async () => {
  const base = { threshold: '-30 dB', ratio: '8' };
  same(await run.compressor({ ...base, knee: 'auto(1:0, 3:0)' }), await run.compressor(base), 'knee default as a curve');
});
