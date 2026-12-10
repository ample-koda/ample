// The synth sound of a drums lane runs at the tempo of the song (samples per bar of the song), as DrumSynthSounds does on the server.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { synthAtNote } from '../drum-synth-sound.mjs';

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8')).sections;
const lines = ['synth bell {', '  osc 1 { wave sine }', '  amp { attack 1 ms  release 100 ms }', '}'];
const note = (extra) => synthAtNote({ block: { name: 'bell', params: {}, sections: { lines, header: 0, specs }, seed: 1 }, pitch: 60, frames: 3000, rate: 16000, ...extra });

test('the sound is frames + rate / 2 long at any tempo, also when the bar of the song is shorter than the sound', () => {
  for (const bpm of [30, 120, 400]) assert.equal(note({ bpm })?.length, 3000 + 8000, `bpm ${bpm}`);
});

test('a shorter bar of the song gives the same note in more bars (the note length does not depend on the tempo)', () => {
  const slow = note({ samplesPerBar: 32000 }), fast = note({ samplesPerBar: 2000 });
  assert.equal(slow.length, fast.length);
  assert.ok(slow.some((v) => v !== 0));
  const lastNonZero = (a) => { let i = a.length - 1; while (i > 0 && Math.abs(a[i]) < 200) i--; return i; };
  assert.ok(Math.abs(lastNonZero(slow) - lastNonZero(fast)) < 400);
});
