import test from 'node:test';
import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
import { chorusAudio } from '../clientside-chorus.mjs';
import { sameSamples } from './sample-compare.mjs';

test('chorus uses a modulated delayed wet signal and respects dry mix and bypass', async () => {
  const audio = { sampleRate: 1000, channels: [Float32Array.of(1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)] };
  const dry = await chorusAudio(audio, { mix: '0%' }, new AbortController().signal);
  sameSamples([...dry.channels[0]], [...audio.channels[0]]);
  const wet = await chorusAudio(audio, { depth: '1 ms', period: '100 ms', mix: '100%' }, new AbortController().signal);
  assert.ok(wet.channels[0].some((value, index) => index > 0 && value !== 0));
  assert.equal(await chorusAudio(audio, { enabled: 'off' }, new AbortController().signal), audio);
});

test('chorus checks cancellation before processing', async () => {
  const controller = new AbortController(); controller.abort();
  await assert.rejects(() => chorusAudio({ sampleRate: 1000, channels: [new Float32Array(10)] }, {}, controller.signal), { name: 'AbortError' });
});

// ---- chorus 2.0: the same places and levels as tests/Ample.Engine.Tests/ChorusTwoTests.cs ----
const sectionSpecs = JSON.parse(readFileSync(new URL('../../../spec/templates/chorus.json', import.meta.url), 'utf8')).sections;
const impulse = () => Array.from({ length: 2 }, () => Float32Array.from({ length: 16000 }, (_, i) => (i === 0 ? 10000 / 32768 : 0)));
const run = (params) => chorusAudio({ sampleRate: 8000, channels: impulse() }, { depth: '0 ms', mix: '100 %', ...params }, undefined, 120, 1, { specs: sectionSpecs });
const hits = (channel) => [...channel].map((v, i) => [i, Math.round(v * 32768)]).filter(([, v]) => v !== 0);

test('chorus 2.0: one copy with no depth is a delay, dry is its own level, feedback goes round again', async () => {
  assert.deepEqual(hits((await run({ $sections: 'voices { delay 10 ms  dry 0 % }' })).channels[0]), [[80, 10000]]);
  assert.deepEqual(hits((await run({ $sections: 'voices { delay 10 ms  dry 50 % }' })).channels[0]), [[0, 5000], [80, 10000]]);
  const fed = hits((await run({ $sections: 'voices { delay 10 ms  dry 0 % }\nfeedback { amount 50 % }' })).channels[0]).slice(0, 4);
  assert.deepEqual(fed, [[80, 10000], [160, 5000], [240, 2500], [320, 1250]]);
});

test('chorus 2.0: copies move around the delay and spread puts them on the sides', async () => {
  const body = 'voices { count 2  delay 10 ms  dry 0 % }\nlfo { rate 1 Hz  shape square }\n';
  const together = await run({ depth: '2 ms', $sections: `${body}stereo { spread 0 %  phase 0 deg }` });
  assert.deepEqual(hits(together.channels[0]), [[64, 5000], [96, 5000]]);
  const apart = await run({ depth: '2 ms', $sections: `${body}stereo { spread 100 %  phase 0 deg }` });
  assert.deepEqual(hits(apart.channels[0]), [[96, 10000]]);
  assert.deepEqual(hits(apart.channels[1]), [[64, 10000]]);
});

test('chorus 2.0: Hz, a note value and the period are one movement; the random shape repeats', async () => {
  const body = 'voices { count 3 }\n';
  const period = await run({ depth: '3 ms', period: '500 ms', $sections: `${body}lfo { shape sine }` });
  const hz = await run({ depth: '3 ms', $sections: `${body}lfo { rate 2 Hz  shape sine }` });
  const synced = await run({ depth: '3 ms', $sections: `${body}lfo { rate 1/4  shape sine }` });
  sameSamples([...period.channels[0]], [...hz.channels[0]]);
  sameSamples([...hz.channels[0]], [...synced.channels[0]]);
  const random = () => run({ depth: '3 ms', $sections: 'voices { count 2 }\nlfo { rate 5 Hz  shape random }' });
  sameSamples([...(await random()).channels[1]], [...(await random()).channels[1]]);
});

test('chorus 2.0: a speed outside 0.01 to 20 Hz and a count with a fraction are refused', async () => {
  await assert.rejects(run({ $sections: 'lfo { rate 40 Hz }' }), /outside 0.01 to 20 Hz/);
  await assert.rejects(run({ $sections: 'voices { count 2.5 }' }), /whole number/);
});

test('chorus: a depth outside the range is refused as the build does (AMP5351), not clamped', async () => {
  const audio = { sampleRate: 1000, channels: [new Float32Array(64)] };
  await assert.rejects(() => chorusAudio(audio, { depth: '20 ms' }, undefined), { code: 'AMP5351', message: /depth 20 ms is outside 1 to 15 without sections \(version 2\.0\)/ });
  await assert.rejects(() => chorusAudio(audio, { depth: '0 ms' }, undefined), { code: 'AMP5351' });
  await chorusAudio(audio, { depth: '15 ms' }, undefined);
  await chorusAudio(audio, { depth: '20 ms', $sections: 'voices { count 2 }' }, undefined, 120, 1, { specs: sectionSpecs });
  await assert.rejects(() => chorusAudio(audio, { depth: '31 ms', $sections: 'voices { count 2 }' }, undefined, 120, 1, { specs: sectionSpecs }),
    { code: 'AMP5351', message: /depth 31 ms is outside 0 to 30 \(version 2\.0\)/ });
});
