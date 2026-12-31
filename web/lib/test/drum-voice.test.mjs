import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { cutoffText, renderDrumVoice, drumPattern, drumVoiceOf, DRUM_VOICE_PRESETS } from '../drum-voice.mjs';
import { sameSamples } from './sample-compare.mjs';
import { EXACT } from '../sample-math.mjs';

// The shared corpus of the drum voices (NT9); tests/Ample.Audio.Tests/DrumVoiceTests.cs reads the same file.
const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/drum-voice/cases.json', import.meta.url), 'utf8'));

test('every preset and changed voice of the corpus gives the same samples', () => {
  for (const c of corpus.cases) {
    const o = renderDrumVoice({ ...(c.preset ? DRUM_VOICE_PRESETS[c.preset] : {}), ...(c.changes ?? {}) }, c.velocity, corpus.rate, BigInt(corpus.seed), EXACT);   // the engine's maths (DrumVoice.cs)
    assert.equal(o.length, c.frames, c.id);
    assert.ok(Math.abs(Math.sqrt(o.reduce((s, x) => s + x * x, 0) / o.length) - c.rms) <= 1e-9, `${c.id} rms`);
    c.head.forEach((x, i) => assert.ok(Math.abs(o[i] - x) <= 1e-9, `${c.id} ${i}`));
    c.every97.forEach((x, i) => assert.ok(Math.abs(o[i * 97] - x) <= 1e-9, `${c.id} ${i * 97}`));
  }
});

test('a drum voice is the same for its seed and another seed gives other noise', () => {
  const hat = DRUM_VOICE_PRESETS['808-hat'];
  sameSamples(renderDrumVoice(hat, 100, 44100, 3n, EXACT), renderDrumVoice(hat, 100, 44100, 3n, EXACT));
  assert.notDeepEqual(renderDrumVoice(hat, 100, 44100, 3n, EXACT), renderDrumVoice(hat, 100, 44100, 4n, EXACT));
});

test('the step row puts the hit on every step that is on (twin of DrumVoice.Pattern)', () => {
  // 120 BPM at 8 Hz: a sixteenth is one frame
  assert.deepEqual(Array.from(drumPattern([1, 0.5], [true, false, true, false], 120, 8)), [1, 0.5, 1, 0.5, 0, 0]);
  assert.deepEqual(Array.from(drumPattern([1, 0.5, 0.25], [true, true], 120, 8)), [1, 1.5, 0.75, 0.25, 0]);   // overlapping hits are added
  assert.equal(drumPattern([1], [false, false], 120, 44100).length, 2 * 5513 + 1);
});

test('a cutoff that sweeps keeps the end of its sweep when its start is written (twin of DrumVoiceKnobs.Write, #3294)', () => {
  const swept = drumVoiceOf({ cutoff: '2200Hz..190Hz' });
  assert.equal(cutoffText(swept, '1500 Hz'), '1500Hz..190Hz');
  assert.equal(drumVoiceOf({ cutoff: cutoffText(swept, '1500 Hz') }).noiseCutoffEnd, 190);
  assert.equal(cutoffText(drumVoiceOf({ cutoff: '2200 Hz' }), '1500 Hz'), '1500 Hz');   // a fixed cutoff stays one
});

test('every control of the drum voice panel that writes the cutoff goes through cutoffText', () => {
  const panel = readFileSync(new URL('../../app/studio/panels/drum-voice.js', import.meta.url), 'utf8');
  assert.equal(panel.match(/cutoffText\(/g)?.length, 2);   // the knob and Randomize a little
});

test('the drum voice panel shows the gain of a voice and has a knob for it, and no other knob writes it', () => {
  const panel = readFileSync(new URL('../../app/studio/panels/drum-voice.js', import.meta.url), 'utf8');
  assert.match(panel, /gain: `\$\{spec\.gainDb \?\? 0\} dB`/);
  assert.equal(panel.match(/'gain', 'Gain', -60, 24, 'dB'/g)?.length, 1);
  assert.equal(drumVoiceOf({ preset: '909-kick', gain: '-4 dB', level: '3 dB' }).gainDb, -4);
});
