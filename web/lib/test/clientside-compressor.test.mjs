import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { compressorAudio, thresholdLimits } from '../clientside-compressor.mjs';

test('compressor bypasses cleanly and reduces above-threshold levels with linked channels', async () => {
  const left = Float32Array.from({ length: 2000 }, (_, i) => i > 300 && i < 1200 ? 0.8 : 0.05), right = Float32Array.from(left, (value) => value * 0.5);
  const audio = { sampleRate: 1000, channels: [left, right] };
  assert.equal(await compressorAudio(audio, { enabled: 'off' }, null, new AbortController().signal), audio);
  const output = await compressorAudio(audio, { threshold: '-24 dB', ratio: '8', attack: '5 ms', release: '40 ms', makeup: '3 dB' }, null, new AbortController().signal);
  assert.equal(output.channels.length, 2);
  assert.ok(Math.abs(output.channels[0][700]) < Math.abs(left[700]));
  assert.ok(Math.abs(output.channels[1][700] / output.channels[0][700] - 0.5) < 1e-5);
  assert.ok(output.channels.every((channel) => channel.every(Number.isFinite)));
});

test('sidechain key drives compression and keyFilter rejects low-only key content', async () => {
  const input = { sampleRate: 1000, channels: [new Float32Array(1000).fill(0.6)] };
  const key = { sampleRate: 1000, channels: [Float32Array.from({ length: 1000 }, (_, i) => i < 500 ? 0.8 : 0)] };
  const dry = await compressorAudio(input, { threshold: '-12 dB', attack: '1 ms', release: '20 ms' }, null, new AbortController().signal);
  const keyed = await compressorAudio(input, { threshold: '-12 dB', attack: '1 ms', release: '20 ms' }, key, new AbortController().signal);
  assert.ok(keyed.channels[0][250] < dry.channels[0][250]);
  const bass = { sampleRate: 1000, channels: [Float32Array.from({ length: 1000 }, (_, i) => Math.sin(i * 2 * Math.PI * 20 / 1000) * (i < 500 ? 0.8 : 0))] };
  const filtered = await compressorAudio(input, { threshold: '-12 dB', attack: '1 ms', release: '20 ms', keyFilter: '180 Hz' }, bass, new AbortController().signal);
  assert.ok(filtered.channels[0][250] > keyed.channels[0][250]);
});

test('compressor checks cancellation before processing', async () => {
  const controller = new AbortController(); controller.abort();
  await assert.rejects(() => compressorAudio({ sampleRate: 1000, channels: [new Float32Array(10)] }, {}, null, controller.signal), { name: 'AbortError' });
});

test('an automated threshold is a limit per sample: the points become limits first, and the lines join the limits (Effects.cs thresholdAutomated)', () => {
  const bar = 1000, limits = thresholdLimits('auto(1:0, 2:-60)', bar, 1000, 1, bar * 2);
  assert.equal(limits[0], 32767);                    // 0 dB: gain 32768 * 32767 >> 15
  assert.equal(limits[bar], 32);                     // -60 dB: the table gain 32, held after the last point
  assert.equal(limits[bar * 2 - 1], 32);
  assert.ok(Math.abs(limits[bar / 2] - 16399) <= 1); // half way in amplitude, not in dB
  assert.equal(thresholdLimits('-18 dB', bar, 1000, 1, 10), null);   // a plain threshold stays the plain path
  assert.equal(thresholdLimits('auto(1:-10, 2:-10)', bar, 1000, 2, 5)[0], thresholdLimits('auto(1:-10, 2:-10)', bar, 1000, 1, 5)[0]);
});

test('a threshold per sample compresses where the limit is low and leaves the sound alone where it is high', async () => {
  const audio = { sampleRate: 1000, channels: [new Float32Array(2000).fill(0.5)] };
  const limits = new Int32Array(2000).fill(32767); limits.fill(1000, 1000);
  const out = await compressorAudio(audio, { ratio: '8', attack: '1 ms', release: '5 ms' }, null, new AbortController().signal, limits);
  assert.ok(Math.abs(out.channels[0][500] - 0.5) < 1e-6);
  assert.ok(out.channels[0][1900] < 0.1);
});

