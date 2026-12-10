// The macro block in the browser preview (clientside-macro.mjs; the table file: twin-data.test.mjs): the render is the conformance twin (renderSongMacro)
// sample for sample, a range is the same bars of the take from bar 1, and the cost estimate and the refusals keep the built take where the twin cannot follow.
import test from 'node:test';
import assert from 'node:assert/strict';
import { macroPreviewProblem, macroCost, macroRenderFrames, renderMacroRange } from '../clientside-macro.mjs';
import { PAD_FRAMES } from '../twin-data.mjs';
import { loadNodeTables } from '../macro-tables.mjs';
import { renderSongMacro } from '../macro-song.mjs';
import { songNotes, songMasterSeed } from '../dsp-song-render.mjs';
import { renderSeed } from '../stable-rng.mjs';
import { checkPreviewCost, PREVIEW_COST_LIMIT_S } from '../preview-cost.mjs';
import { TAIL_EFFECTS } from '../range-take.mjs';

const NL = '\n';
const song = (body, melody, bars = 3) => 'composition "p" { ample 1  tempo 240  master-seed 17 }' + NL + NL
  + `midi-clip m at 1 for ${bars} {` + NL + '  melody ' + melody + NL + `  bars ${bars}` + NL + '}' + NL
  + NL + 'macro fx {' + NL + '  from m.notes -> notes' + NL + body + '}' + NL + NL + 'master master {' + NL + '  from fx.audio -> audio' + NL + '}' + NL;
const paramsOf = (text) => Object.fromEntries([...text.matchAll(/^\s*([a-z-]+)\s+(.*?)\s*$/gm)].map((m) => [m[1], m[2]]));
const RATE = 44100, SPB = 44100;   // tempo 240: one bar is one second

// the first index where two channels differ (no whole-array compare: the memory guard of FOR-AGENTS.md)
function firstDifference(a, b) {
  if (a.length !== b.length) return `length ${a.length} against ${b.length}`;
  for (let i = 0; i < a.length; i++) if (a[i] !== b[i]) return `index ${i}: ${a[i]} against ${b[i]}`;
  return null;
}

test('CV inputs, user data files and nothing else keep the built take', () => {
  assert.equal(macroPreviewProblem({ engine: 'fm' }, ['notes']), null);
  assert.match(macroPreviewProblem({}, ['notes', 'fm-in']), /fm-in is read by the build only/);
  assert.match(macroPreviewProblem({}, ['trigger-in', 'level-in']), /trigger-in, level-in are read/);
  assert.match(macroPreviewProblem({ terrain: '"data/t.bin"' }, ['notes']), /user data \(terrain\)/);
  assert.equal(macroPreviewProblem({ terrain: '""' }, ['notes']), null);
});

test('the preview render of the whole song is the conformance twin, sample for sample', async () => {
  await loadNodeTables();
  const body = '  engine particles' + NL + '  voices 3' + NL + '  harmonics auto(1:10, 3:90)' + NL + '  output stereo' + NL + '  gain 3 dB' + NL;
  const text = song(body, 'C4:3 E4:2 G4:3 B4:4');
  const reference = await renderSongMacro(text, null, null, RATE, 3);
  const seed = renderSeed('macro', songMasterSeed(text), 'fx', null).toString();
  const preview = renderMacroRange({ params: paramsOf(body), notes: songNotes(text), rate: RATE, firstBar: 1, bars: 3, samplesPerBar: SPB, seed, songBars: 3 });
  for (const c of [0, 1]) assert.equal(firstDifference(preview.channels[c], reference.channels[c]), null, `channel ${c}`);
  assert.ok(reference.channels[0].some((v) => v !== 0));
});

test('a range is the same bars of the take from bar 1: a note held over the range start and a release tail', async () => {
  await loadNodeTables();
  for (const body of ['  engine string' + NL + '  mode gate' + NL + '  voices 2' + NL, '  engine chords' + NL + '  morph lfo(0.7, 20, 80)' + NL]) {
    const text = song(body, 'C3:3 E4:1.5 G4:2.5 A3:5');
    const job = { params: paramsOf(body), notes: songNotes(text), rate: RATE, samplesPerBar: SPB, seed: '99', songBars: 3 };
    const whole = renderMacroRange({ ...job, firstBar: 1, bars: 3 }), part = renderMacroRange({ ...job, firstBar: 2, bars: 1 });
    for (const c of [0, 1]) assert.equal(firstDifference(part.channels[c], whole.channels[c].subarray(SPB, 2 * SPB)), null, `${body.trim()} channel ${c}`);
    assert.ok(part.channels[0].slice(0, 2000).some((v) => v !== 0), 'the held note sounds at the range start');
  }
});

test('the render runs past the range by the pad, never past the song', () => {
  assert.equal(macroRenderFrames({ firstBar: 2, bars: 1, samplesPerBar: SPB, songBars: 3 }), 2 * SPB + PAD_FRAMES);
  assert.equal(macroRenderFrames({ firstBar: 1, bars: 3, samplesPerBar: SPB, songBars: 3 }), 3 * SPB);
});

test('enabled off is silence of the range length', async () => {
  await loadNodeTables();
  const out = renderMacroRange({ params: { enabled: 'off' }, notes: songNotes(song('', 'C4:4')), rate: RATE, firstBar: 2, bars: 1, samplesPerBar: SPB, seed: '1' });
  assert.equal(out.channels[0].length, SPB);
  assert.ok(out.channels.every((c) => c.every((v) => v === 0)));
});

test('the cost counts each voice that plays from bar 1 and goes over the limit for a long song with many voices', () => {
  const notes = Array.from({ length: 64 }, (_, i) => ({ bar: 1 + Math.floor(i / 4), beat: i % 4, beats: 1, pitch: 60 + (i % 12), velocity: 96 }));
  const at = (params, bars = 16, firstBar = 1) => macroCost({ params, notes, rate: RATE, firstBar, bars, samplesPerBar: SPB, songBars: 16 });
  const one = at({ engine: 'analog' }), four = at({ engine: 'analog', voices: '4' });
  assert.ok(four > 3 * one, `${one} ${four}`);
  assert.ok(at({ engine: 'chords' }) > at({ engine: 'chiptune' }));
  assert.ok(Math.abs(at({ engine: 'analog' }, 1, 16) - at({ engine: 'analog' }, 16, 1)) < 1e-9, 'a range at the end costs the render from bar 1');
  assert.doesNotThrow(() => checkPreviewCost(at({ engine: 'analog' }, 4)));
  assert.throws(() => checkPreviewCost(at({ engine: 'chords', voices: '8' })), /built take \(about \d+ s/);
  assert.ok(at({ engine: 'chords', voices: '8' }) > PREVIEW_COST_LIMIT_S);
  assert.equal(macroCost({ params: {}, notes: [], rate: RATE, firstBar: 1, bars: 4, samplesPerBar: SPB }), 0);
  assert.ok(macroCost({ params: { mode: 'free' }, notes: [], rate: RATE, firstBar: 1, bars: 4, samplesPerBar: SPB }) > 0, 'a free voice runs without notes');
});

test('galactic is a tail effect in a range: sound before the range keeps the built take', () => {
  assert.equal(TAIL_EFFECTS.has('galactic'), true);
});
