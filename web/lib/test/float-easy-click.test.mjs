import test from 'node:test';
import assert from 'node:assert/strict';
import { clickBars } from '../clientside-click.mjs';
import { setFloatAll } from '../float-all.mjs';

// the click has no input: one bar at 44.1 kHz gives the bursts; the level is checked, not a -90 dB input
const off = (x) => Math.abs(x * 32768 - Math.round(x * 32768)) > 1e-3;

test('in float-all mode the bursts keep their level off the 16-bit grid', () => {
  setFloatAll(true);
  try {
    const y = clickBars({ accent: 'on' }, 1, 44100, 44100);   // at 8 kHz the burst is 200 frames and every level is whole
    assert.ok([...y].some((v) => v !== 0 && off(v)));
    assert.ok([...y].every((v) => Math.abs(v) <= 16000 / 32768 + 1e-6));
  } finally {
    setFloatAll(false);
  }
});

test('in a 16-bit song the bursts are whole steps', () => {
  const y = clickBars({ accent: 'on' }, 1, 800, 8000);
  assert.ok([...y].every((v) => !off(v)));
});