// ---- compressor 2.0: the same numbers as tests/Ample.Engine.Tests/CompressorTwoTests.cs ----
const sectionSpecs = JSON.parse(readFileSync(new URL('../../../spec/templates/compressor.json', import.meta.url), 'utf8')).sections;
const two = (left, params, right = left, key = null) => compressorAudio(
  { sampleRate: 8000, channels: [left, right] }, { threshold: '-18 dB', ratio: '4', attack: '0 ms', release: '100 ms', ...params }, key, undefined, null, 120, 1, { specs: sectionSpecs });
const dc = (value, frames = 4000) => new Float32Array(frames).fill(value / 32768);
const dbOf = (v) => 20 * Math.log10(Math.abs(v)), lin = (db) => 10 ** (db / 20);
const near = (expected, actual, tolerance = 3 / 32768) => assert.ok(Math.abs(expected - actual) <= tolerance, `expected ${expected}, got ${actual}`);

test('compressor 2.0: a steady level is turned down by the ratio, and a knee rounds the curve', async () => {
  const level = dbOf(0.5);
  near(0.5 * lin(-18 + (level + 18) / 4 - level), (await two(dc(16384), { $sections: 'curve { type clean }' })).channels[0][3999]);
  const t = level.toFixed(4);
  near(0.5 * lin((0.25 - 1) * 12 / 8), (await two(dc(16384), { threshold: `${t} dB`, $sections: 'curve { knee 12 dB }' })).channels[0][3999]);
  near(0.5 * lin((0.25 - 1) * 15 / 8), (await two(dc(16384), { threshold: `${t} dB`, $sections: 'curve { type soft }' })).channels[0][3999]);
  near(0.5, (await two(dc(16384), { threshold: `${t} dB`, $sections: 'curve { type clean }' })).channels[0][3999]);
});

test('compressor 2.0: vintage levels off, range limits, a ratio below 1 raises, auto gain and mix', async () => {
  const body = { threshold: '-40 dB', ratio: '20' }, x = 32000 / 32768, reduction = -((-40 + (dbOf(x) + 40) / 20) - dbOf(x));
  near(x * lin(-24 * (1 - Math.exp(-reduction / 24))), (await two(dc(32000), { ...body, $sections: 'curve { type vintage  knee 0 dB }' })).channels[0][3999]);
  near(0.5 * lin(-3), (await two(dc(16384), { $sections: 'curve { range 3 dB }' })).channels[0][3999]);
  const over = dbOf(0.25) + 18;
  near(0.25 * lin(over / 0.5 - over), (await two(dc(8192), { ratio: '0.5', $sections: 'curve { type clean }' })).channels[0][3999]);
  const plain = (await two(dc(16384), { $sections: 'curve { type clean }' })).channels[0][3999];
  near(plain * lin(18 * 0.75), (await two(dc(16384), { $sections: 'output { auto-gain on }' })).channels[0][3999]);
  near((0.5 + plain) / 2, (await two(dc(16384), { $sections: 'output { mix 50 % }' })).channels[0][3999]);
});

