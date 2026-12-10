import test from 'node:test';
import assert from 'node:assert/strict';
import { renderSynthNotes } from '../synth-core.mjs';
import { createHash } from 'node:crypto';
import { renderSynthOne } from '../synth-one.mjs';
import { sameSamples } from './sample-compare.mjs';

const energy = (a, from, count) => { let s = 0; for (let i = from; i < from + count; i++) s += a[i] * a[i]; return s; };

test('an auto(...) curve on the cutoff opens the sound in the second bar, as the build does', () => {
  const rate = 16000, notes = [{ bar: 1, beat: 0, beats: 8, pitch: 45, velocity: 100 }];
  const [open] = renderSynthNotes(notes, { wave: 'saw', cutoff: 'auto(1:200, 2:6000)' }, rate, 1, 2, rate * 2);
  const [shut] = renderSynthNotes(notes, { wave: 'saw', cutoff: '200' }, rate, 1, 2, rate * 2);
  assert.ok(energy(open, rate * 2 + 2000, 4000) > 1.3 * energy(shut, rate * 2 + 2000, 4000));
  assert.ok(energy(open, 2000, 4000) < energy(open, rate * 2 + 2000, 4000));
});

test('a curve on the detune: 0 equals leaving it out, a flat curve is the fixed detune, a moving one changes the sound', () => {
  const rate = 16000, notes = [{ bar: 1, beat: 0, beats: 4, pitch: 45, velocity: 100 }];
  const render = (detune) => Array.from(renderSynthNotes(notes, { wave: 'saw', ...(detune === undefined ? {} : { detune }) }, rate, 1, 2, rate * 2)[0]);
  assert.deepEqual(render('auto(1:0, 3:0)'), render(undefined));
  const fixed = render('12'), flat = render('auto(1:12, 3:12)');
  assert.ok(fixed.every((v, i) => Math.abs(v - flat[i]) < 1e-3), 'the curve adds its phase per sample: the same sound within float rounding');
  const moving = render('auto(1:0, 2:30)');
  assert.ok(moving.some((v, i) => Math.abs(v - fixed[i]) > 1e-2) && moving.some((v, i) => Math.abs(v - render(undefined)[i]) > 1e-2));
});

test('a curve that stays put equals the fixed cutoff', () => {
  const rate = 16000, notes = [{ bar: 1, beat: 0, beats: 4, pitch: 45, velocity: 100 }];
  const [a] = renderSynthNotes(notes, { wave: 'saw', cutoff: 'auto(1:1000, 3:1000)' }, rate, 1, 2, rate * 2);
  const [b] = renderSynthNotes(notes, { wave: 'saw', cutoff: '1000' }, rate, 1, 2, rate * 2);
  sameSamples(Array.from(a), Array.from(b));
});

test('a curve on the gain fades the sound in, and an lfo moves the cutoff', () => {
  const rate = 16000, notes = [{ bar: 1, beat: 0, beats: 8, pitch: 45, velocity: 100 }], per = rate * 2;
  const [fade] = renderSynthNotes(notes, { wave: 'saw', cutoff: '8000', gain: 'auto(1:-40, 2:-6)' }, rate, 1, 2, per);
  assert.ok(energy(fade, per + 2000, 4000) > 20 * energy(fade, 2000, 4000));
  const [moving] = renderSynthNotes(notes, { wave: 'saw', cutoff: 'lfo(2, 200, 6000)' }, rate, 1, 2, per);
  const [shut] = renderSynthNotes(notes, { wave: 'saw', cutoff: '200' }, rate, 1, 2, per);
  assert.ok(energy(moving, 0, 64000) > 1.2 * energy(shut, 0, 64000));
});

test('a moving detune curve gives the build\'s samples (the hash DetuneAndCrushCurveTests.MovingDetuneSha256 pins for the C# take)', () => {
  // the same song: a whole note A3 in bar 2 of 3, saw, detune auto(1:0, 3:30.5) (15.25 to 30.5 cents over the note), 44100 Hz, 88200 samples a bar
  const notes = [{ bar: 2, beat: 0, beats: 4, pitch: 57, velocity: 100 }], at = { rate: 44100, firstBar: 1, bars: 3, samplesPerBar: 88200 };
  const hash = (detune) => createHash('sha256').update(Buffer.from(Int16Array.from(renderSynthOne(notes, { wave: 'saw', detune }, at).left).buffer)).digest('hex');
  assert.equal(hash('auto(1:0, 3:30.5)'), '0747cbf24e6d506cd3d7b7f99c2f2b46df0031d7f151bf1c66fe792adffa9b5c');
  assert.notEqual(hash('20'), '0747cbf24e6d506cd3d7b7f99c2f2b46df0031d7f151bf1c66fe792adffa9b5c');
});
