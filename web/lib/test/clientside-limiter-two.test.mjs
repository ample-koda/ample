import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { limiterAudio } from '../clientside-limiter.mjs';
import { truePeakLevels } from '../true-peak.mjs';

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/limiter.json', import.meta.url), 'utf8')).sections;
const two = (channels, params, key = null) => limiterAudio({ sampleRate: 8000, channels }, { ceiling: '-6 dB', release: '100 ms', lookahead: '5 ms', ...params }, undefined, key, 120, 1, { specs });
const noise = (seed, amplitude, length = 6000) => {
  let state = seed >>> 0;
  return Float32Array.from({ length }, (_, i) => {
    state = (Math.imul(state, 1664525) + 1013904223) >>> 0;
    return ((state >>> 16) / 32768 - 1) * amplitude * (0.25 + 0.75 * (Math.floor(i / 700) % 2));
  });
};
const ceilingOf = (db) => Math.floor(32767 * Math.pow(10, db / 20)) / 32768;
const peak = (x) => x.reduce((m, v) => Math.max(m, Math.abs(v)), 0);

test('the ceiling holds in every setting of the sections', async () => {
  const bodies = ['input { gain 18 dB }', 'input { gain 12 dB }\ntime { attack 0 ms }', 'curve { knee 12 dB }\ntime { hold 30 ms  curve fast  auto-release on }',
    'input { gain 30 dB }\ndetector { link 0 % }\ntime { curve slow }', 'input { gain 14 dB }\ndetector { true-peak on  oversample 8 }\nclip { amount 60 %  shape sine }'];
  for (const body of bodies) {
    const out = await two([noise(3, 0.9), noise(9, 0.8)], { $sections: body });
    assert.ok(peak(out.channels[0]) <= ceilingOf(-6) + 1e-6 && peak(out.channels[1]) <= ceilingOf(-6) + 1e-6, body);
    assert.ok(peak(out.channels[0]) > ceilingOf(-6) * 0.5, body);
  }
});

test('gain in, auto gain, mix zero and the reduction output', async () => {
  const dc = (v, n = 4000) => new Float32Array(n).fill(v);
  assert.ok(Math.abs((await two([dc(0.06)], { ceiling: '0 dB', $sections: 'input { gain 12 dB }' })).channels[0][3000] - 0.06 * Math.pow(10, 0.6)) < 1e-4);
  assert.ok(Math.abs((await two([dc(0.06)], { ceiling: '0 dB', $sections: 'input { gain 12 dB }\noutput { auto-gain on }' })).channels[0][3000] - 0.06) < 1e-4);
  const input = noise(7, 0.9), same = await two([input], { ceiling: '-20 dB', $sections: 'output { mix 0 % }' });
  assert.ok(same.channels[0].every((v, i) => Math.abs(v - input[i]) < 1e-7));
  const loud = await two([dc(0.98, 8000)], { $sections: 'time { attack 5 ms }' }), expected = 20 * Math.log10(0.98 / ceilingOf(-6)) * 1000;
  assert.ok(Math.abs(loud.reduction[loud.reduction.length - 200] - expected) < 120, `${loud.reduction[loud.reduction.length - 200]} against ${expected}`);
});

test('true-peak holds the ceiling between the samples and the finder reads a known wave', async () => {
  const sine = Float32Array.from({ length: 6000 }, (_, i) => 0.9 * Math.sin(Math.PI / 2 * i + Math.PI / 4));
  const between = (x) => truePeakLevels(Float64Array.from(x.slice(1000)), 8).reduce((m, v) => Math.max(m, v), 0), ceiling = ceilingOf(-6);
  assert.ok(between((await two([sine], { $sections: 'detector { true-peak off }' })).channels[0]) > ceiling * 1.3);
  assert.ok(between((await two([sine], { $sections: 'detector { true-peak on  oversample 4 }' })).channels[0]) <= ceiling * 1.02);
  const wave = Float64Array.from({ length: 200 }, (_, i) => 0.3 * Math.sin(Math.PI / 2 * i + Math.PI / 4));
  for (const factor of [2, 4, 8]) { const m = truePeakLevels(wave, factor).slice(20, 170).reduce((a, v) => Math.max(a, v), 0); assert.ok(m > 0.297 && m < 0.303, `${factor}: ${m}`); }
  assert.throws(() => truePeakLevels(wave, 3), RangeError);
});

test('a key drives the limiter; without sections the old ranges hold', async () => {
  const quiet = new Float32Array(4000).fill(0.12), loud = new Float32Array(4000).fill(0.9);
  const keyed = await two([quiet], { ceiling: '-12 dB', $sections: 'input { gain 0 dB }' }, { sampleRate: 8000, channels: [loud] });
  assert.ok(keyed.channels[0][3000] < 0.12 * 0.3);
  await assert.rejects(() => limiterAudio({ sampleRate: 8000, channels: [quiet] }, { lookahead: '0 ms' }), /outside/);
  await assert.rejects(() => limiterAudio({ sampleRate: 8000, channels: [quiet] }, { release: '2000 ms' }), /outside/);
  assert.ok((await limiterAudio({ sampleRate: 8000, channels: [quiet] }, { lookahead: '5 ms', release: '100 ms' })).channels[0].length === 4000);
});

test('a ceiling outside -24 to 0 dB is refused with sections, as the server does', async () => {
  const dc = new Float32Array(4000).fill(0.06);
  for (const ceiling of ['3 dB', '-30 dB']) await assert.rejects(() => two([dc], { ceiling, $sections: 'input { gain 0 dB }' }), /ceiling .* is outside -24 to 0/);
  for (const ceiling of ['-24 dB', '0 dB']) assert.equal((await two([dc], { ceiling, $sections: 'input { gain 0 dB }' })).channels[0].length, 4000);
});
