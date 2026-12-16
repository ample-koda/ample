import test from 'node:test';
import assert from 'node:assert/strict';
import { setFloatAll, setFloatForBlock, floatAll, step16 } from '../float-all.mjs';
import { CompressorCore, GateCore, LimiterCore } from '../dynamics-core.mjs';
import { to16, grid16 } from '../tape-core.mjs';
import { sameSamples } from './sample-compare.mjs';

const RATE = 8000, FRAMES = 800;
const withFloat = (fn) => { setFloatAll(true); try { return fn(); } finally { setFloatAll(false); } };

test('step16 rounds in a 16-bit song and leaves the value in float-all mode', () => {
  assert.equal(floatAll(), false);
  assert.equal(step16(1.4), 1);
  withFloat(() => assert.equal(step16(1.4), 1.4));
});

test('the tape grid is left out in float-all mode', () => {
  const x = 3e-6;
  assert.notEqual(to16(x), x);
  assert.notEqual(grid16(x), x);
  withFloat(() => { assert.equal(to16(x), x); assert.equal(grid16(x), x); });
});

test('the limiter holds a peak of +12 dB to its ceiling and leaves a quiet part before it alone', () => {
  withFloat(() => {
    const core = new LimiterCore(RATE, 1);
    core.configure({});
    const total = FRAMES + core.latency, input = new Float64Array(total).fill(3e-6), output = new Float64Array(total);
    input[700] = 4;
    core.process([input], [output], 0, total);
    const heard = output.subarray(core.latency);
    assert.ok(Math.max(...heard.map(Math.abs)) <= 0.9);
    assert.equal(heard[10], 3e-6);
  });
});

test('the gate lets a loud signal through at full level, also above full scale', () => {
  withFloat(() => {
    const core = new GateCore(RATE);
    core.configure({});
    const input = new Float64Array(FRAMES).fill(4), output = new Float64Array(FRAMES);
    core.process([input], [output], 0, FRAMES);
    assert.ok(output[FRAMES - 1] > 3.99 && output[FRAMES - 1] <= 4);
  });
});

test('the compressor below its threshold returns a quiet signal unrounded', () => {
  withFloat(() => {
    const core = new CompressorCore(RATE);
    core.configure({});
    const input = Float64Array.from({ length: FRAMES }, (_, i) => 3e-6 * Math.sin(i * 0.37) + 1e-7), output = new Float64Array(FRAMES);
    core.process([input], [output], 0, FRAMES);
    for (let i = 0; i < FRAMES; i++) assert.ok(Math.abs(output[i] - input[i]) <= Math.abs(input[i]) * 1e-9);
  });
});

test('the compressor reduces a loud signal above full scale without a clip', () => {
  withFloat(() => {
    const core = new CompressorCore(RATE);
    core.configure({});
    const input = new Float64Array(FRAMES).fill(4), output = new Float64Array(FRAMES);
    core.process([input], [output], 0, FRAMES);
    assert.ok(output[FRAMES - 1] > 0.5 && output[FRAMES - 1] < 3.9);
  });
});

test('the bitcrusher cuts to the grid of its bits and nothing else in float-all mode', async () => {
  const { BitcrusherCore } = await import('../bitcrusher-core.mjs');
  const run = (x) => {
    const core = new BitcrusherCore(1), out = new Float64Array(1);
    core.configure({ bits: '8', downsample: '1', mix: '100' });
    core.process([Float64Array.of(x)], [out], 0, 1);
    return out[0];
  };
  assert.equal(run(1.5), 1);   // a 16-bit song clips at full scale
  assert.equal(run(3e-6), 0);   // below the first step of 8 bits: down to the grid
  withFloat(() => {
    assert.equal(run(1.5), Math.floor(1.5 * 32768 / 256) * 256 / 32768);
    assert.equal(run(-3e-6), -256 / 32768);   // floor, as the arithmetic shift
  });
});

test('a block with takes 16 in an ample 3 song keeps its 16-bit steps, a block with takes float in a 16-bit song leaves them out', () => {
  setFloatForBlock('all', undefined);
  assert.equal(floatAll(), true);
  setFloatForBlock('all', '16');
  assert.equal(floatAll(), false);
  assert.equal(step16(1.4), 1);
  setFloatForBlock('none', 'float');
  assert.equal(floatAll(), true);
  setFloatForBlock('none', undefined);
  assert.equal(floatAll(), false);
  setFloatForBlock('legacy', '"float"');
  assert.equal(floatAll(), true);
  setFloatAll(false);
});

test('the distortion shapes a quiet level without a step and a peak above full scale without a clip', async () => {
  const { DistortionCore } = await import('../distortion-core.mjs');
  const run = (value) => {
    const core = new DistortionCore(RATE, 1);
    core.configure({ drive: '0', tone: '16000' }, 4);
    const x = new Float32Array(FRAMES).fill(value), y = new Float32Array(FRAMES);
    core.process([x], [y], 0, FRAMES);
    return y[FRAMES - 1];
  };
  withFloat(() => {
    const quiet = run(1e-5);
    assert.ok(quiet > 0.99e-5 && quiet < 1.0001e-5, String(quiet));
    const loud = run(1.5);
    assert.ok(loud > 0.55 && loud < 0.65, String(loud));
  });
});

