// The modal block 'fx' of a song rendered by the browser twin (modal-core.mjs) as the build renders it (ModalRenderer.RenderAsync): the notes of
// the first midi-clip, the options of the block, the seed and the gain. For the conformance vectors (dsp-references.mjs); the audio inputs are
// checked by the shared corpus (spec-tests/modal/render-cases.json).
import { songNotes, songMasterSeed, songTempo } from './dsp-song-render.mjs';
import { synthOneVoices } from './synth-one.mjs';
import { renderSeed } from './stable-rng.mjs';
import { f } from './macro-stmlib.mjs';
import { stepParams } from './ample-steps.mjs';
import { songVersionOf } from './statements.mjs';
import { knobsOf, renderModal, gainFactor, toInt16, loadNodeSamples } from './modal-core.mjs';

const fs = globalThis.process?.getBuiltinModule?.('node:fs');
// the template of the block (its defaults), read in Node when none is given
const templateHere = () => JSON.parse(fs.readFileSync(new URL('../../spec/templates/modal.json', import.meta.url), 'utf8'));
const INPUTS = ['blow-in', 'strike-in', 'fm-in'];

/** The options written in the block (the last one of a name wins) and the inputs it takes from other blocks. */
function blockOf(lines, header) {
  const written = {}, inputs = [];
  for (let i = header + 1; i < lines.length && !/^\}/.test(lines[i]); i++) {
    const from = /^\s*from\s+\S+\s*->\s*(\S+)/.exec(lines[i]);
    if (from) { inputs.push(from[1]); continue; }
    const m = /^\s*([a-z-]+)\s+(.*?)\s*$/.exec(lines[i]);
    if (m) written[m[1]] = m[2];
  }
  return { written, inputs };
}

/** Renders the modal block 'fx' of a song (bars from bar 1): { sampleRate, channels: [left, right] } as the 16-bit take of the build, -1..1. */
export async function renderSongModal(song, template = null, rate = 44100, bars = 1) {
  const lines = song.split(/\r?\n/), header = lines.findIndex((l) => /^modal fx\b.*\{/.test(l));
  if (header < 0) throw new Error('the song has no modal block fx');
  const { written: own, inputs } = blockOf(lines, header), written = stepParams('modal', own, { version: songVersionOf(lines) });
  const audio = inputs.filter((name) => INPUTS.includes(name));
  if (audio.length) throw new Error(`the song reference does not read the inputs (${audio.join(', ')}); spec-tests/modal/render-cases.json checks them`);
  const defaults = Object.fromEntries((template ?? templateHere()).parameters.map((p) => [p.name, String(p.default ?? '')]));
  const text = (name) => {
    const v = String(written[name] ?? '').trim().replace(/^"+|"+$/g, '');
    return v.length > 0 ? v : defaults[name] ?? '';
  };
  const samplesPerBar = Math.floor(4 * 60 * rate * 1000 / Math.round(songTempo(song) * 1000)), length = bars * samplesPerBar;
  const silent = { sampleRate: rate, channels: [new Float32Array(length), new Float32Array(length)] };
  if (text('enabled') === 'off') return silent;
  await loadNodeSamples();
  const k = knobsOf(text);
  const { voices } = synthOneVoices(songNotes(song), { firstBar: 1, barCount: bars, samplesPerBar, beatsPerBar: 4, rate });
  const notes = voices.map((n) => ({ start: n.start, held: n.held, pitch: f(n.pitch + f(n.fine / 100)), velocity: n.velocity }));
  const typedSeed = /^\d+$/.test(text('seed')) ? text('seed') : null;
  const seed = renderSeed('modal', songMasterSeed(song), 'fx', typedSeed);
  const { left, right } = renderModal(k, notes, rate, seed, length);
  const gain = gainFactor(text('gain'));
  const float = (x) => Float32Array.from(toInt16(x, gain), (v) => v / 32768);
  return { sampleRate: rate, channels: [float(left), float(right)] };
}
