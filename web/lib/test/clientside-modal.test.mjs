// The modal block in the browser preview (clientside-modal.mjs; the sample file: twin-data.test.mjs): the render is the conformance twin (renderSongModal)
// sample for sample, a range is the same bars of the take from bar 1, and the cost estimate and the refusals keep the built take where the twin cannot follow.
import test from 'node:test';
import assert from 'node:assert/strict';
import { modalPreviewProblem, modalCost, renderModalRange, MODAL_INPUTS } from '../clientside-modal.mjs';
import { loadNodeSamples } from '../modal-core.mjs';
import { renderSongModal } from '../modal-song.mjs';
import { songNotes, songMasterSeed } from '../dsp-song-render.mjs';
import { renderSeed } from '../stable-rng.mjs';
import { checkPreviewCost, PREVIEW_COST_LIMIT_S } from '../preview-cost.mjs';

const NL = '\n';
const song = (body, melody, bars = 2) => 'composition "p" { ample 1  tempo 240  master-seed 23 }' + NL + NL
  + `midi-clip m at 1 for ${bars} {` + NL + '  melody ' + melody + NL + `  bars ${bars}` + NL + '}' + NL
  + NL + 'modal fx {' + NL + '  from m.notes -> notes' + NL + body + '}' + NL + NL + 'master master {' + NL + '  from fx.audio -> audio' + NL + '}' + NL;
const paramsOf = (text) => Object.fromEntries([...text.matchAll(/^\s*([a-z-]+)\s+(.*?)\s*$/gm)].map((m) => [m[1], m[2]]));
const RATE = 44100, SPB = 44100;   // tempo 240: one bar is one second

// the first index where two channels differ (no whole-array compare: the memory guard of FOR-AGENTS.md)
function firstDifference(a, b) {
  if (a.length !== b.length) return `length ${a.length} against ${b.length}`;
  for (let i = 0; i < a.length; i++) if (a[i] !== b[i]) return `index ${i}: ${a[i]} against ${b[i]}`;
  return null;
}

test('the audio inputs keep the built take, nothing else does', () => {
  assert.deepEqual(MODAL_INPUTS, ['blow-in', 'strike-in', 'fm-in']);
  assert.equal(modalPreviewProblem({ model: 'string' }, ['notes']), null);
  assert.match(modalPreviewProblem({}, ['notes', 'strike-in']), /strike-in is read by the build only/);
  assert.match(modalPreviewProblem({}, ['blow-in', 'fm-in']), /blow-in, fm-in are read/);
});

test('the preview render of the whole song is the conformance twin, sample for sample', async () => {
  await loadNodeSamples();
  const body = '  model string' + NL + '  voices 2' + NL + '  bow 40 %' + NL + '  low-cut 40 Hz' + NL + '  gain 3 dB' + NL;
  const text = song(body, 'C3:3 E4:2 G4:3');
  const reference = await renderSongModal(text, null, RATE, 2);
  const seed = renderSeed('modal', songMasterSeed(text), 'fx', null).toString();
  const preview = renderModalRange({ params: paramsOf(body), notes: songNotes(text), rate: RATE, firstBar: 1, bars: 2, samplesPerBar: SPB, seed, songBars: 2 });
  for (const c of [0, 1]) assert.equal(firstDifference(preview.channels[c], reference.channels[c]), null, `channel ${c}`);
  assert.ok(reference.channels[1].some((v) => v !== 0));
});

test('a range is the same bars of the take from bar 1: a note held over the range start, the reverb tail and the low cut', async () => {
  await loadNodeSamples();
  for (const body of ['  space 120 %' + NL + '  low-cut 30 Hz' + NL, '  model ominous' + NL + '  serial 7' + NL]) {
    const text = song(body, 'A2:3 E4:1.5 C4:3.5', 3);
    const job = { params: paramsOf(body), notes: songNotes(text), rate: RATE, samplesPerBar: SPB, seed: '41', songBars: 3 };
    const whole = renderModalRange({ ...job, firstBar: 1, bars: 3 }), part = renderModalRange({ ...job, firstBar: 2, bars: 1 });
    for (const c of [0, 1]) assert.equal(firstDifference(part.channels[c], whole.channels[c].subarray(SPB, 2 * SPB)), null, `${body.trim()} channel ${c}`);
    assert.ok(part.channels[1].slice(0, 2000).some((v) => v !== 0), 'sound at the range start');
  }
});

test('enabled off is silence of the range length and costs nothing', async () => {
  await loadNodeSamples();
  const notes = songNotes(song('', 'C4:4'));
  const out = renderModalRange({ params: { enabled: 'off' }, notes, rate: RATE, firstBar: 2, bars: 1, samplesPerBar: SPB, seed: '1' });
  assert.equal(out.channels[0].length, SPB);
  assert.ok(out.channels.every((c) => c.every((v) => v === 0)));
  assert.equal(modalCost({ params: { enabled: 'off' }, notes, rate: RATE, firstBar: 1, bars: 1, samplesPerBar: SPB }), 0);
});

test('the cost counts the voices with notes from bar 1 by model and keeps long songs on the built take', () => {
  const notes = Array.from({ length: 32 }, (_, i) => ({ bar: 1 + Math.floor(i / 4), beat: i % 4, beats: 1, pitch: 48 + (i % 12), velocity: 96 }));
  const at = (params, bars = 2, firstBar = 1) => modalCost({ params, notes, rate: RATE, firstBar, bars, samplesPerBar: SPB, songBars: 8 });
  assert.ok(at({ voices: '4' }) > 2.5 * at({}), `${at({})} ${at({ voices: '4' })}`);
  assert.ok(at({ model: 'modal' }) > at({ model: 'string' }));
  assert.ok(Math.abs(at({}, 1, 8) - at({}, 8, 1)) < 1e-9, 'a range at the end costs the render from bar 1');
  assert.doesNotThrow(() => checkPreviewCost(at({ model: 'string' }, 2)));
  assert.throws(() => checkPreviewCost(at({ voices: '8' }, 8)), /built take \(about \d+ s/);
  assert.ok(at({ voices: '8' }, 8) > PREVIEW_COST_LIMIT_S);
  assert.equal(modalCost({ params: {}, notes: [], rate: RATE, firstBar: 1, bars: 4, samplesPerBar: SPB }), 0);
});