test('compressor 2.0: link, mid-side, look-ahead, hold and the key filter', async () => {
  const linked = await two(dc(16384), { $sections: 'detector { link 100 % }' }, dc(1000)), apart = await two(dc(16384), { $sections: 'detector { link 0 % }' }, dc(1000));
  near(linked.channels[0][3999] / 0.5, linked.channels[1][3999] / (1000 / 32768), 0.01);
  near(1000 / 32768, apart.channels[1][3999], 1 / 32768);
  const level = dbOf(0.25), gain = lin(-18 + (level + 18) / 4 - level);
  const ms = await two(dc(16384), { $sections: 'detector { stereo mid-side  link 0 % }' }, dc(0));
  near(2 * 0.25 * gain, ms.channels[0][3999]); near(0, ms.channels[1][3999]);
  const steps = Float32Array.from({ length: 4000 }, (_, i) => (i < 2000 ? 1000 : 20000) / 32768);
  const body = { threshold: '-10 dB', ratio: '10', release: '10 ms' };
  assert.equal((await two(steps, { ...body, $sections: 'curve { type clean }' })).channels[0][1950], steps[1950]);
  assert.ok((await two(steps, { ...body, $sections: 'detector { lookahead 10 ms }' })).channels[0][1950] < steps[1950]);
  const burst = Float32Array.from({ length: 4000 }, (_, i) => (i < 400 ? 20000 : 1000) / 32768), slow = { threshold: '-20 dB', ratio: '10' };
  assert.ok((await two(burst, { ...slow, $sections: 'time { hold 200 ms }' })).channels[0][1500] < (await two(burst, { ...slow, $sections: 'curve { type clean }' })).channels[0][1500] - 20 / 32768);
  const listened = await two(dc(16384), { $sections: 'key { low-cut 1000 Hz  listen on }' });
  assert.ok(Math.abs(listened.channels[0][3999]) < 5 / 32768);
});

test('compressor 2.0: a knee outside 0 to 24 dB is refused', async () => {
  await assert.rejects(two(dc(16384, 100), { $sections: 'curve { knee 30 dB }' }), /knee/);
});

test('compressor 2.0: the reduction output is the reduction that was applied', async () => {
  const run = (frames, params) => two(dc(frames), { threshold: '-18 dB', ratio: '4', attack: '0 ms', ...params, $sections: 'curve { type clean }' });
  const loud = await run(16384, {}), values = loud.reduction, last = values.length - 2;
  assert.equal(values.length, 4000 * 1000 / 8000 + 1);
  near(9, values[last] / 1000, 0.1);
  near(dbOf(16384 / 32768) - dbOf(loud.channels[0][3999]), values[last] / 1000, 0.01);
  assert.ok((await run(1000, {})).reduction.every((v) => v === 0));
  assert.ok((await run(16384, { ratio: '0.5' })).reduction[last] < -1000);
});

test('compressor: a value outside the range is refused as the build does (AMP5351), not clamped', async () => {
  const audio = { sampleRate: 8000, channels: [new Float32Array(64)] };
  const old = (params) => compressorAudio(audio, params, null, undefined, null, 120, 1);
  await assert.rejects(() => old({ ratio: '25' }), { code: 'AMP5351', message: /ratio 25 is outside 1 to 20 without sections \(version 2\.0\)/ });
  await assert.rejects(() => old({ attack: '0 ms' }), { code: 'AMP5351' });
  await assert.rejects(() => old({ release: '3000 ms' }), { code: 'AMP5351' });
  await assert.rejects(() => old({ makeup: '-3 dB' }), { code: 'AMP5351' });
  await old({ ratio: '20', attack: '500', release: '2000', makeup: '12 dB' });
  const wide = (params) => compressorAudio(audio, { $sections: 'curve { type clean }', ...params }, null, undefined, null, 120, 1, { specs: sectionSpecs });
  await wide({ ratio: '25', attack: '0 ms', release: '3000 ms', makeup: '-3 dB' });
  await assert.rejects(() => wide({ ratio: '31' }), { code: 'AMP5351', message: /ratio 31 is outside 0\.4 to 30 \(version 2\.0\)/ });
  await assert.rejects(() => wide({ makeup: '31 dB' }), { code: 'AMP5351' });
});

// mode nectar against kit 38 (plan/flp-import/compressor-nectar.md): 220 Hz at RMS -18 dBFS, threshold -24 dB, ratio 4, 44.1 kHz
const NECTAR_RATE = 44100;
const nectarTone = (frames, loud, quietDb = -18) => {
  const at = (db) => Math.round(10 ** (db / 20) * Math.SQRT2 * 32768);
  return Float32Array.from({ length: frames }, (_, i) => Math.round((i < loud ? at(-18) : at(quietDb)) * Math.sin(2 * Math.PI * 220 * i / NECTAR_RATE)) / 32768);
};
const nectarBody = (attack, release, extra = {}) => ({ threshold: '-24 dB', ratio: '4', attack: `${attack} ms`, release: `${release} ms`, mode: 'nectar', ...extra });
const nectarRender = async (params, x) => (await compressorAudio({ sampleRate: NECTAR_RATE, channels: [x] }, params, null, new AbortController().signal,
  null, 120, 1, { specs: sectionSpecs })).channels[0];
