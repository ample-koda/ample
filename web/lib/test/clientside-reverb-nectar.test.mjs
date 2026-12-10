import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
import test from 'node:test';
import { exp, exp10, log, pow, sin, cos, tan, roundEven } from '../engine-math.mjs';
import { nectarWet, nectarDesign, lowPassPole } from '../clientside-reverb-nectar.mjs';
import { processReverbBuffer } from '../clientside-reverb.mjs';
import { sameSamples } from './sample-compare.mjs';

const rate = 44100, open = { lowCut: 0, highCut: 1, predelay: 0, size: 0.402, diffusion: 1, colour: 0.5, decay: 0.086, damping: 1, dry: 1, wet: 1 };
const impulse = (seconds) => { const x = new Float64Array(Math.round(seconds * rate)); x[0] = 1; return x; };

test('engine math is within a few units in the last place of the library functions', () => {
  const close = (a, b) => Math.abs(a - b) <= 4e-16 * Math.max(1, Math.abs(b));
  for (let x = -20; x <= 20; x += 0.37) {
    assert.ok(close(exp(x) / Math.exp(x), 1), `exp ${x}`);
    assert.ok(close(sin(x), Math.sin(x)) && close(cos(x), Math.cos(x)), `sin/cos ${x}`);
  }
  for (const x of [1e-300, 0.001, 0.402, 1, 2.5, 1e10]) assert.ok(close(log(x), Math.log(x)), `log ${x}`);
  assert.ok(close(pow(0.092, 1.02), 0.092 ** 1.02) && close(exp10(-1.5), 10 ** -1.5) && close(tan(0.3), Math.tan(0.3)));
  assert.equal(pow(0, 2.16), 0);
  assert.deepEqual([roundEven(2.5), roundEven(3.5), roundEven(-2.5), roundEven(-3.5), roundEven(1.4)], [2, 4, -2, -4, 1]);
});

test('reverb nectar: onset, negative first tap and the later right side as measured', () => {
  for (const [size, tap, later] of [[0.402, -0.214, 2.09], [1, -0.04, 4.35]]) {
    const l = nectarWet({ ...open, size }, impulse(0.05), rate, false), r = nectarWet({ ...open, size }, impulse(0.05), rate, true);
    const first = l.findIndex((v) => v !== 0), right = r.findIndex((v) => v !== 0);
    assert.ok(Math.abs(first * 1000 / rate - (1.72 + 11.57 * size)) < 0.02);
    assert.ok(Math.abs(l[first] - tap) < 0.003, `first tap ${l[first]}`);
    assert.ok(Math.abs((right - first) * 1000 / rate - later) < 0.03);
  }
});

test('reverb nectar: the high cut pole is the measured one, the tail is linear and the sides do not correlate', () => {
  assert.ok(Math.abs(lowPassPole(450 + 21600 * 0.163, rate) - 0.574) < 0.003);
  for (const r of [44100, 48000, 96000]) {
    assert.equal(nectarDesign({ ...open, highCut: 1 }, r, false).highCut, 0);
    assert.equal(nectarDesign({ ...open, highCut: 0.99 }, r, false).highCut, 0);
    assert.ok(nectarDesign({ ...open, highCut: 0.97 }, r, false).highCut > 0);
  }
  const l = nectarWet(open, impulse(2), rate, false), r = nectarWet(open, impulse(2), rate, true);
  let lr = 0, ll = 0, rr = 0;
  for (let i = 0; i < l.length; i++) { lr += l[i] * r[i]; ll += l[i] * l[i]; rr += r[i] * r[i]; }
  assert.ok(Math.abs(lr / Math.sqrt(ll * rr)) < 0.05);
  const half = nectarWet(open, impulse(2).map((v) => v * 0.5), rate, false);
  assert.ok(half.every((v, i) => v === l[i] * 0.5), 'a power of two scales every sample exactly');
});

