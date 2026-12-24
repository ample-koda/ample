import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { bendCurve, bendNotes, bendTake, clipBends } from '../pitch-bend.mjs';
import { sequencePreviewPlan, renderSequenceChannels } from '../clientside-sequencer.mjs';
import { EXACT } from '../sample-math.mjs';

// the bend step of the twins (#2789), twin of PitchBend.Curve: 120 BPM at 16 kHz, a bar is 32000 samples
const RATE = 16000, BAR = 32000;

test('a note bend glides from the note start to its cents at the note end, in whole samples counted as PitchBend.Curve counts them', () => {
  const curve = bendCurve({ notes: '1:1:2:60:100;bend=200' }, RATE, BAR, 1, 2 * BAR);
  // from = (long)(1 * 32000 / 4) = 8000, length (long)(2 * 32000 / 4) = 16000: 2 semitones * (i - from) / length
  assert.equal(curve[7999], 0);
  assert.equal(curve[8000], 0);
  assert.equal(curve[12000], 2 * 4000 / 16000);
  assert.equal(curve[23999], 2 * 15999 / 16000);
  assert.equal(curve[24000], 0);
  // a note in bar 2 of a take that starts at bar 2
  const later = bendCurve({ notes: '2:0:1:60:100;bend=-100' }, RATE, BAR, 2, BAR);
  assert.equal(later[4000], -1 * 4000 / 8000);
  assert.equal(bendCurve({ notes: '1:0:2:60:100' }, RATE, BAR, 1, 100), null);
});

test('the curve of a clip is percent of bend_range in whole cents, straight lines truncated as Automation.CurveAt', () => {
  const two = bendCurve({ bend: 'auto(1:0, 2:100)' }, RATE, BAR, 1, BAR);
  // 2 semitones (no range): 200 cents at bar 2; at sample 1 the line is (200 * 1 / 32000) truncated to 0
  assert.equal(two[1], 0);
  assert.equal(two[16000], 1);
  assert.equal(two[16159], Math.trunc(200 * 16159 / 32000) / 100);
  // the range is the first word in whole semitones; anything else is 2
  assert.equal(bendCurve({ bend: 'auto(1:100)', bend_range: '3' }, RATE, BAR, 1, 10)[5], 3);
  assert.equal(bendCurve({ bend: 'auto(1:100)', bend_range: '3 semitones' }, RATE, BAR, 1, 10)[5], 3);
  assert.equal(bendCurve({ bend: 'auto(1:100)', bend_range: '1.5' }, RATE, BAR, 1, 10)[5], 2);
  assert.equal(bendCurve({ bend: 'auto(1:100)', bend_range: '99' }, RATE, BAR, 1, 10)[5], 48);
  // points beyond -100..100 are held there
  assert.equal(bendCurve({ bend: 'auto(1:-250)' }, RATE, BAR, 1, 10)[5], -2);
  assert.equal(bendCurve({ bend: 'auto(1:0)' }, RATE, BAR, 1, 10), null);
});

test('a take is bent only when its clip bends, and comes back as 16-bit samples', () => {
  const take = { sampleRate: RATE, channels: [Float32Array.from({ length: BAR }, (_, i) => Math.round(8000 * Math.sin(2 * Math.PI * 440 * i / RATE)) / 32768)] };
  assert.equal(clipBends({ notes: '1:0:1:60:100' }), false);
  assert.equal(bendTake(take, { notes: '1:0:1:60:100' }, BAR, 1, EXACT), take);
  assert.equal(clipBends({ bend: 'auto(1:0, 2:100)' }), true);
  const bent = bendTake(take, { bend: 'auto(1:0, 2:100)' }, BAR, 1, EXACT);
  assert.notEqual(bent, take);
  assert.equal(bent.channels[0].length, BAR);
  assert.equal(bent.channels[0].every((v) => Number.isInteger(v * 32768)), true);
  assert.notDeepEqual(bent.channels[0], take.channels[0]);
  // no bend in the notes of a sequencer channel: the very same buffer
  const buffer = new Int16Array(16);
  assert.equal(bendNotes(buffer, RATE, [], EXACT), buffer);
});

test('the sequencer twin plays a note with ;bend= itself (PitchBend.Notes); another mark stays with the server', async () => {
  const sequence = (row) => ['sequencer 1', 'channel lead notes wave=triangle vol=0', 'pattern a bars=1', `  lead ${row}`, 'playlist', '  clip a track=1 at=1 for=1'].join('\n');
  assert.equal(sequencePreviewPlan(sequence('1:0:1:60:100;pan=50'), '', 1, 1, 4), null);
  const plan = sequencePreviewPlan(sequence('1:0:2:60:100;bend=300'), '', 1, 1, 4);
  assert.equal(plan.channels[0].notes[0].bend, 300);
  const straight = await renderSequenceChannels(sequencePreviewPlan(sequence('1:0:2:60:100'), '', 1, 1, 4), {}, RATE, 1, 1, BAR, new AbortController().signal);
  const bent = await renderSequenceChannels(plan, {}, RATE, 1, 1, BAR, new AbortController().signal, EXACT);
  assert.notDeepEqual(bent.mix.channels[0], straight.mix.channels[0]);
  // the maths of the block is needed for a bend: none given is an error, not a silent platform bend
  await assert.rejects(renderSequenceChannels(plan, {}, RATE, 1, 1, BAR, new AbortController().signal));
});

test('the shared cases of a clip bend, worked out by hand (tests/Ample.Audio.Tests/ClipBendCurveTests.cs reads the same ones)', () => {
  const { cases } = JSON.parse(fs.readFileSync(new URL('../../../spec-tests/clip-bend/cases.json', import.meta.url), 'utf8'));
  assert.ok(cases.length > 0);
  for (const { name, in: given, out } of cases) {
    const curve = bendCurve({ bend: given.bend, bend_range: given.range ? String(given.range) : '' }, RATE, BAR, 1, given.bars * BAR);
    given.at.forEach((sample, i) => assert.ok(Math.abs(curve[sample] - out[i]) < 1e-12, `${name}, sample ${sample}: ${curve[sample]}, not ${out[i]}`));
  }
});
