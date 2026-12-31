// No note begins in a bar in which its instrument has no clip (ample 4), and a song of ample 1 to 3 that says nothing keeps them: the browser twin of GapNotes and PlayedNotes.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { gapBars, GAP_TYPES, hasGap, playedNotes } from '../played-notes.mjs';
import { sequencePreviewPlan } from '../clientside-sequencer.mjs';
import { renderSynthNotes } from '../synth-core.mjs';
import { SOUND_LEGACY } from '../sound-words.mjs';

const part = (at, length) => ({ at, length }), GAP = [part(1, 1), part(3, 1)];
const notes = [1, 2, 3].map((bar) => ({ bar, beat: 0, beats: 1, pitch: 60, velocity: 100, pan: 0 }));
const bars = (node, version) => playedNotes(node, notes, version).map((n) => n.bar);

test('a gap is a bar without a clip between two clips, in any order they are written', () => {
  for (const [parts, gap] of [[[], false], [undefined, false], [[part(3, 2)], false], [[part(1, 1), part(2, 1)], false], [GAP, true], [[...GAP].reverse(), true],
    [[part(1, 4), part(2, 1), part(5, 1)], false], [[part(1, 4), part(2, 1), part(6, 1)], true]]) assert.equal(hasGap(parts), gap, JSON.stringify(parts));
});

test('every instrument leaves the notes of the gap out in ample 4; ample 1 to 3 without the word, and the word, keep them', () => {
  for (const tpl of GAP_TYPES) {
    assert.deepEqual(bars({ tpl, parts: GAP, params: {} }, 4), [1, 3], tpl);
    for (const version of [1, 2, 3]) assert.deepEqual(bars({ tpl, parts: GAP, params: {} }, version), [1, 2, 3], `${tpl}, ample ${version}`);
    assert.deepEqual(bars({ tpl, parts: GAP, params: { 'gap-notes': SOUND_LEGACY } }, 4), [1, 2, 3], `${tpl} with the word`);
    assert.deepEqual(bars({ tpl, parts: GAP, params: { 'gap-notes': 'silent' } }, 3), [1, 3], `${tpl} with silent`);
  }
  for (const tpl of ['piano', 'bass', 'gm', 'opl']) assert.deepEqual(bars({ tpl, parts: GAP, params: {} }, 4), [1, 3], tpl);
});

test('the bars count from the first clip, and without a gap it is the same list', () => {
  assert.deepEqual(bars({ tpl: 'synth', parts: [part(5, 1), part(7, 1)], params: {} }, 4), [1, 3]);
  const node = { tpl: 'synth', parts: [part(1, 3)], params: {} };
  assert.equal(playedNotes(node, notes, 4), notes);
  assert.equal(gapBars(node, 4), null);
});

test('a note held over the gap is no tied piece behind it, and a tie elsewhere stays', () => {
  const held = [{ bar: 1, beat: 3 }, { bar: 2, beat: 0, tie: true }, { bar: 3, beat: 0, tie: true }, { bar: 4, beat: 0, tie: true }];
  const node = { tpl: 'sampler', parts: [part(1, 1), part(3, 2)], params: {} };
  assert.deepEqual(playedNotes(node, held, 4).map((n) => [n.bar, !!n.tie]), [[1, false], [3, false], [4, true]]);
  assert.equal(playedNotes(node, held, 3), held);
});

test('a clip that begins again at every placement has no notes in its gap, so nothing falls away', () => {
  const parts = [part(1, 1), part(3, 1)], notes = [{ bar: 1 }, { bar: 2 }, { bar: 3 }];
  assert.deepEqual(playedNotes({ tpl: 'midi-clip', parts, params: {} }, notes, 4).map((n) => n.bar), [1, 3]);
  assert.equal(playedNotes({ tpl: 'midi-clip', parts, params: { placements: 'restart' } }, notes, 4), notes);
  assert.equal(playedNotes({ tpl: 'transpose', parts, params: {} }, notes, 3), notes);
});

test('the types are those of the build', () => {
  const source = readFileSync(new URL('../../../src/Ample.Language/GapNotes.cs', import.meta.url), 'utf8');
  const types = source.match(/PlayedOn = new\(StringComparer\.Ordinal\)\s*\{([^}]*)\}/)[1].match(/[\w-]+(?=")/g);
  assert.deepEqual([...GAP_TYPES].sort(), types.sort());
});

test('a synth is silent in the gap and its release rings into it; an ample 3 song plays on', () => {
  const RATE = 8000, BAR = 16000, node = { tpl: 'synth', parts: GAP, params: {} };
  const held = notes.map((n) => ({ ...n, beats: 4 }));
  const peak = (version, from, to) => renderSynthNotes(playedNotes(node, held, version), { release: '200 ms' }, RATE, 1, 3, BAR, 4)[0].slice(from, to)
    .reduce((m, v) => Math.max(m, Math.abs(v)), 0);
  assert.ok(peak(4, BAR, BAR + 400) > 0.001, 'the release of bar 1');
  assert.equal(peak(4, BAR + BAR / 2, 2 * BAR), 0);
  assert.ok(peak(3, BAR + BAR / 2, 2 * BAR) > 0.01);
  assert.ok(peak(4, 2 * BAR, 3 * BAR) > 0.01, 'bar 3 begins anew');
});

test('a sequencer begins nothing in the gap, and its playlist goes on behind it', () => {
  const text = 'sequencer 1\nchannel l notes wave=saw\npattern a bars=3\n  l 1:0:1:60:100 2:0:1:62:100 3:0:1:64:100\nplaylist\n  clip a track=1 at=1 for=3\n';
  const heard = (version, params = {}) => sequencePreviewPlan(text, '', 1, 3, 4, null, '', gapBars({ tpl: 'sequencer', parts: GAP, params }, version)).channels[0].notes.map((n) => n.pitch);
  assert.deepEqual(heard(4), [60, 64]);
  assert.deepEqual(heard(3), [60, 62, 64]);
  assert.deepEqual(heard(4, { 'gap-notes': SOUND_LEGACY }), [60, 62, 64]);
});