test('reverb nectar: the same doubles as the build (the numbers are in ReverbNectarTests.The_twin_gives_the_same_doubles)', () => {
  const small = { lowCut: 0.05, highCut: 0.4, predelay: 0.03, size: 0.33, diffusion: 0.8, colour: 0.3, decay: 0.05, damping: 0.2, dry: 1, wet: 1 };
  // above size 0.402 the tail starts louder (gapDb) and the early fill plays: a second set covers it
  const large = { lowCut: 0.1, highCut: 0.8, predelay: 0.02, size: 0.7, diffusion: 0.9, colour: 0.4, decay: 0.1, damping: 0.4, dry: 1, wet: 1 };
  const x = new Float64Array(22050);
  for (let i = 0; i < x.length; i += 1001) x[i] = ((i % 5) - 2) * 0.25;
  const cases = [
    [small, false, 2.0050383608146811, -0.0038683821173280640], [small, true, 1.0812810875872079, 0.0049965735728760528],
    [large, false, 0.70136234576249157, -0.018920783260018944], [large, true, 2.2237601621795404, -0.0095114511161588696],
  ];
  for (const [k, right, weighted, at12345] of cases) {
    const y = nectarWet(k, x, rate, right);
    let sum = 0;
    for (let i = 0; i < y.length; i++) sum += y[i] * (i % 7 + 1);
    assert.equal(sum, weighted);
    assert.equal(y[12345], at12345);
  }
});

// a band pass (Q 1.4) run twice, as in the measurement
const band = (x, hz) => {
  const w0 = 2 * Math.PI * hz / rate, al = Math.sin(w0) / (2 * 1.4), a0 = 1 + al, b0 = al / a0, b2 = -al / a0, a1 = -2 * Math.cos(w0) / a0, a2 = (1 - al) / a0;
  const y = Float64Array.from(x);
  for (let pass = 0; pass < 2; pass++) {
    let x1 = 0, x2 = 0, y1 = 0, y2 = 0;
    for (let i = 0; i < y.length; i++) { const v = b0 * y[i] + b2 * x2 - a1 * y1 - a2 * y2; x2 = x1; x1 = y[i]; y2 = y1; y1 = v; y[i] = v; }
  }
  return y;
};
const windowDb = (y, fromMs, toMs) => {
  const a = Math.round(fromMs * rate / 1000), b = Math.round(toMs * rate / 1000);
  let e = 0;
  for (let i = a; i < b; i++) e += y[i] * y[i];
  return 10 * Math.log10(e / (b - a));
};

// the numbers are in ReverbNectarTests.Above_size_0402_the_early_fill_gives_the_measured_level_before_the_first_pass
test('reverb nectar: above size 0.402 the early fill gives the measured level before the first pass, and only there', () => {
  const k = { lowCut: 0.1, highCut: 1, predelay: 0.1, size: 0.8, diffusion: 1, colour: 0.5, decay: 0.2, damping: 0.5, dry: 1, wet: 1 };
  const early = [], body = [];
  for (const right of [false, true]) {
    const h = nectarWet(k, impulse(1), rate, right);
    for (const hz of [262, 523, 1046, 2093]) {
      const y = band(h, hz), tail = windowDb(y, 300, 600);
      early.push(windowDb(y, 40, 80) - tail);
      body.push(windowDb(y, 100, 400) - tail);
    }
  }
  const avg = (v) => v.reduce((a, b) => a + b) / v.length;
  assert.ok(Math.abs(avg(early) + 1.4) <= 2, `40-80 ms ${avg(early).toFixed(1)} dB, measured -1.4 dB`);
  assert.ok(Math.abs(avg(body) - 2.5) <= 1, `100-400 ms ${avg(body).toFixed(1)} dB, measured 2.5 dB`);
  for (const [size, filled] of [[0, false], [0.402, false], [0.403, true], [1, true]]) {
    for (const right of [false, true]) assert.equal(nectarDesign({ ...open, size }, rate, right).fill.length > 0, filled, `size ${size}`);
  }
});