test('the distortion drive in float mode is the C# Q15 gain per 12 dB stage / 32768, not exp10Core', async () => {
  const { DistortionCore } = await import('../distortion-core.mjs');
  const { gainFromCentiDb } = await import('../fixed-math.mjs');
  const want = (centi) => {
    let g = 1;
    for (let left = centi; left > 0; left -= 1200) g *= gainFromCentiDb(Math.min(left, 1200)) / 32768;
    return g;
  };
  withFloat(() => {
    for (const drive of ['6', '12', '20.5', '36']) {
      const core = new DistortionCore(RATE, 1);
      core.configure({ drive }, 4);
      assert.equal(core.gain, want(Math.round(Number(drive) * 100)), drive);
    }
  });
  const core = new DistortionCore(RATE, 1);
  core.configure({ drive: '20.5' }, 4);
  assert.notEqual(core.gain, want(2050));   // an ample 2 song keeps exp10Core
});

test('peq 1.x keeps a -90 dBFS sine and a +12 dB peak in float mode, with double state', async () => {
  const { peqAudio } = await import('../clientside-peq.mjs');
  const params = { band1_enabled: 'off', band6_enabled: 'off', band3_type: 'peak', band3_hz: '1000', band3_gain: '12', band3_q: '1' };
  const make = (amp) => ({ sampleRate: RATE, channels: [Float32Array.from({ length: FRAMES }, (_, i) => amp * Math.sin(2 * Math.PI * 1000 * i / RATE))] });
  const peak = (a) => a.channels[0].reduce((m, v) => Math.max(m, Math.abs(v)), 0);
  const quiet = await withFloatAsync(() => peqAudio(make(3.16e-5), params));
  assert.ok(peak(quiet) > 3.16e-5 * 3.5 && peak(quiet) < 3.16e-5 * 4.5, String(peak(quiet)));
  assert.ok(new Set(quiet.channels[0]).size > 100, 'quiet sine is not on a 16-bit grid');
  const loud = await withFloatAsync(() => peqAudio(make(0.5), params));
  assert.ok(peak(loud) > 1.5, String(peak(loud)));
});

async function withFloatAsync(fn) { setFloatAll(true); try { return await fn(); } finally { setFloatAll(false); } }

test('filter 1.x keeps a -90 dBFS sine and a +12 dB peak in float mode, with the build Q15 coefficient', async () => {
  const { filterAudio } = await import('../clientside-filter.mjs');
  const { cutoffCoefficientCenti, pairCenti } = await import('../one-pole.mjs');
  // 101.3 Hz: at 100 Hz a period is 80 frames, so the output has only about 80 values, on the grid or not
  const make = (amp, hz) => ({ sampleRate: RATE, channels: [Float32Array.from({ length: FRAMES }, (_, i) => amp * Math.sin(2 * Math.PI * hz * i / RATE))] });
  const peak = (a) => a.channels[0].reduce((m, v) => Math.max(m, Math.abs(v)), 0);
  for (const params of [{ cutoff: '2000' }, { cutoff: '2000', resonance: '30' }, { cutoff: '2000', type: 'highpass' }]) {
    const hz = params.type === 'highpass' ? 3001.3 : 101.3;   // a sound the filter passes, so the peak test says something
    const quiet = await withFloatAsync(() => filterAudio(make(3.16e-5, hz), params, 120, 1));
    assert.ok(new Set(quiet.channels[0]).size > 200, JSON.stringify(params));
    const loud = await withFloatAsync(() => filterAudio(make(4, hz), params, 120, 1));
    assert.ok(peak(loud) > 1.5, JSON.stringify(params));
  }
  assert.ok(cutoffCoefficientCenti(pairCenti(200000, RATE), RATE) > 0);
});

test('delay, flanger and phaser keep a -90 dBFS sine and a +12 dB peak in float mode, no clip', async () => {
  const { delayAudio } = await import('../clientside-delay.mjs');
  const { modDelayAudio } = await import('../clientside-mod-delay.mjs');
  const { phaserAudio } = await import('../clientside-phaser.mjs');
  const make = (amp) => ({ sampleRate: RATE, channels: [Float32Array.from({ length: 8000 }, (_, i) => amp * Math.sin(2 * Math.PI * 300 * i / RATE))] });
  const peak = (a) => a.channels[0].reduce((m, v) => Math.max(m, Math.abs(v)), 0);
  const effects = {
    delay: (a) => delayAudio(a, { mix: '10', time: '100' }, undefined, 120, 1),
    flanger: (a) => modDelayAudio(a, { baseMs: 3, depthMs: 2, periodMs: 2000, feedback: 50, mix: 10 }),
    phaser: (a) => phaserAudio(a, { mix: '10' }, undefined, 120, 1),
  };
  for (const [name, run] of Object.entries(effects)) {
    const quiet = await withFloatAsync(() => run(make(3.16e-5)));
    assert.ok(new Set(quiet.channels[0]).size > 200, name);
    const loud = await withFloatAsync(() => run(make(4)));
    assert.ok(peak(loud) > 1.5, name);
  }
});

