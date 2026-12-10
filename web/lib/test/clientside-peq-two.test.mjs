import test from 'node:test';
import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
import { peqAudio } from '../clientside-peq.mjs';
import { sameSamples } from './sample-compare.mjs';

// the same measured gains as tests/Ample.Engine.Tests/PeqTwoTests.cs
const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/peq.json', import.meta.url), 'utf8')).sections;
const RATE = 16000, LENGTH = 2 * RATE;
const tone = (hz, amp, sign = 1) => Float32Array.from({ length: LENGTH }, (_, i) => Math.round(sign * amp * Math.sin(2 * Math.PI * hz * i / RATE)) / 32768);
const rms = (x) => Math.sqrt(x.slice(LENGTH / 2).reduce((s, v) => s + v * v, 0) / (LENGTH / 2));
const db = (out, input) => 20 * Math.log10(rms(out) / rms(input));
const run = (params, l, r = l) => peqAudio({ sampleRate: RATE, channels: [l, r] }, params, undefined, { tempo: 120, beatsPerBar: 4, firstBar: 1 }, { specs });
const gain = async (params, hz, amp = 8000) => { const t = tone(hz, amp); return db((await run(params, t)).channels[0], t); };
const near = (value, lo, hi) => assert.ok(value >= lo && value <= hi, `${value} not in ${lo}..${hi}`);

test('peq 2.0: a low cut falls by its slope an octave below the corner', async () => {
  for (const [slope, expected, tol] of [[6, -7.27, 0.3], [12, -12.97, 0.3], [18, -19.16, 0.3], [24, -25.5, 0.3], [36, -38.22, 0.3], [48, -50.88, 0.3]]) {
    near(await gain({ band1_type: 'lowcut', band1_hz: '2000 Hz', band1_q: '0.7071', $sections: `band 1 { slope ${slope} }` }, 1000), expected - tol, expected + tol);
  }
  const high = { band1_type: 'highcut', band1_hz: '1000 Hz', band1_q: '0.7071', $sections: 'band 1 { slope 36 }' };
  near(await gain(high, 2000), -39, -33);
  near(await gain(high, 200), -0.3, 0.1);
});

test('peq 2.0: band-pass, tilt, bands 7 and 8, flat values overridden by a section', async () => {
  const one = { $sections: 'band 1 { type bandpass  hz 1000 Hz  q 2 }' }, two = { $sections: 'band 1 { type bandpass  hz 1000 Hz  q 2  slope 24 }' };
  near(await gain(one, 1000), -0.5, 0.2);
  const a = await gain(one, 4000), b = await gain(two, 4000);
  assert.ok(a < -10 && b < 2 * a + 1);
  const tilt = { $sections: 'band 1 { type tilt  hz 1000 Hz  gain 6 dB  q 0.7071 }' };
  near(await gain(tilt, 100), -3.4, -2.6); near(await gain(tilt, 6000), 2.6, 3.4); near(await gain(tilt, 1000), -0.4, 0.4);
  near(await gain({ $sections: 'band 7 { hz 3000 Hz  gain 6 dB  q 1 }' }, 3000), 5.7, 6.3);
  near(await gain({ $sections: 'band 8 { type lowshelf  hz 500 Hz  gain -9 dB }' }, 50), -9.4, -8.6);
  near(await gain({ $sections: 'band 7 { hz 3000 Hz  gain 6 dB  enabled off }' }, 3000), -0.01, 0.01);
  near(await gain({ band2_hz: '500 Hz', band2_gain: '3 dB', $sections: 'band 2 { gain 6 dB  hz 2000 Hz }' }, 2000), 5.7, 6.3);
});

