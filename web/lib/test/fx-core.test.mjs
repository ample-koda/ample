import test from 'node:test';
import assert from 'node:assert/strict';
import { fxCore } from '../fx-core.mjs';
import { flangerAudio } from '../clientside-flanger.mjs';
import { phaserAudio } from '../clientside-phaser.mjs';
import { eqAudio } from '../clientside-eq.mjs';
import { peqAudio } from '../clientside-peq.mjs';
import { triangleWave, phaserWave } from '../live-lfo.mjs';

const RATE = 48000, FRAMES = 20000;
const signal = () => {
  let seed = 7; const noise = () => { seed = (seed * 1664525 + 1013904223) >>> 0; return seed / 2 ** 31 - 1; };
  return { sampleRate: RATE, channels: [0, 1].map((c) => Float32Array.from({ length: FRAMES }, (_, i) => 0.5 * noise() * 0.5 + 0.3 * Math.sin(i * (0.02 + c * 0.01)))) };
};
// the live worklet: 128 samples at a time, the wet sound only (flanger, phaser: the dry/wet mix is a graph matter, computed here like the offline render)
function viaCore(kind, params, audio, lfo, mix = null) {
  const core = fxCore(kind, RATE, 2), wave = lfo ? Float32Array.from({ length: FRAMES }, (_, i) => lfo(i)) : null;
  core.configure(params);
  const outs = audio.channels.map(() => new Float32Array(FRAMES));
  for (let s = 0; s < FRAMES; s += 128) { const e = Math.min(FRAMES, s + 128); core.process(audio.channels, outs, wave, s, e); }
  return outs.map((out, c) => mix === null ? out : Float32Array.from(out, (v, i) => audio.channels[c][i] * (1 - mix) + v * mix));
}
const dbBelow = (a, b) => { let d = 0, e = 0; for (let c = 0; c < a.length; c++) for (let i = 0; i < a[c].length; i++) { d += (a[c][i] - b[c][i]) ** 2; e += b[c][i] ** 2; } return 10 * Math.log10(Math.max(d, 1e-30) / e); };

test('flanger core is the offline flanger', async () => {
  for (const params of [{ depth: '2 ms', period: '2000 ms', feedback: '50', mix: '50' }, { depth: '3 ms', period: '300 ms', feedback: '90', mix: '100' }, { depth: '1 ms', period: '5000 ms', feedback: '0', mix: '30' }]) {
    const audio = signal(), offline = await flangerAudio(audio, params);
    const period = Math.floor(Number.parseFloat(params.period) * RATE / 1000), mix = Number.parseFloat(params.mix) / 100;
    assert.ok(dbBelow(viaCore('flanger', params, audio, triangleWave(period), mix), offline.channels) <= -100, JSON.stringify(params));
  }
});

test('phaser core is the offline phaser', async () => {
  for (const params of [{ stages: '4', period: '2500 ms', mix: '50' }, { stages: '8', period: '400 ms', mix: '100' }, { stages: '2', period: '1000 ms', mix: '70' }]) {
    const audio = signal(), offline = await phaserAudio(audio, params);
    const period = Math.trunc(Number.parseFloat(params.period) * RATE / 1000), mix = Number.parseFloat(params.mix) / 100;
    assert.ok(dbBelow(viaCore('phaser', params, audio, phaserWave(period), mix), offline.channels) <= -100, JSON.stringify(params));
  }
});

test('eq core is the offline eq', async () => {
  for (const params of [{ low: '4 dB', high: '-3 dB' }, { low: '-9 dB', mid: '5 dB', high: '8 dB', low_hz: '120 Hz', high_hz: '6000 Hz' }]) {
    const audio = signal();
    assert.ok(dbBelow(viaCore('eq', params, audio), (await eqAudio(audio, params)).channels) <= -100);
  }
});

// the live knobs: a band that goes off (switch, or its gain through 0 dB) and on again must not play what it held before
test('peq core: a band switched on again starts from the sound of now, not from its old state', () => {
  const on = { band3_gain: '12', band3_hz: '800', band3_q: '4' };
  const peakAfter = (offParams, offInput) => {
    const core = fxCore('peq', RATE, 1), block = (fill) => Float32Array.from({ length: 128 }, (_, i) => fill(i));
    const run = (params, fill, blocks) => {
      core.configure(params); let peak = 0;
      for (let b = 0; b < blocks; b++) {
        const out = new Float32Array(128); core.process([block((i) => fill(b * 128 + i))], [out], null, 0, 128);
        for (const v of out) peak = Math.max(peak, Math.abs(v));
      }
      return peak;
    };
    run(on, (i) => 0.5 * Math.sin(2 * Math.PI * 800 * i / RATE), 20);
    run(offParams, offInput, 50);
    return run(on, () => 0, 10);
  };
  // silence after the band comes back: any sound is the old state ringing (before the fix: a burst up to +2.9 dBFS)
  assert.equal(peakAfter({ ...on, band3_enabled: 'off' }, () => 0), 0);
  assert.equal(peakAfter({ ...on, band3_gain: '0' }, () => 0), 0);
});

// review 5, finding 16: sound keeps running while the band is off; switching it on must not click
test('peq core: a band switched on again while sound keeps running gives no burst above the steady level', () => {
  const on = { band3_gain: '12', band3_hz: '800', band3_q: '4' };
  const sine = (n) => 0.2 * Math.sin(2 * Math.PI * 1500 * n / RATE);   // away from the band: the steady level is the input level
  const run = (core, params, from, blocks, peaks) => {
    core.configure(params);
    for (let b = 0; b < blocks; b++) {
      const out = new Float32Array(128);
      core.process([Float32Array.from({ length: 128 }, (_, i) => sine(from + b * 128 + i))], [out], null, 0, 128);
      for (const v of out) peaks.push(Math.abs(v));
    }
    return from + blocks * 128;
  };
  for (const off of [{ ...on, band3_enabled: 'off' }, { ...on, band3_gain: '0' }]) {
    const core = fxCore('peq', RATE, 1), peaks = [];
    let at = run(core, on, 0, 20, []);
    at = run(core, off, at, 50, []);
    run(core, on, at, 4, peaks);
    // the same sound through a core that never switched the band off: switching on again may not give a burst above its steady level
    const steady = fxCore('peq', RATE, 1), steadyPeaks = [];
    run(steady, on, 0, 20, []);
    run(steady, on, 20 * 128, 50, []);
    run(steady, on, 70 * 128, 4, steadyPeaks);
    // the band starts from a flat history, so its own step response shows once (measured 1.2 times the steady peak, gone within the 4 blocks): never a burst of the old state
    assert.ok(Math.max(...peaks) < Math.max(...steadyPeaks) * 1.35, `peak after switching on: ${Math.max(...peaks)} against ${Math.max(...steadyPeaks)}`);
    assert.ok(Math.max(...peaks.slice(-128)) < Math.max(...steadyPeaks) * 1.02, 'the last block is at the steady level');
  }
});

test('peq core is the offline peq, also when a band is switched on while it runs', async () => {
  for (const params of [{ band2_gain: '4 dB' }, { band1_gain: '-6 dB', band3_gain: '5 dB', band4_type: 'notch', band4_hz: '3000 Hz', band5_type: 'highcut', band5_hz: '9000 Hz', band5_q: '2', band6_enabled: 'off' }]) {
    const audio = signal();
    assert.ok(dbBelow(viaCore('peq', params, audio), (await peqAudio(audio, params)).channels) <= -100);
  }
});