test('autotune float mode: the tracking mono is the plain mean, ample 2 keeps whole numbers', async () => {
  const { monoForTracking } = await import('../clientside-autotune.mjs');
  const left = Float32Array.of(1 / 32768, 3 / 32768), right = Float32Array.of(2 / 32768, 3 / 32768);
  assert.equal(monoForTracking([left, right])[0], 1 / 32768);
  setFloatAll(true);
  try { assert.equal(monoForTracking([left, right])[0], 1.5 / 32768); } finally { setFloatAll(false); }
});

test('pitch and stretch float mode: a -90 dBFS sine is not put on the 16-bit grid', async () => {
  const { stretchChannel } = await import('../stretch-core.mjs');
  const { pitchChannel } = await import('../pitch-core.mjs');
  const rate = 8000, input = Float32Array.from({ length: 8000 }, (_, i) => 3.16e-5 * Math.sin(2 * Math.PI * 200 * i / rate));
  setFloatAll(true);
  try {
    const stretched = stretchChannel(input, 150, rate), shifted = pitchChannel(input, 200, rate, 'wsola');
    for (const out of [stretched, shifted]) {
      assert.ok(out.some((v) => v !== 0 && Math.abs(v * 32768 - Math.round(v * 32768)) > 1e-3));
    }
    assert.deepEqual(stretchChannel(input, 100, rate), input);
  } finally { setFloatAll(false); }
});

test('reverb float mode: a -90 dBFS sine keeps its tail unrounded, ample 2 stays on the 16-bit grid', async () => {
  const { processReverbBuffer } = await import('../clientside-reverb.mjs');
  const rate = 8000, input = Float32Array.from({ length: 4000 }, (_, i) => 3.16e-5 * Math.sin(2 * Math.PI * 200 * i / rate));
  setFloatAll(true);
  try {
    const [left] = processReverbBuffer([input], { size: '50', decay: '60', mix: '50' }, rate);
    assert.ok(left.some((v) => v !== 0 && Math.abs(v * 32768 - Math.round(v * 32768)) > 1e-3));
  } finally { setFloatAll(false); }
});

test('the grids of the live worklets: ample 2 puts a sample on the 16-bit grid, float mode copies it', async () => {
  const { gridRound, gridClipped, gridClippedFloat, to16Block, toSampleBlock } = await import('../sample-grid.mjs');
  const src = Float64Array.from([0.1234567, -0.7654321, 1.5, 3e-6]);
  for (const fn of [gridRound, gridClipped, to16Block, gridClippedFloat]) {
    const grid = new Float64Array(4), plain = new Float64Array(4);
    fn(src, grid, 0, 4);
    assert.ok(grid.every((v, i) => Math.abs(v * 32768 - Math.round(v * 32768)) < 1e-9), fn.name + ' puts the sample on the grid in ample 2');
    withFloat(() => fn(src, plain, 0, 4));
    sameSamples([...plain], [...src].map((v) => (fn === gridClippedFloat ? Math.fround(v) : v)), fn.name + ' leaves it as it is in float mode');
  }
  const data = Float64Array.from(src);
  withFloat(() => toSampleBlock(data, 0, 4));
  sameSamples([...data], [...src]);
  toSampleBlock(data, 0, 4);
  assert.ok(data[3] === 0 && data[2] === 32767 / 32768);
});

test('the nectar and alien twins keep a quiet sound unrounded in float mode', async () => {
  const { grid16, to16: nectar16 } = await import('../nectar-stage.mjs');
  assert.equal(grid16(3e-6), 0);
  assert.equal(nectar16(3e-6), 0);
  withFloat(() => {
    assert.equal(grid16(3e-6), 3e-6);
    assert.equal(nectar16(3e-6), 3e-6);
  });
});

test('macro and region-merge make float takes in ample 3 only (twin of TakePrecision)', async () => {
  const { makesFloat } = await import('../take-precision.mjs');
  for (const type of ['macro', 'region-merge']) {
    assert.equal(makesFloat(type, false, 'all'), true);
    assert.equal(makesFloat(type, false, 'legacy'), false);
    assert.equal(makesFloat(type, false, 'none'), false);
  }
});

test('the macro float stage is fround(x * gain / 32768) and keeps what the 16-bit stage clips', async () => {
  const { instrumentFloatSample } = await import('../instrument-float.mjs');
  const gain = 4 * 32768;
  assert.equal(instrumentFloatSample(0.75, gain), Math.fround((0.75 * gain) / 32768));
  assert.ok(instrumentFloatSample(0.75, gain) > 2.9);
});
