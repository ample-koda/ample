// The piano of ample 2 joins the pieces of a tied note, on and off the grid; an ample 1 piano (ties restrike) strikes each again (twin of PianoTieTests.cs).
import test from 'node:test';
import assert from 'node:assert/strict';
import { joinTiedNotes, tiesRestrike } from '../note-frames.mjs';
import { renderPianoNotes } from '../piano-core.mjs';
import { stepParams } from '../ample-steps.mjs';
import { EXACT } from '../sample-math.mjs';

const samplesPerBar = 16000;
const pieces = (beat, tie = true) => [
  { bar: 1, beat, beats: 4 - beat, pitch: 60, velocity: 100 },
  { bar: 2, beat: 0, beats: 2, pitch: 60, velocity: 100, ...(tie ? { tie: true } : {}) },
];
const firstDiff = (a, b) => a.findIndex((v, j) => v !== b[j]);

for (const beat of [2, 0.0133]) {
  test(`a tied piano note from beat ${beat} is one note of the whole length; without the tie it is two`, () => {
    const joined = joinTiedNotes(pieces(beat), samplesPerBar);
    assert.equal(joined.length, 1);
    assert.ok(Math.abs(joined[0].beats - (6 - beat)) < 1e-9);
    assert.equal(joinTiedNotes(pieces(beat, false), samplesPerBar).length, 2);
    const whole = renderPianoNotes([{ bar: 1, beat, beats: 6 - beat, pitch: 60, velocity: 100 }], 8000, 1, 3, samplesPerBar, EXACT);
    assert.equal(firstDiff(renderPianoNotes(joined, 8000, 1, 3, samplesPerBar, EXACT), whole), -1);
    assert.notEqual(firstDiff(renderPianoNotes(pieces(beat), 8000, 1, 3, samplesPerBar, EXACT), whole), -1);
  });
}

test('a tied piece joins only the note of its own pitch and channel, and the input is not changed', () => {
  const notes = [{ bar: 1, beat: 2, beats: 2, pitch: 60, channel: 1 }, { bar: 2, beat: 0, beats: 2, pitch: 60, channel: 2, tie: true }];
  assert.equal(joinTiedNotes(notes, samplesPerBar).length, 2);
  joinTiedNotes(pieces(2), samplesPerBar);
  assert.equal(pieces(2)[0].beats, 2);
});

test('an ample 1 piano plays ties restrike; ample 2 and a written word keep theirs', () => {
  assert.equal(tiesRestrike(stepParams('piano', { set: 'felt-piano' }, { version: 1 })), true);
  assert.equal(tiesRestrike(stepParams('piano', { set: 'felt-piano' }, { version: 2 })), false);
  assert.equal(tiesRestrike(stepParams('piano', { ties: 'join' }, { version: 1 })), false);
  assert.equal(tiesRestrike({ ties: '"restrike"' }), true);
});

// review of #2026 (P1): a synth joined a tied piece only on the exact frame in 0.1.32; the step keeps that for an ample 1 synth
test('an ample 1 synth plays ties ample-legacy-v0.1.32; ample 2 and a written word keep theirs', () => {
  assert.equal(stepParams('synth', { wave: 'saw' }, { version: 1 }).ties, 'ample-legacy-v0.1.32');
  assert.equal(stepParams('synth', { wave: 'saw' }, { version: 2 }).ties, undefined);
  assert.equal(stepParams('synth', { ties: 'join' }, { version: 1 }).ties, 'join');
  assert.equal(stepParams('synth', { wave: 'saw' }, { sections: true, version: 1 }).ties, undefined);   // synth 2.0 came after 0.1.32
});

test('a browser piano decides restrike from its played parameters: an ample 1 piano without a word restrikes, a module piano of ample 2 joins', async () => {
  const { restrikesTies } = await import('../ample-steps.mjs');
  assert.equal(restrikesTies({ tpl: 'piano', params: {} }, 1), true);   // review of #2031 (P1): the raw parameters say nothing
  assert.equal(restrikesTies({ tpl: 'piano', params: {} }, 2), false);
  assert.equal(restrikesTies({ tpl: 'piano', params: { ties: 'join' } }, 1), false);
  assert.equal(restrikesTies({ tpl: 'piano', params: { ties: 'restrike' } }, 2), true);
  assert.equal(restrikesTies({ tpl: 'piano', params: {}, ampleVersion: 2 }, 1), false);   // a module block keeps its file's version
});

test('the synth 1.x preview holds a tied note in ample 2 and strikes an off-grid piece again with ties ample-legacy-v0.1.32 (twin of VoicesOf)', async () => {
  const { renderSynthNotes } = await import('../synth-core.mjs');
  const late = 0.0133, spb = 32000, params = { wave: 'saw', attack: '30', decay: '200', sustain: '40', release: '50', cutoff: '8000' };
  const tied = (tie) => [{ bar: 1, beat: late, beats: 4 - late, pitch: 48, velocity: 100 }, { bar: 2, beat: 0, beats: 4, pitch: 48, velocity: 100, ...(tie ? { tie: true } : {}) }];
  const render = (notes, extra = {}) => renderSynthNotes(notes, { ...params, ...extra }, 8000, 1, 3, spb)[0];
  const whole = render([{ bar: 1, beat: late, beats: 8 - late, pitch: 48, velocity: 100 }]);
  assert.equal(firstDiff(render(tied(true)), whole), -1);
  assert.equal(firstDiff(render(tied(true), { ties: 'ample-legacy-v0.1.32' }), render(tied(false))), -1);
  assert.notEqual(firstDiff(render(tied(false)), whole), -1);
});
