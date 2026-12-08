import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { beatFrames } from '../note-frames.mjs';

// The shared corpus of the frames of a length in beats (tools/gen-note-frames-corpus.mjs); tests/Ample.Audio.Tests/NoteFramesTests.cs reads the same file with decimal.
const { cases } = JSON.parse(readFileSync(new URL('../../../spec-tests/note-frames/cases.json', import.meta.url), 'utf8'));

test('the frames of a length in beats are the exact truncated value, also at half a frame and a hair under a whole frame', () => {
  assert.ok(cases.length > 500);
  for (const c of cases) assert.equal(beatFrames(Number(c.beats), c.samplesPerBar, Number(c.beatsPerBar)), c.frames, `${c.beats} beats of ${c.samplesPerBar} per ${c.beatsPerBar}`);
});

test('a float product that lands a hair under or over a whole frame does not move the note', () => {
  assert.equal(beatFrames(0.000861678, 88200, 4), 18);   // 18.9999999 frames: the old +1e-7 made it 19
  assert.equal(beatFrames(0.1, 88200, 4), 2205);
  assert.equal(beatFrames(2, 88201, 4), 44100);          // 44100.5 frames: a cast truncates
});