// the numbers are in ReverbNectarTests.Above_size_0402_the_highs_decay_and_start_as_measured
test('reverb nectar: above size 0.402 the highs decay and start as measured', () => {
  const k = { lowCut: 0.1, highCut: 1, predelay: 0.1, size: 0.8, diffusion: 1, colour: 0.5, decay: 0.2, damping: 0.5, dry: 1, wet: 1 };
  const x = impulse(3), decay = {}, level = {};
  const slope = (y) => {
    const p = [];
    for (let t = 300; t < 2300; t += 50) p.push([t / 1000, windowDb(y, t, t + 50)]);
    const mt = p.reduce((a, q) => a + q[0], 0) / p.length, mv = p.reduce((a, q) => a + q[1], 0) / p.length;
    return -p.reduce((a, q) => a + (q[0] - mt) * (q[1] - mv), 0) / p.reduce((a, q) => a + (q[0] - mt) ** 2, 0);
  };
  for (const right of [false, true]) {
    const h = nectarWet(k, x, rate, right);
    for (const hz of [1000, 8000, 12000]) {
      const y = band(h, hz), input = band(x, hz);
      decay[hz] = (decay[hz] ?? 0) + slope(y) / 2;
      level[hz] = (level[hz] ?? 0) + (windowDb(y, 300, 600) - 10 * Math.log10(input.reduce((a, v) => a + v * v, 0))) / 2;
    }
  }
  assert.ok(Math.abs(decay[8000] / 14.4 - 1) <= 0.07, `8 kHz ${decay[8000].toFixed(1)} dB/s, measured 14.4`);
  assert.ok(Math.abs(decay[12000] / 17.0 - 1) <= 0.07, `12 kHz ${decay[12000].toFixed(1)} dB/s, measured 17.0`);
  assert.ok(Math.abs(level[8000] - level[1000] + 1.8) <= 1.5, `8 kHz ${(level[8000] - level[1000]).toFixed(1)} dB re 1 kHz, measured -1.8`);
  assert.ok(Math.abs(level[12000] - level[1000] + 3.1) <= 1.5, `12 kHz ${(level[12000] - level[1000]).toFixed(1)} dB re 1 kHz, measured -3.1`);
});

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/reverb.json', import.meta.url), 'utf8')).sections;
const NL = String.fromCharCode(10);
const block = (sections, input) => processReverbBuffer(input, { $sections: sections }, rate, undefined, { tempo: 120, beatsPerBar: 4, firstBar: 1 }, { specs });

test('reverb nectar block: dry has no latency, the same input gives the same samples, a mono source gets two sides', () => {
  const x = new Float32Array(rate);
  x[0] = 0.5;
  const sections = '  room { model nectar }' + NL + '  nectar { dry 0.8  wet 0.6  decay 0.05 }';
  const [l, r] = block(sections, [x]);
  assert.equal(l[0], Math.fround(0.4));
  sameSamples([...block(sections, [x])[0]], [...l]);
  assert.notDeepEqual([...l.slice(1000)], [...r.slice(1000)]);
  assert.throws(() => block('  room { model nectar }' + NL + '  nectar { decay 2 }', [x]), /decay 2 is outside 0 to 1/);
});

test('reverb nectar: without a rate or a depth the lines stand still bit for bit, and moving lines change the tail of a held note', () => {
  const song = { ...open, lowCut: 0.4953, highCut: 0.163, decay: 0.2267, damping: 0.166 };
  const x = new Float64Array(rate * 3);
  for (let i = 0; i < rate; i++) x[i] = 0.3 * Math.sin(2 * Math.PI * 698.5 * i / rate);
  for (const right of [false, true]) {
    const still = nectarWet(song, x, rate, right);
    assert.deepEqual(nectarWet({ ...song, modulationRate: 0.7 }, x, rate, right, 12345), still);
    assert.deepEqual(nectarWet({ ...song, modulationDepth: 1.2 }, x, rate, right, 12345), still);
    const moving = nectarWet({ ...song, modulationRate: 0.7, modulationDepth: 1.2 }, x, rate, right);
    assert.deepEqual(moving.subarray(0, rate / 50), still.subarray(0, rate / 50));
    assert.notDeepEqual(moving, still);
    // the phase runs on the song clock: another origin moves other lines
    assert.notDeepEqual(nectarWet({ ...song, modulationRate: 0.7, modulationDepth: 1.2 }, x, rate, right, 12345), moving);
  }
});

test('reverb nectar: the tank answers a click at the measured echo times (kit H, size 0.402, diffusion 0) and is not the lines room', () => {
  const k = { ...open, size: 0.402, diffusion: 0, decay: 0.5, damping: 1, shape: 'tank' };
  const x = new Float64Array(rate);
  x[0] = 0.5;
  for (const [right, want] of [[false, [2317, 3570, 5173, 6680]], [true, [2160, 3946, 5612, 6837]]]) {
    const y = nectarWet(k, x, rate, right), peak = Math.max(...y.map(Math.abs)), echoes = [];
    for (let i = 1; i < y.length - 1 && echoes.length < want.length; i++) {
      const a = Math.abs(y[i]);
      if (a > 0.3 * peak && a >= Math.abs(y[i - 1]) && a >= Math.abs(y[i + 1])) echoes.push(i);
    }
    want.forEach((t, j) => assert.ok(Math.abs(echoes[j] - t) <= 4, `${right ? 'right' : 'left'} echo ${j}: ${echoes[j]}, want ${t}`));
    assert.notDeepEqual(nectarWet({ ...k, shape: 'lines' }, x, rate, right), y);
  }
});
