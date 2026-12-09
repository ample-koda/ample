import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { delayAudio } from '../clientside-delay.mjs';
import { sameSamples } from './sample-compare.mjs';

test('delay spaces feedback echoes by the requested milliseconds and keeps the input duration', async () => {
  const audio = { sampleRate: 4, channels: [Float32Array.of(1, 0, 0, 0, 0)] };
  const result = await delayAudio(audio, { time: '250 ms', feedback: '50%', mix: '100%' }, new AbortController().signal);
  assert.deepEqual([...result.channels[0]], [1, 1, 0.5, 0.25, 0.125]);
  assert.equal(result.channels[0].length, audio.channels[0].length);
});

test('delay bypass returns its source and abort is checked between processing chunks', async () => {
  const audio = { sampleRate: 1, channels: [Float32Array.of(0.2)] };
  assert.equal(await delayAudio(audio, { enabled: 'off' }, new AbortController().signal), audio);
  const controller = new AbortController(); controller.abort();
  await assert.rejects(() => delayAudio(audio, { time: '1ms' }, controller.signal), { name: 'AbortError' });
});

test('sync locks the echo to a note value of the tempo, in whole samples of the bar (as the server)', async () => {
  const { delayAudio, syncSamples } = await import('../clientside-delay.mjs');
  assert.equal(syncSamples({ sync: 'off' }, 44100, 120), 0);
  assert.equal(syncSamples({ sync: '1/4' }, 44100, 120), 22050);     // a quarter note at 120 bpm is half a second
  assert.equal(syncSamples({ sync: '1/8' }, 44100, 90), 14700);
  assert.equal(syncSamples({ sync: '1/8t' }, 44100, 120), 7350);     // a bar of 88200 samples holds 12 eighth triplets
  const click = new Float32Array(44100); click[0] = 1;
  const out = await delayAudio({ sampleRate: 44100, channels: [click] }, { time: '250 ms', feedback: '0%', mix: '100%', sync: '1/4' }, undefined, 120);
  assert.ok(out.channels[0][22050] > 0.9 && out.channels[0][11025] === 0);   // the echo sits at the note value, not at time
  const plain = await delayAudio({ sampleRate: 44100, channels: [click] }, { time: '250 ms', feedback: '0%', mix: '100%', sync: 'off' }, undefined, 120);
  assert.ok(plain.channels[0][11025] > 0.9);
});

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/delay.json', import.meta.url), 'utf8')).sections;
const run = (audio, params) => delayAudio(audio, params, undefined, 120, 1, { specs });
const impulse = (frames, at, side = 0) => Array.from({ length: 2 }, (_, c) => Float32Array.from({ length: frames }, (_, i) => (i === at && c === side ? 1 : 0)));

test('delay 2.0: a count of 3 gives exactly three echoes, each one the feedback below the one before', async () => {
  const out = await run({ sampleRate: 1000, channels: impulse(60, 0) }, { time: '10 ms', feedback: '50', mix: '100', $sections: 'echo { count 3 }' });
  const left = [...out.channels[0]].map((v, i) => [i, v]).filter(([, v]) => v !== 0);
  assert.deepEqual(left, [[0, 1], [10, 1], [20, 0.5], [30, 0.25]]);
});

test('delay 2.0: pingpong sends the mono input to the left, then the echoes cross over', async () => {
  const out = await run({ sampleRate: 1000, channels: impulse(60, 0) }, { time: '10 ms', feedback: '50', mix: '100', $sections: 'echo { mode pingpong  dry 0 % }' });
  const at = (c, i) => out.channels[c][i];
  assert.equal(at(0, 10), 0.5); assert.equal(at(1, 10), 0);
  assert.equal(at(1, 20), 0.25); assert.equal(at(0, 20), 0);
  assert.equal(at(0, 30), 0.125);
});

