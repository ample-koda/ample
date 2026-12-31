// A key of the web piano roll plays a synth with sections through the twin of its engine, not through the live 1.x voice, which does not know its sections.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { selectPreviewVoice } from '../clientside-note-preview.mjs';
import { renderSynth2Channels, rollSynth2 } from '../clientside-synth2.mjs';
import { sameSamples } from './sample-compare.mjs';

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8')).sections;
const rate = 8000, samplesPerBar = 16000, load = async (name) => { throw new Error(`no ${name}`); };
const lead = (release, more = '') => ['composition "s" { ample 4  tempo 120 }', 'synth lead {', '  osc 1 { wave sine }', `  amp { attack 5 ms  decay 50 ms  sustain 80 %  release ${release} ms }`,
  ...(more ? [more] : []), '}'];
const args = (lines) => ({ load, lines, header: 1, block: 'lead', specs, rate, samplesPerBar, beatsPerBar: 4, bpm: 120 });
const note = { pitch: 69, velocity: 100 };

test('a synth with sections has its own voice in the roll, a plain synth the live one', () => {
  assert.equal(selectPreviewVoice({ node: { tpl: 'synth', params: {}, hasSections: true } }).kind, 'synth2');
  assert.equal(selectPreviewVoice({ node: { tpl: 'synth', params: {} } }).kind, 'synth');
  // the twin of the song preview has no pan and no fine tuning of a note, so the badge says approximate
  assert.equal(selectPreviewVoice({ node: { tpl: 'synth', params: {}, hasSections: true } }, { fine: 20 }).kind, 'fallback');
  assert.equal(selectPreviewVoice({ node: { tpl: 'synth', params: {} } }, { fine: 20 }).kind, 'synth');
});

test('a key gives the frames that the song gives for the same note, up to where it is silent', async () => {
  for (const [name, lines, seed] of [['plain', lead(200), 0], ['white noise and a seed', lead(200, '  osc 2 { wave white }'), 7]]) {
    const [left, right] = await rollSynth2({ ...args(lines), note, beats: 1, seed });
    const song = renderSynth2Channels({ ...args(lines), notes: [{ bar: 1, beat: 0, beats: 1, ...note }], firstBar: 1, bars: 4, seed });
    assert.ok(left.length > 4000 && left.length < 3 * samplesPerBar, `${name}: ${left.length} frames`);
    if (seed) assert.notDeepEqual((await rollSynth2({ ...args(lines), note, beats: 1, seed: seed + 1 }))[0], left, `${name}: another seed gives the same sound here`);
    sameSamples(left, song.left.slice(0, left.length), `${name}, left`);
    sameSamples(right, song.right.slice(0, right.length), `${name}, right`);
    assert.ok(song.left.subarray(left.length).every((v) => Math.abs(v) <= 1e-5), `${name}: cut before it was silent`);
  }
});

test('a long release rings on in the key', async () => {
  const [short] = await rollSynth2({ ...args(lead(50)), note, beats: 0.5 }), [long] = await rollSynth2({ ...args(lead(900)), note, beats: 0.5 });
  assert.ok(long.length > short.length + 6000, `${short.length} and ${long.length} frames`);
});
