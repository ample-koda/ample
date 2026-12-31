import test from 'node:test';
import assert from 'node:assert/strict';
import { volumeAudio } from '../clientside-volume.mjs';
import { sameChannels } from './sample-compare.mjs';
import { volumeCurve, gainQ15Wide, automationFocus, faderGain, faderQ15 } from '../volume-auto.mjs';

test('volume applies common/channel gain, mono fold and output mutes (decimals kept, as the server)', () => {
  const audio = { sampleRate: 1, channels: [Float32Array.of(0.5), Float32Array.of(-0.5)] };
  const result = volumeAudio(audio, { gain: '6 dB', left_gain: '0 dB', right_gain: '-12 dB', mono: 'off', left: 'on', right: 'on' });
  assert.ok(Math.abs(result.channels[0][0] - 0.5 * 65381 / 32768) < 1e-6, 'a 6 dB gain');
  assert.ok(Math.abs(result.channels[1][0] + 0.5 * 65381 / 32768 * 8231 / 32768) < 1e-6);
  const mono = volumeAudio(audio, { mono: 'on', left: 'on', right: 'off' });
  assert.equal(mono.channels[0][0], 0);
  assert.equal(mono.channels[1][0], 0);
  assert.equal(volumeAudio(audio, { enabled: 'off' }), audio);
});

test('an automated gain is the server curve: points joined by straight lines in the gain, not in dB', () => {
  const rate = 1000, bar = 2000, curve = volumeCurve('auto(1:0, 2:-18)', bar, rate, 1);
  assert.equal(curve(0), 1);
  assert.equal(curve(bar), gainQ15Wide(-18) / 32768);
  assert.ok(Math.abs(curve(bar / 2) - (1 + gainQ15Wide(-18) / 32768) / 2) < 1e-4, 'halfway is about -5 dB, not -9');
  assert.equal(volumeCurve('auto(2:-6)', bar, rate, 1)(10), gainQ15Wide(-6) / 32768, 'before the first point it is the first value');
  assert.equal(volumeCurve('auto(1:0, 2:-18)', bar, rate, 2)(0), gainQ15Wide(-18) / 32768, 'a take that starts at bar 2 is counted from the song');
  assert.equal(volumeCurve('-6 dB', bar, rate, 1), null);
});

test('fades: the Q15 amount of the server, equal power with an integer square root', () => {
  const rate = 1000, bar = 2000, fade = volumeCurve('fadein(1s, 2s, equal)', bar, rate, 1);
  assert.equal(fade(1000), 0); assert.equal(fade(2000), Math.floor(Math.sqrt(16384 * 32768)) / 32768); assert.equal(fade(3000), 1); assert.equal(fade(5000), 1);
  const out = volumeCurve('fadeout(2s, 1s, exp)', bar, rate, 1);
  assert.equal(out(2000), 1); assert.equal(out(3000), 0); assert.equal(out(2500), Math.floor(16384 * 16384 / 32768) / 32768);
  assert.equal(volumeCurve('fadein(0.5, 1)', bar, rate, 1), null, 'a bar position below 1 is not read by the server either');
  assert.equal(automationFocus('fadein(5.65s, 0.064s, lin)', bar, 44100), Math.floor(5.65 * 44100));
});

test('the automated volume is applied per sample', () => {
  const audio = { sampleRate: 1000, channels: [new Float32Array(3000).fill(0.5), new Float32Array(3000).fill(0.5)] };
  const result = volumeAudio(audio, { gain: 'fadein(1s, 1s, lin)', left: 'on', right: 'on' }, 120, 1);
  assert.equal(result.channels[0][500], 0); assert.ok(Math.abs(result.channels[0][1500] - 0.25) < 1e-4); assert.equal(result.channels[1][2500], 0.5);
});

test('fader nectar: 37.5 % is -16.73 dB, linear 50 % is half, 100 % or nothing is no fader', () => {
  assert.ok(Math.abs(20 * Math.log10(faderQ15(3750, true) / 32768) + 16.73) < 0.01);
  assert.equal(faderQ15(10000, true), 32768);
  assert.equal(faderQ15(5000, false), 16384);
  assert.equal(faderGain('100 %', 'nectar', 2000, 1000), null);
  assert.equal(faderGain('', 'nectar', 2000, 1000), null);
  assert.equal(faderGain('37.5 %', 'nectar', 2000, 1000), faderQ15(3750, true));
  assert.throws(() => faderGain('fadein(1, 1)', 'nectar', 2000, 1000), /not a fade/);
  const audio = { sampleRate: 1000, channels: [Float32Array.of(0.5), Float32Array.of(0.5)] };
  const out = volumeAudio(audio, { gain: '0 dB', fader: '37.5 %', 'fader-curve': 'nectar' });
  assert.equal(out.channels[0][0], 0.5 * faderQ15(3750, true) / 32768);
  sameChannels(volumeAudio(audio, { gain: '-3 dB', fader: '100 %', 'fader-curve': 'nectar' }).channels, volumeAudio(audio, { gain: '-3 dB' }).channels);
});