test('delay 2.0: alternate puts each echo on the other side than the one before, the first one swapped', async () => {
  const input = Array.from({ length: 2 }, (_, c) => Float32Array.from({ length: 60 }, (_, i) => (i === 0 ? [1, 0.6][c] : 0)));
  const out = await run({ sampleRate: 1000, channels: input }, { time: '10 ms', feedback: '50', mix: '100', $sections: 'echo { mode alternate  count 3  dry 0 % }' });
  const hits = (c) => [...out.channels[c]].map((v, i) => [i, Math.round(v * 1e6) / 1e6]).filter(([, v]) => v !== 0);
  assert.deepEqual(hits(0), [[10, 0.6], [20, 0.5], [30, 0.15]]);
  assert.deepEqual(hits(1), [[10, 1], [20, 0.3], [30, 0.25]]);
  const one = await run({ sampleRate: 1000, channels: impulse(60, 0) }, { time: '10 ms', feedback: '50', mix: '100', $sections: 'echo { mode alternate  dry 0 % }' });
  const side = (c) => [...one.channels[c]].map((v, i) => [i, v]).filter(([, v]) => v !== 0);
  assert.deepEqual(side(0), [[20, 0.5], [40, 0.125]]);
  assert.deepEqual(side(1), [[10, 1], [30, 0.25], [50, 0.0625]]);
});

test('delay 2.0: a count that is not a whole number is refused', async () => {
  await assert.rejects(run({ sampleRate: 1000, channels: impulse(20, 0) }, { $sections: 'echo { count 1.5 }' }), /count is a whole number/);
});

test('delay 2.0: a frozen echo is held without fading, also with a count and with filters', async () => {
  const rate = 8000, A = 80;
  const freeze = 'loop { freeze auto(0s:0, 0.01s:100) }', filtered = 'loop { freeze auto(0s:0, 0.01s:100)  high-cut 2000 Hz  low-cut 300 Hz  saturation 60 % }';
  for (const sections of [`echo { }\n${freeze}`, `echo { }\n${filtered}`, `echo { count 3 }\n${freeze}`, `echo { count 3 }\n${filtered}`]) {
    const input = new Float32Array(2 * rate); input[0] = 10000 / 32768;
    const out = (await run({ sampleRate: rate, channels: [input, input] }, { time: '10 ms', feedback: '50 %', mix: '100 %', $sections: sections })).channels[0];
    for (const k of [1, 100, 199]) assert.ok(Math.abs(out[k * A] - 10000 / 32768) < 1e-6, `${sections} at ${k}: ${out[k * A]}`);
  }
});

// the taps section (laws L1-L3 of plan/flp-import/knowledge.md), twin of DelayTwoTests
test('delay 2.0 taps: exactly count echoes, each gain-step below the one before', async () => {
  const out = await run({ sampleRate: 1000, channels: impulse(60, 0) }, { time: '10 ms', mix: '100', $sections: 'taps { count 3  gain-step -6.3 dB }' });
  const g = 10 ** (-6.3 / 20), left = [...out.channels[0]].map((v, i) => [i, v]).filter(([, v]) => v !== 0);
  assert.deepEqual(left.map(([i]) => i), [0, 10, 20, 30]);
  for (const [k, [, v]] of left.entries()) assert.ok(Math.abs(v - g ** k) < 1e-6, `echo ${k}: ${v}`);
});

test('delay 2.0 taps: each echo moves one pan step further and stops at the side', async () => {
  const out = await run({ sampleRate: 1000, channels: impulse(60, 0).map(() => Float32Array.from({ length: 60 }, (_, i) => (i === 0 ? 0.5 : 0))) },
    { time: '10 ms', mix: '100', $sections: 'taps { count 3  gain-step 0 dB  pan -28.125 %  pan-step 117.1875 % }' });
  const place = (p) => { const t = (Math.max(-100, Math.min(100, p)) + 100) / 200 * Math.PI / 2; return [Math.SQRT2 * Math.cos(t), Math.SQRT2 * Math.sin(t)]; };
  const near = (a, b) => assert.ok(Math.abs(a - b) < 1e-6, `${a} vs ${b}`);
  near(out.channels[0][0], 0.5 * place(-28.125)[0]); near(out.channels[1][0], 0.5 * place(-28.125)[1]);
  near(out.channels[0][10], 0.5 * place(89.0625)[0]); near(out.channels[1][10], 0.5 * place(89.0625)[1]);
  near(out.channels[0][20], 0); near(out.channels[1][20], 0.5 * Math.SQRT2); near(out.channels[1][30], 0.5 * Math.SQRT2);
  near(out.channels[1][40], 0);
});

