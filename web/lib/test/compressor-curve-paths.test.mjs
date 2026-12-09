// Curves on ratio, attack, release and makeup reach the law path of the compressor in the browser twin (reduction db, mode nectar, with and without a key),
// as in the build (CompressorCurvePathsTests). Two bars of 2 s at 16 kHz (tempo 120).
import assert from 'node:assert/strict';
import test from 'node:test';
import { compressorAudio } from '../clientside-compressor.mjs';

const rate = 16000, bar = 2 * rate;
const signal = (hz, swell) => {
  const x = new Float32Array(2 * bar);
  for (let i = 0; i < x.length; i++) x[i] = 14000 * Math.abs(Math.sin(Math.PI * i / (rate * swell))) * Math.sin(2 * Math.PI * hz * i / rate) / 32768;
  return { sampleRate: rate, channels: [x] };
};
const part = (a, from, count) => Array.from(a.subarray(from, from + count));
// Compares sample by sample and reports the first difference only: a deepEqual diff of whole takes takes gigabytes.
const same = (actual, expected, what) => {
  assert.equal(actual.length, expected.length, `${what}: length`);
  const at = actual.findIndex((v, i) => v !== expected[i]);
  assert.equal(at, -1, `${what}: first difference at sample ${at} (${actual[at]} vs ${expected[at]})`);
};
const run = async (params, keyed) => (await compressorAudio(signal(220, 0.25), params, keyed ? signal(90, 0.4) : null, null, null, 120, 1)).channels[0];

const paths = [
  ['reduction db', { threshold: '-20 dB', reduction: 'db' }, false],
  ['mode nectar', { threshold: '-20 dB', mode: 'nectar' }, false],
  ['key input with reduction db', { threshold: '-20 dB', reduction: 'db' }, true],
];
const parameters = [['ratio', '4', '2', '20'], ['attack', '10', '1', '200'], ['release', '120', '20', '1000'], ['makeup', '0', '0', '12']];

// a steady half-scale input (and key), 1 ms attack, 10 ms release: settled long before the middle of bar 2, where auto(1:4, 2:4, 3:8) is a ratio of 6
// and auto(1:0, 2:0, 3:12) a makeup of 6 dB (the levels worked out by hand, as CompressorCurvePathsTests)
const half = 16384 / 32768, middle = bar + bar / 2, limit = 0.1;
const steady = () => ({ sampleRate: rate, channels: [new Float32Array(2 * bar).fill(half)] });
const settled = async (params, keyed) =>
  (await compressorAudio(steady(), { attack: '1 ms', release: '10 ms', threshold: '-20 dB', ...params }, keyed ? steady() : null, null, null, 120, 1)).channels[0][middle];
const near = (expected, actual, what) => assert.ok(Math.abs(expected - actual) * 32768 <= 3, `${what}: expected ${expected * 32768}, got ${actual * 32768}`);

test('a ratio curve on the plain law with a key gives the level worked out by hand', async () => {
  near(limit + (half - limit) / 6, await settled({ ratio: 'auto(1:4, 2:4, 3:8)' }, true), 'key input, ratio 6');
});

test('a ratio curve on reduction db gives the level worked out by hand, with and without a key', async () => {
  const over = 20 * Math.log10(0.5) + 20, expected = half * 10 ** (-over * (1 - 1 / 6) / 20);
  near(expected, await settled({ reduction: 'db', ratio: 'auto(1:4, 2:4, 3:8)' }, false), 'reduction db, ratio 6');
  near(expected, await settled({ reduction: 'db', ratio: 'auto(1:4, 2:4, 3:8)' }, true), 'key input with reduction db, ratio 6');
});

test('a makeup curve on mode nectar gives the level worked out by hand', async () => {
  const plain = await settled({ mode: 'nectar' }, false), curved = await settled({ mode: 'nectar', makeup: 'auto(1:0, 2:0, 3:12)' }, false);
  near(plain * 10 ** (6 / 20), curved, 'mode nectar, makeup 6 dB');
});

for (const [path, base, keyed] of paths) {
  for (const [name, fallback, first, last] of parameters) {
    test(`a ${name} curve reaches the ${path} path`, async () => {
      same(await run({ ...base, [name]: `auto(1:${fallback}, 3:${fallback})` }, keyed), await run(base, keyed), `${name} default as a curve`);
      const curved = await run({ ...base, [name]: `auto(1:${first}, 2:${first}, 3:${last})` }, keyed), atFirst = await run({ ...base, [name]: first }, keyed);
      same(part(curved, 0, bar), part(atFirst, 0, bar), `${name} bar 1`);
      assert.ok(part(curved, bar + bar / 2, bar / 2).some((v, i) => v !== atFirst[bar + bar / 2 + i]), `the ${name} curve moves in bar 2`);
    });
  }
}