const rmsGainDb = (x, y, from, to) => {
  let i = 0, o = 0;
  for (let n = from; n < to; n++) { i += x[n] * x[n]; o += y[n] * y[n]; }
  return 10 * Math.log10(o / i);
};
const gainAtDb = (x, y, ms) => {
  const at = Math.round(ms * NECTAR_RATE / 1000);
  let peak = 0;
  for (let n = at; n < at + Math.floor(NECTAR_RATE / 220); n++) peak = Math.max(peak, Math.abs(x[n]));
  for (let d = 0; ; d++) for (const n of [at - d, at + d]) if (n >= 0 && n < x.length && Math.abs(x[n]) >= 0.9 * peak) return 20 * Math.log10(y[n] / x[n]);
};

test('compressor mode nectar turns a steady tone down as measured, in both paths (kit 38)', async () => {
  const tone = nectarTone(NECTAR_RATE, NECTAR_RATE);
  for (const [attack, release, expected] of [[2, 54, -6.50], [16, 54, -5.44], [50, 54, -4.43], [16, 200, -6.14]]) {
    const flat = rmsGainDb(tone, await nectarRender(nectarBody(attack, release), tone), NECTAR_RATE * 0.8, NECTAR_RATE);
    assert.ok(Math.abs(flat - expected) <= 0.3, `A ${attack} Rl ${release}: ${flat} against ${expected}`);
    const sections = rmsGainDb(tone, await nectarRender(nectarBody(attack, release, { $sections: '  curve { knee type }' }), tone), NECTAR_RATE * 0.8, NECTAR_RATE);
    assert.ok(Math.abs(sections - flat) <= 0.02, `2.0 path ${sections} against 1.x ${flat}`);
  }
});

test('compressor mode nectar: attack and release follow kit 38', async () => {
  const tone = nectarTone(NECTAR_RATE / 4, NECTAR_RATE / 4), out = await nectarRender(nectarBody(16, 54), tone);
  for (const [ms, expected] of [[2, -0.69], [5, -1.88], [10, -3.16], [20, -4.56]]) {
    const gain = gainAtDb(tone, out, ms);
    assert.ok(Math.abs(gain - expected) <= 0.3, `attack ${ms} ms: ${gain} against ${expected}`);
  }
  const loud = NECTAR_RATE / 2, stop = nectarTone(NECTAR_RATE, loud, -40);
  for (const [release, expected] of [[54, -0.40], [200, -0.45]]) {
    const gain = gainAtDb(stop, await nectarRender(nectarBody(16, release), stop), loud * 1000 / NECTAR_RATE + release);
    assert.ok(Math.abs(gain - expected) <= 0.1, `release ${release} ms: ${gain} against ${expected}`);
  }
});

test('compressor mode nectar: a written knee counts, and what it does not use is refused', async () => {
  const tone = nectarTone(NECTAR_RATE / 2, NECTAR_RATE / 2), from = NECTAR_RATE / 4, to = NECTAR_RATE / 2;
  const standard = rmsGainDb(tone, await nectarRender(nectarBody(16, 54, { threshold: '-14 dB' }), tone), from, to);
  const hard = rmsGainDb(tone, await nectarRender(nectarBody(16, 54, { threshold: '-14 dB', knee: '0 dB' }), tone), from, to);
  assert.ok(standard - hard < -0.1, `the 5.5 dB knee ${standard} reduces at the corner where knee 0 dB (${hard}) does not`);
  const written = rmsGainDb(tone, await nectarRender(nectarBody(16, 54, { threshold: '-14 dB', knee: '5.5 dB' }), tone), from, to);
  assert.equal(written, standard, 'no knee is knee 5.5 dB');
  const sectionsHard = rmsGainDb(tone, await nectarRender(nectarBody(16, 54, { threshold: '-14 dB', $sections: '  curve { knee 0 dB }' }), tone), from, to);
  assert.ok(Math.abs(sectionsHard - hard) <= 0.02, `curve { knee 0 dB } ${sectionsHard} against ${hard}`);
  const short = nectarTone(4410, 4410);
  for (const [sections, named] of [['detector { mode rms }', 'detector mode'], ['time { hold 5 ms }', 'time hold'], ['curve { type vintage }', 'curve type'],
    ['curve { range 6 dB }', 'curve range']]) {
    await assert.rejects(() => nectarRender(nectarBody(16, 54, { $sections: `  ${sections}` }), short), { message: new RegExp(`mode nectar does not use ${named}`) });
  }
  await assert.rejects(() => nectarRender(nectarBody(16, 54, { ratio: '0.5', $sections: '  curve { knee type }' }), short), { message: /(mode nectar)/ });
});