test('delay 2.0 taps: each echo is pitch-step cents higher than the one before', async () => {
  const rate = 8000, input = Float32Array.from({ length: 2 * rate }, (_, i) => (i < rate / 4 ? 0.25 * Math.sin(2 * Math.PI * 200 * i / rate) : 0));
  const out = await run({ sampleRate: rate, channels: [input, input] }, { time: '500 ms', mix: '100', $sections: 'taps { count 2  gain-step 0 dB  pitch-step 100 cents }' });
  const hz = (x, from, to) => {
    let first = -1, last = -1, n = 0;
    for (let i = from; i < to; i++) if (x[i - 1] < 0 && x[i] >= 0) { if (first < 0) first = i; else n++; last = i; }
    return n * rate / (last - first);
  };
  const l = out.channels[0];
  assert.ok(Math.abs(hz(l, rate / 2 + 400, rate * 3 / 4 - 400) - 200 * 2 ** (1 / 12)) < 1.5);
  assert.ok(Math.abs(hz(l, rate + 400, rate * 5 / 4 - 400) - 200 * 2 ** (2 / 12)) < 1.5);
});

test('delay 2.0 taps: refused with loop, wobble or duck, past 32 or past 30 s; count 0 changes nothing', async () => {
  const audio = () => ({ sampleRate: 1000, channels: impulse(60, 0) });
  await assert.rejects(run(audio(), { $sections: 'taps { count 3 }\nloop { low-cut 200 Hz }' }), /taps cannot be combined/);
  await assert.rejects(run(audio(), { $sections: 'taps { count 33 }' }), /outside/);
  await assert.rejects(run(audio(), { $sections: 'taps { count 2.5 }' }), /whole number/);
  await assert.rejects(run(audio(), { $sections: 'taps { count 32  time 2000 ms }' }), /longer than/);
  const params = { time: '10 ms', feedback: '50', mix: '100' };
  const before = await run(audio(), { ...params, $sections: 'echo { count 2 }' }), off = await run(audio(), { ...params, $sections: 'echo { count 2 }\ntaps { count 0 }' });
  sameSamples([...off.channels[0]], [...before.channels[0]]);
});

test('delay 2.0 taps: feedback and the echo options taps does not use are refused, named by the block (as the server)', async () => {
  const audio = () => ({ sampleRate: 1000, channels: impulse(60, 0) });
  const named = (params) => delayAudio(audio(), params, undefined, 120, 1, { specs, block: 'd' });
  await assert.rejects(named({ time: '10 ms', feedback: '90', mix: '100', $sections: 'taps { count 2 }' }), /^Error: d: taps: .*leave feedback out|d: taps: .*leave feedback out/);
  for (const [option, value] of [['mode', 'pingpong'], ['pan', '50 %'], ['left', '20 ms'], ['right', '20 ms'], ['count', '4']]) {
    await assert.rejects(named({ time: '10 ms', mix: '100', $sections: `taps { count 2 }\necho { ${option} ${value} }` }),
      (e) => e.message.startsWith('d: taps: ') && e.message.includes(`echo ${option}`));
  }
  await assert.rejects(named({ $sections: 'taps { count 32  time 2000 ms }' }), (e) => e.message.startsWith('d: taps: ') && /longer than/.test(e.message));
  const dry = await run(audio(), { time: '10 ms', mix: '100', $sections: 'taps { count 1  gain-step 0 dB }\necho { dry 50 % }' });
  assert.deepEqual([dry.channels[0][0], dry.channels[0][10]], [0.5, 1]);
});

test('delay 2.0 taps: a range build gives the samples of the full build (pitch windows on the song clock)', async () => {
  const rate = 8000, bar = 16000;
  const input = Float32Array.from({ length: 3 * bar }, (_, i) => (i >= 2 * bar && i < 2 * bar + rate / 4 ? 0.2 * Math.sin(2 * Math.PI * 100.3 * i / rate) : 0));
  for (const sections of ['taps { count 3  gain-step -3 dB  pan -20 %  pan-step 30 % }', 'taps { count 3  gain-step -3 dB  pitch-step 70 cents }']) {
    const params = { time: '130.7 ms', mix: '100', $sections: sections };
    const full = await delayAudio({ sampleRate: rate, channels: [input, input] }, params, undefined, 120, 1, { specs });
    const tail = input.slice(2 * bar);
    const range = await delayAudio({ sampleRate: rate, channels: [tail, tail] }, params, undefined, 120, 3, { specs });
    for (const c of [0, 1]) sameSamples([...range.channels[c]], [...full.channels[c].slice(2 * bar)], `${sections} side ${c}`);
  }
});