test('peq 2.0: mid, side, left and right parts', async () => {
  const l = tone(1000, 8000), r = tone(1000, 8000, -1), band = (stereo) => ({ $sections: `band 1 { type peak  hz 1000 Hz  gain 6 dB  stereo ${stereo} }` });
  near(db((await run(band('mid'), l, r)).channels[0], l), -0.05, 0.05);
  near(db((await run(band('side'), l, r)).channels[0], l), 5.7, 6.3);
  near(db((await run(band('side'), l, l)).channels[0], l), -0.05, 0.05);
  const left = await run(band('left'), l, l);
  near(db(left.channels[0], l), 5.7, 6.3);
  sameSamples([...left.channels[1]], [...l]);
});

test('peq 2.0: a dynamic band comes in only on the side of its threshold; the output gain follows the bands', async () => {
  const dyn = (mode) => ({ $sections: `band 1 { type peak  hz 1000 Hz  gain 12 dB  q 1  dynamic ${mode}  threshold -30 dB  ratio 20  attack 1 ms  release 50 ms }` });
  near(await gain(dyn('above'), 1000, 200), -0.2, 0.2); near(await gain(dyn('above'), 1000, 12000), 9, 12.2);
  near(await gain(dyn('below'), 1000, 200), 9, 12.2); near(await gain(dyn('below'), 1000, 12000), -0.2, 0.2);
  near(await gain({ $sections: 'output { gain 6 dB }' }, 1000, 4000), 5.95, 6.05);
  near(await gain({ band2_gain: '6 dB', band2_hz: '1000 Hz', $sections: 'output { gain -6 dB }' }, 1000, 4000), -0.3, 0.3);
});

test('peq 2.0: values outside the range and a ninth band are refused', async () => {
  const t = tone(1000, 8000);
  for (const s of ['band 1 { type bandpass  slope 18 }', 'band 1 { hz 10 Hz }', 'band 1 { gain 30 dB }', 'band 1 { q 0 }', 'band 9 { gain 3 dB }']) {
    await assert.rejects(() => run({ $sections: s }, t), undefined, s);
  }
});

// ---- linear phase: the same checks as tests/Ample.Engine.Tests/PeqTwoTests.cs ----
const LINEAR = 'phase { mode linear  quality low }\n';

test('peq 2.0 linear phase: flat bands give back the input, an impulse stays where it was', async () => {
  const l = tone(700, 9000), r = tone(1900, 5000);
  l[5000] = 20000 / 32768; r[12345] = -17000 / 32768;
  for (const body of [LINEAR, `${LINEAR}band 7 { hz 3000 Hz  gain 0 dB }`, `${LINEAR}band 1 { type tilt  hz 1000 Hz  gain 0 dB  stereo mid }`]) {
    const out = await run({ $sections: body }, l, r);
    assert.ok(out.channels[0].every((v, i) => Math.abs(v - l[i]) < 1e-6) && out.channels[1].every((v, i) => Math.abs(v - r[i]) < 1e-6));
  }
  const impulse = new Float32Array(LENGTH);
  impulse[5000] = 20000 / 32768;
  for (const band of ['band 1 { type highshelf  hz 2000 Hz  gain 9 dB }', 'band 1 { type lowcut  hz 300 Hz  slope 24 }']) {
    const out = (await run({ $sections: LINEAR + band }, impulse)).channels[0];
    let at = 0;
    for (let i = 0; i < out.length; i++) if (Math.abs(out[i]) > Math.abs(out[at])) at = i;
    assert.equal(at, 5000);
  }
});

test('peq 2.0 linear phase: the gain of a band, the mid part, and a curve or a dynamic band is refused', async () => {
  const band = 'band 7 { hz 1000 Hz  gain 6 dB  q 1 }';
  for (const hz of [1000, 300, 3000]) near((await gain({ $sections: LINEAR + band }, hz)) - (await gain({ $sections: band }, hz)), -0.4, 0.4);
  const l = tone(1000, 8000), r = tone(1000, 8000, -1);
  near(db((await run({ $sections: `${LINEAR}band 1 { type peak  hz 1000 Hz  gain 6 dB  stereo mid }` }, l, r)).channels[0], l), -0.1, 0.1);
  near(db((await run({ $sections: `${LINEAR}band 1 { type peak  hz 1000 Hz  gain 6 dB  stereo side }` }, l, r)).channels[0], l), 5.5, 6.5);
  for (const bad of ['band 7 { hz 1000 Hz  gain auto(1:0, 2:6) }', 'band 7 { hz 1000 Hz  gain 6 dB  dynamic above }']) {
    await assert.rejects(() => run({ $sections: LINEAR + bad }, l, r));
  }
});

