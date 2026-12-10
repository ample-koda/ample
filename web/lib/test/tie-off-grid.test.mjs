// A tied note sustains over the bar line wherever its first piece starts (twin of tests/Ample.Engine.Tests/TieOffGridTests.cs, plan/findings.md 2026-12-07).
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { renderSynth2Channels } from '../clientside-synth2.mjs';
import { renderSynthOne, synthOneVoices } from '../synth-one.mjs';
import { tieHeads } from '../voice-sampler.mjs';
import { tieContinues, beatFrames, tieFramesOf, TIE_JOIN_FRAMES } from '../note-frames.mjs';

const template = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8'));
const song = 'composition "s" { ample 1  tempo 120 }\n\nsynth lead {\n  gain -6 dB\n  osc 1 { wave saw }\n  filter 1 { type lowpass  cutoff 2000 Hz }\n}\n';
const lines = song.split('\n'), header = 2;
// 8000 frames a beat: 0.0133 beat is 106.4 frames and 3.9867 beats 31893.6, so the first piece ends one frame before the bar line
const late = 0.0133, rate = 16000, samplesPerBar = 32000;
const render = (notes) => renderSynth2Channels({ lines, header, block: 'lead', specs: template.sections, notes, rate, firstBar: 1, bars: 3, samplesPerBar, bpm: 120 });
// the first sample where two renders differ (-1: none); a plain deepEqual of two takes prints a diff of every sample when it fails
const firstDiff = (a, b) => { for (const k of ['left', 'right']) { const i = a[k].findIndex((v, j) => v !== b[k][j]); if (i >= 0) return i; } return -1; };
const tied = (tie) => [
  { bar: 1, beat: late, beats: 4 - late, pitch: 48, velocity: 100 },
  { bar: 2, beat: 0, beats: 4, pitch: 48, velocity: 100, ...(tie ? { tie: true } : {}) },
];

test('the first piece really ends a frame before the bar line', () => {
  assert.equal(beatFrames(late, samplesPerBar, 4) + beatFrames(4 - late, samplesPerBar, 4), samplesPerBar - 1);
  assert.ok(tieContinues(samplesPerBar - 1, samplesPerBar));
  assert.ok(!tieContinues(samplesPerBar - 3, samplesPerBar));
});

test('the synth 2.0 preview sustains a tie whose first piece starts off the grid', () => {
  const whole = render([{ bar: 1, beat: late, beats: 8 - late, pitch: 48, velocity: 100 }]);
  assert.equal(firstDiff(render(tied(true)), whole), -1);
  assert.notEqual(firstDiff(render(tied(false)), whole), -1);   // a second strike is seen in the samples
});

test('the synth 2.0 preview sustains a tie on the grid', () => {
  const whole = render([{ bar: 1, beat: 1, beats: 6, pitch: 48, velocity: 100 }]);
  const pieces = [{ bar: 1, beat: 1, beats: 3, pitch: 48, velocity: 100 }, { bar: 2, beat: 0, beats: 3, pitch: 48, velocity: 100, tie: true }];
  assert.equal(firstDiff(render(pieces), whole), -1);
});

test('the sampler joins a tied piece that starts a frame after the end of the one before', () => {
  assert.deepEqual(tieHeads([{ pitch: 60 }, { pitch: 60, tie: true }], [[106, 31999], [32000, 64000]]), [0, 0]);
});

test('the synth 2.0 preview joins on the exact frame only when the block says ties ample-legacy-v0.1.32 or restrike (twin of TieJoin.FramesOf)', () => {
  assert.equal(tieFramesOf({ ties: 'ample-legacy-v0.1.32' }), 0);
  assert.equal(tieFramesOf({ ties: '"restrike"' }), 0);
  assert.equal(tieFramesOf({ ties: 'join' }), TIE_JOIN_FRAMES);
  assert.equal(tieFramesOf({}), TIE_JOIN_FRAMES);
  const whole = render([{ bar: 1, beat: late, beats: 8 - late, pitch: 48, velocity: 100 }]);
  const legacy = renderSynth2Channels({ lines, header, block: 'lead', specs: template.sections, notes: tied(true), rate, firstBar: 1, bars: 3, samplesPerBar, bpm: 120, tieFrames: 0 });
  assert.notEqual(firstDiff(legacy, whole), -1);   // the off-grid piece strikes again, as 0.1.32
  const onGrid = [{ bar: 1, beat: 1, beats: 3, pitch: 48, velocity: 100 }, { bar: 2, beat: 0, beats: 3, pitch: 48, velocity: 100, tie: true }];
  const exact = renderSynth2Channels({ lines, header, block: 'lead', specs: template.sections, notes: onGrid, rate, firstBar: 1, bars: 3, samplesPerBar, bpm: 120, tieFrames: 0 });
  assert.equal(firstDiff(exact, render([{ bar: 1, beat: 1, beats: 6, pitch: 48, velocity: 100 }])), -1);   // on the grid it still joins
});

test('the plain synth (synth-one) joins an off-grid tie in ample 2 and strikes it again with ties ample-legacy-v0.1.32 (twin of SynthRenderer.VoicesOf)', () => {
  const at = { firstBar: 1, barCount: 3, samplesPerBar, rate };
  assert.equal(synthOneVoices(tied(true), at).voices.length, 1);
  assert.equal(synthOneVoices(tied(true), { ...at, tieFrames: 0 }).voices.length, 2);
  assert.equal(synthOneVoices(tied(false), at).voices.length, 2);
  const take = (params) => renderSynthOne(tied(true), { wave: 'saw', ...params }, { rate, firstBar: 1, bars: 3, samplesPerBar });
  const joined = take({}), legacy = take({ ties: 'ample-legacy-v0.1.32' });
  assert.ok(joined.left.some((v, i) => v !== legacy.left[i]));   // the legacy word strikes the second piece again
  assert.ok(take({ ties: 'join' }).left.every((v, i) => v === joined.left[i]));   // writing the default is leaving it out
});