test('compressor mode nectar still takes every option it has, without and with sections', async () => {
  const tone = nectarTone(NECTAR_RATE / 4, NECTAR_RATE / 4);
  for (const form of [{}, { $sections: '  curve { knee type }' }]) {
    const base = await nectarRender(nectarBody(16, 54, form), tone);
    const variants = [{ threshold: '-30 dB' }, { ratio: '8' }, { attack: '2 ms' }, { release: '300 ms' }, { makeup: '3 dB' },
      form.$sections ? { $sections: '  curve { knee 12 dB }' } : { knee: '12 dB' }];
    if (form.$sections) variants.push({ $sections: '  curve { knee type }\n  output { mix 50 % }' });
    for (const v of variants) {
      const out = await nectarRender({ ...nectarBody(16, 54, form), ...v }, tone);
      assert.ok(out.some((x, i) => x !== base[i]), `${JSON.stringify(form)} ${JSON.stringify(v)} changes the sound`);
    }
  }
});

test('compressor mode nectar keeps a knee the song writes (type Hard has none, L12)', async () => {
  const dc = { sampleRate: 16000, channels: [new Float32Array(16000).fill(0.5)] };
  // power -6.02 dB, threshold -4.75 dB read 1.25 dB lower: 0.02 dB under, no reduction at a hard corner, some inside the 5.5 dB knee
  const base = { threshold: '-4.75 dB', ratio: '4', attack: '1 ms', release: '10 ms', mode: 'nectar' };
  const settled = async (params) => (await compressorAudio(dc, { ...base, ...params }, null, new AbortController().signal, null, 120, 1,
    { specs: sectionSpecs })).channels[0][15999];
  const hard = 0.5;
  assert.ok(Math.abs(await settled({ knee: '0 dB' }) - hard) < 1 / 32768, 'knee 0 dB: the hard corner');
  assert.ok(Math.abs(await settled({}) - hard) > 2 / 32768, 'without a knee mode nectar keeps 5.5 dB');
  // compressor 2.0: the knee of the curve section
  assert.ok(Math.abs(await settled({ $sections: '  curve { knee 0 dB }' }) - hard) < 2 / 32768, 'curve { knee 0 dB }: the hard corner');
  assert.ok(Math.abs(await settled({ $sections: '  output { mix 100 % }' }) - hard) > 2 / 32768, 'sections without a knee keep 5.5 dB');
});

test('compressor reduction db and knee: the knee rounds the corner, linear reduction ignores it', async () => {
  const dc = (level) => ({ sampleRate: 8000, channels: [new Float32Array(8000).fill(level)] });
  const base = { threshold: '-20 dB', ratio: '4', attack: '1 ms', release: '10 ms' };
  const settled = async (params, level) => (await compressorAudio(dc(level), { ...base, ...params }, null, new AbortController().signal)).channels[0][7999];
  const hard = await settled({ reduction: 'db' }, 0.1), soft = await settled({ reduction: 'db', knee: '12 dB' }, 0.1);
  assert.ok(Math.abs(hard - 0.1) < 1e-4, 'level -20 dB sits on the threshold: no reduction');
  assert.ok(soft < hard, 'inside a 12 dB knee the reduction has started');
  const narrow = await settled({ knee: '3 dB' }, 0.5), wide = await settled({ knee: '12 dB' }, 0.5);
  assert.equal(wide, narrow);
});