test('an automated fader moves in a straight line in knob space at every sample and stays flat against the law over 35 dB', () => {
  const rate = 1000, bar = 2000, bars = 8, fader = faderGain('auto(1:100, 9:6.82)', 'nectar', bar, rate);
  const law = (x) => (11 ** x - 1) / 10, errors = [];
  for (let b = 0; b < bars; b++) {
    let rendered = 0, predicted = 0;
    for (let i = b * bar; i < (b + 1) * bar; i++) {
      const x = (100 + (6.82 - 100) * i / (bars * bar)) / 100;
      rendered += (fader(i) / 32768) ** 2; predicted += law(x) ** 2;
    }
    errors.push(10 * Math.log10(rendered / predicted));
  }
  assert.ok(Math.max(...errors) - Math.min(...errors) <= 0.01, `flat: ${errors.map((e) => e.toFixed(4))}`);
  assert.ok(Math.abs(20 * Math.log10(fader(bars * bar) / 32768) + 35) < 0.1, 'the end is 35 dB down');
  const late = faderGain('auto(1:100, 9:6.82)', 'nectar', bar, rate, 3);
  assert.equal(late(10), fader(2 * bar + 10), 'a take from bar 3 reads the song clock');
});

test('a fader steered by a control follows its points (whole percents) as the server reads ctl:fader', () => {
  const rate = 1000, bar = 2000, points = [{ sample: 0, value: 100 }, { sample: 2 * bar, value: 50 }];
  const steered = faderGain(points, 'nectar', bar, rate), written = faderGain('auto(1:100, 3:50)', 'nectar', bar, rate);
  assert.equal(typeof steered, 'function', 'the points are heard');
  for (const i of [0, 1, bar, 2 * bar - 1, 2 * bar, 3 * bar]) assert.equal(steered(i), written(i), `sample ${i}`);
  assert.equal(steered(2 * bar), faderQ15(5000, true));
  assert.equal(faderGain([], 'nectar', bar, rate), null, 'no points: no fader');
  const audio = { sampleRate: rate, channels: [new Float32Array(3 * bar).fill(0.5), new Float32Array(3 * bar).fill(0.5)] };
  const out = volumeAudio(audio, { gain: '0 dB', fader: points, 'fader-curve': 'nectar' }, 120, 1);
  assert.equal(out.channels[0][2 * bar], 0.5 * faderQ15(5000, true) / 32768, 'volumeAudio hears the points');
});

test('float takes: a fixed fader is folded into the gain (VolumeRenderer), a moving one is applied per sample, no clip', () => {
  const audio = { sampleRate: 4, channels: [Float32Array.of(1.5, 1.5, 1.5, 1.5), Float32Array.of(-0.5, -0.5, -0.5, -0.5)] };
  const plain = volumeAudio(audio, { gain: '6 dB' }, 120, 1, true);
  const fixed = volumeAudio(audio, { gain: '6 dB', fader: '37.5 %', 'fader-curve': 'nectar' }, 120, 1, true);
  const q = Math.trunc(65381 * faderQ15(3750, true) / 32768);
  assert.ok(Math.abs(fixed.channels[0][0] - 1.5 * q / 32768) < 1e-6, `${fixed.channels[0][0]} vs ${1.5 * q / 32768}`);
  assert.ok(plain.channels[0][0] > 1, 'a float take is not clipped');
  assert.equal(volumeAudio(audio, { gain: '6 dB', fader: '100 %' }, 120, 1, true).channels[0][0], plain.channels[0][0]);
  const moving = volumeAudio(audio, { fader: 'auto(1:100, 2:0)' }, 120, 1, true);
  assert.ok(moving.channels[0][0] > 1, 'a moving fader keeps the float');
});

test('a curve of a loop that begins before the block holds its first value until the block begins', () => {
  const at = volumeCurve('auto(1:-24, 3:0)', 100, 100, -3), own = volumeCurve('auto(1:-24, 3:0)', 100, 100, 1);
  assert.equal(at(0), own(0));
  assert.equal(at(400), own(0));   // the fifth bar of the loop is the first of the block
  assert.equal(at(500), own(100));
  assert.equal(at(600), 1);
});