test('peq 2.0 linear phase: a curve or a dynamic band needs follow-curves, a curve that does not move gives the fixed filter exactly', async () => {
  const l = tone(1000, 8000);
  await assert.rejects(() => run({ $sections: `${LINEAR}band 7 { hz 1000 Hz  gain auto(1:0, 2:6) }` }, l), /follow-curves/);
  const FOLLOW = 'phase { mode linear  quality low  follow-curves on }\n';
  const fixed = (await run({ $sections: `${LINEAR}band 7 { hz 1000 Hz  gain 6 dB }` }, l)).channels[0];
  const same = (await run({ $sections: `${FOLLOW}band 7 { hz 1000 Hz  gain auto(1:6 dB, 2:6 dB) }` }, l)).channels[0];
  assert.deepEqual(same, fixed);
});

test('peq 2.0 linear phase that follows: the gain moves with the curve and the sound keeps its place; a dynamic band follows its detector', async () => {
  const FOLLOW = 'phase { mode linear  quality low  follow-curves on }\n', band = 'band 7 { hz 1000 Hz  gain auto(1:0 dB, 2:12 dB)  q 1 }';
  const t = tone(1000, 8000), out = (await run({ $sections: FOLLOW + band }, t)).channels[0], ref = (await run({ $sections: band }, t)).channels[0];
  const quarter = (x, y, k) => { let a = 0, b = 0; for (let i = k * LENGTH / 4; i < (k + 1) * LENGTH / 4; i++) { a += x[i] * x[i]; b += y[i] * y[i]; } return 10 * Math.log10(a / b); };
  for (const k of [1, 2, 3]) near(quarter(out, t, k) - quarter(ref, t, k), -0.8, 0.8);
  near(quarter(out, t, 3) - quarter(out, t, 1), 4, 8);
  const impulse = new Float32Array(LENGTH);
  impulse[5000] = 20000 / 32768;
  const p = (await run({ $sections: FOLLOW + band }, impulse)).channels[0];
  let at = 0;
  for (let i = 0; i < LENGTH; i++) if (Math.abs(p[i]) > Math.abs(p[at])) at = i;
  assert.equal(at, 5000);
  const dyn = 'band 7 { hz 1000 Hz  gain 6 dB  dynamic above  threshold -40 dB  ratio 4  attack 5 ms  release 50 ms }';
  const loud = tone(1000, 8000), quiet = tone(1000, 60);
  near(db((await run({ $sections: FOLLOW + dyn }, loud)).channels[0], loud), 5, 7);
  near(db((await run({ $sections: FOLLOW + dyn }, quiet)).channels[0], quiet), -0.6, 0.6);
});

test('peq 2.0: the detector of a dynamic band follows a Q curve like a written Q', async () => {
  const t = tone(1400, 4000);
  const band = (q) => ({ $sections: `band 1 { type peak  hz 1000 Hz  gain 12 dB  q ${q}  dynamic above  threshold -30 dB  ratio 20  attack 1 ms  release 50 ms }` });
  const fixed = (await run(band('8'), t)).channels[0], curve = (await run(band('auto(1:8, 2:8)'), t)).channels[0], wide = (await run(band('1'), t)).channels[0];
  const differ = (a, b) => a.reduce((n, v, i) => n + (v !== b[i] ? 1 : 0), 0);
  assert.ok(differ(fixed, wide) > 0, 'the Q of the detector matters for this tone');
  assert.equal(differ(curve, fixed), 0);
});