test('compressor law path (mode nectar, reduction db, knee): keyFilter high-passes the key, as the build', async () => {
  const rate = 8000, n = rate;
  const program = { sampleRate: rate, channels: [Float32Array.from({ length: n }, (_, i) => 0.5 * Math.sin(2 * Math.PI * 1000 * i / rate))] };
  const bass = { sampleRate: rate, channels: [Float32Array.from({ length: n }, (_, i) => 0.8 * Math.sin(2 * Math.PI * 40 * i / rate))] };
  const rms = (a) => Math.sqrt(a.slice(n / 2).reduce((s, v) => s + v * v, 0) / (n / 2));
  for (const law of [{ mode: 'nectar' }, { reduction: 'db' }, { knee: '6 dB' }]) {
    const base = { threshold: '-24 dB', ratio: '4', attack: '1 ms', release: '20 ms', ...law };
    const keyed = rms((await compressorAudio(program, base, bass, new AbortController().signal)).channels[0]);
    const filtered = rms((await compressorAudio(program, { ...base, keyFilter: '1000 Hz' }, bass, new AbortController().signal)).channels[0]);
    assert.ok(filtered > keyed * 1.5, `${JSON.stringify(law)}: a bass key above keyFilter 1000 Hz hardly drives the detector (${keyed} -> ${filtered})`);
  }
});

test('compressor mode nectar (1.x) follows an automated threshold in the browser preview, as the build does', async () => {
  // 2 s of tone at -18 dBFS; the threshold falls from 0 dB to -40 dB over the first bar (2 s at 120 bpm) and holds
  const frames = NECTAR_RATE * 4, bar = NECTAR_RATE * 2, tone = nectarTone(frames, frames);
  const threshold = 'auto(1:0, 2:-40)', limits = thresholdLimits(threshold, bar, NECTAR_RATE, 1, frames);
  assert.ok(limits, 'an automated threshold gives limits');
  const out = (await compressorAudio({ sampleRate: NECTAR_RATE, channels: [tone] }, nectarBody(16, 54, { threshold }), null,
    new AbortController().signal, limits)).channels[0];
  const early = rmsGainDb(tone, out, NECTAR_RATE / 10, NECTAR_RATE / 5), late = rmsGainDb(tone, out, bar + NECTAR_RATE / 2, frames);
  assert.ok(early > -0.5, `near 0 dB the tone is left alone (${early} dB)`);
  assert.ok(late < -12, `below -40 dB the tone is turned well down (${late} dB)`);
});

// the knee is written in dB and read in dB (#2746; the twin of CompressorLawTests.A_written_knee_is_read_in_db): a half-scale level with the threshold at it,
// ratio 4 and a knee of 3 dB is turned down by 0.75 x (3 / 2)^2 / (2 x 3) = 0.28 dB; a knee read in another unit (0.03 dB) is a hard corner and turns it down by none
for (const knee of ['3 dB', '3']) {
  test(`compressor reduction db: a written knee of ${knee} is read in dB against a level worked out by hand`, async () => {
    const rate = 44100, input = { sampleRate: rate, channels: [new Float32Array(8820).fill(0.5)] };
    const params = { threshold: '-6.02 dB', ratio: '4', attack: '1 ms', release: '10 ms', reduction: 'db', knee };
    const over = 20 * Math.log10(0.5) + 6.02, kneeDb = 3;
    const reduction = 2 * Math.abs(over) <= kneeDb ? 0.75 * (over + kneeDb / 2) ** 2 / (2 * kneeDb) : 0.75 * over;   // the quadratic knee of the compressor curve
    const expected = 0.5 * 10 ** (-reduction / 20);
    assert.ok(0.5 - expected > 0.005, 'the knee makes a difference worth measuring at this level');
    const settled = (await compressorAudio(input, params, null, new AbortController().signal)).channels[0][8819];
    assert.ok(Math.abs(settled - expected) < 0.0005, `expected ${expected}, got ${settled}`);
  });
}
