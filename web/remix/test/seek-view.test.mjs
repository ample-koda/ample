import { test } from 'node:test';
import assert from 'node:assert/strict';
import { SEEK_BARS, SEEK_MAX, barAt, barCount, barSeconds, moveTime, seekSpan, seekWindow, zoomOf } from '../seek-view.mjs';

const near = (actual, expected, what) => assert.ok(Math.abs(actual - expected) < 1e-6, `${what}: ${actual} is not ${expected}`);

test('a bar lasts as long as the tempo and meter of the composition line say', () => {
  near(barSeconds('composition "x" { ample 1  tempo 175 }'), 4 * 60 / 175, '4/4 at 175');
  near(barSeconds('composition "x" { tempo 120  meter 3/4 }'), 1.5, '3/4 at 120');
  near(barSeconds('composition "x" { tempo 90  meter 6/8 }'), 2, '6/8 at 90');
  near(barSeconds(''), 2, 'nothing written: 4/4 at 120');
});

test('the band shows the whole song at its own height and 8 bars at full height, on a log scale in between', () => {
  const song = { base: 48, duration: 82.3, bar: 4 * 60 / 175 };
  near(seekSpan({ ...song, height: 48 }), 82.3, 'own height');
  near(seekSpan({ ...song, height: SEEK_MAX }), SEEK_BARS * song.bar, 'full height');
  near(seekSpan({ ...song, height: 400 }), SEEK_BARS * song.bar, 'never past full height');
  const middle = seekSpan({ ...song, height: (48 + SEEK_MAX) / 2 });
  near(middle, Math.sqrt(82.3 * SEEK_BARS * song.bar), 'half way: the geometric mean');
  let last = Infinity;
  for (let h = 48; h <= SEEK_MAX; h += 4) { const span = seekSpan({ ...song, height: h }); assert.ok(span <= last + 1e-9, `higher is never wider (${h})`); last = span; }
  near(seekSpan({ base: 48, duration: 10, bar: 2.4, height: SEEK_MAX }), 10, 'a song shorter than 8 bars stays whole');
  assert.equal(seekSpan({ base: 48, duration: 0, bar: 2, height: 100 }), 0);
  assert.equal(zoomOf(20, 48), 0);
  assert.equal(zoomOf(SEEK_MAX, 48), 1);
});

test('the window keeps the time under the thumb and stays inside the song', () => {
  assert.deepEqual(seekWindow({ time: 40, span: 100, duration: 80, x: 10, width: 400 }), { from: 0, to: 80 });
  const w = seekWindow({ time: 40, span: 10, duration: 80, x: 100, width: 400 });
  near(w.from, 37.5, 'a quarter in');
  near(w.to, 47.5, 'to');
  near(seekWindow({ time: 1, span: 10, duration: 80, x: 300, width: 400 }).from, 0, 'not before the start');
  near(seekWindow({ time: 79, span: 10, duration: 80, x: 0, width: 400 }).to, 80, 'not past the end');
});

test('a move of the thumb moves the time by its share of what the band shows', () => {
  near(moveTime({ time: 10, dx: 100, span: 80, width: 400, duration: 80 }), 30, 'whole song');
  near(moveTime({ time: 10, dx: 100, span: 8, width: 400, duration: 80 }), 12, 'zoomed in');
  near(moveTime({ time: 10, dx: -500, span: 80, width: 400, duration: 80 }), 0, 'not before the start');
  near(moveTime({ time: 79, dx: 500, span: 80, width: 400, duration: 80 }), 80, 'not past the end');
});

test('the bar of a time, and the bars of a sound with a short tail', () => {
  assert.equal(barAt(0, 2), 1);
  assert.equal(barAt(1.999, 2), 1);
  assert.equal(barAt(2, 2), 2);
  assert.equal(barCount(82.311, 4 * 60 / 175), 60, 'a reverb tail is not a 61st bar');
  assert.equal(barCount(120, 2), 60);
  assert.equal(barCount(0, 2), 0);
});
