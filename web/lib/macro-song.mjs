// The macro block 'fx' of a song rendered by the browser twin (macro-core.mjs) as the build renders it (MacroRenderer.RenderAsync): the notes of
// the first midi-clip, the options of the block (curves for harmonics, timbre and morph), the user data files, the seed and the gain.
// For the conformance vectors (dsp-references.mjs); the CV inputs are checked by the shared corpus (spec-tests/macro/render-cases.json).
import { songNotes, songMasterSeed, songTempo } from './dsp-song-render.mjs';
import { synthOneVoices } from './synth-one.mjs';
import { renderSeed } from './stable-rng.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { f } from './macro-stmlib.mjs';
import { loadNodeTables } from './macro-tables.mjs';
import { knobsOf, renderMacro, checkUserData, userDataSlots, gainFactor, toInt16 } from './macro-core.mjs';

const fs = globalThis.process?.getBuiltinModule?.('node:fs');
// the template of the block (its defaults), read in Node when none is given
const templateHere = () => JSON.parse(fs.readFileSync(new URL('../../spec/templates/macro.json', import.meta.url), 'utf8'));
const CV_INPUTS = ['engine-in', 'fm-in', 'harmonics-in', 'timbre-in', 'morph-in', 'trigger-in', 'level-in'];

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

/** Renders the macro block 'fx' of a song (bars from bar 1): { sampleRate, channels: [left, right] } as the 16-bit take of the build, -1..1. */
export async function renderSongMacro(song, template = null, files = null, rate = 44100, bars = 1) {
  const lines = song.split(/\r?\n/), header = lines.findIndex((l) => /^macro fx\b.*\{/.test(l));
  if (header < 0) throw new Error('the song has no macro block fx');
  const { written, inputs } = blockOf(lines, header);
  const cv = inputs.filter((name) => CV_INPUTS.includes(name));
  if (cv.length) throw new Error(`the song reference does not read the CV inputs (${cv.join(', ')}); spec-tests/macro/render-cases.json checks them`);
  const defaults = Object.fromEntries((template ?? templateHere()).parameters.map((p) => [p.name, String(p.default ?? '')]));
  const text = (name) => {
    const v = String(written[name] ?? '').trim().replace(/^"+|"+$/g, '');
    return v.length > 0 ? v : defaults[name] ?? '';
  };
  const samplesPerBar = Math.floor(4 * 60 * rate * 1000 / Math.round(songTempo(song) * 1000)), length = bars * samplesPerBar;
  const silent = { sampleRate: rate, channels: [new Float32Array(length), new Float32Array(length)] };
  if (text('enabled') === 'off') return silent;
  await loadNodeTables();
  const curve = (name) => {
    const c = curvePerSample(text(name), samplesPerBar, rate, 1, length, 0, 100);
    return c ? Float32Array.from(c, (v) => f(v / 100)) : null;
  };
  const k = { ...knobsOf(text), harmonicsCurve: curve('harmonics'), timbreCurve: curve('timbre'), morphCurve: curve('morph') };
  const data = (option, kind) => {
    const value = text(option);
    if (value.length === 0) return null;
    const bytes = files?.[value];
    if (!bytes) throw Object.assign(new Error(`fx: the file ${value} of ${option} is not there.`), { code: 'AMP5351' });
    return checkUserData('fx', option, value, kind, bytes);
  };
  const userData = userDataSlots(k, data('wavetable-bank', 'wavetable-bank'), data('terrain', 'terrain'), data('six-op-bank', 'six-op-bank'));
  const { voices } = synthOneVoices(songNotes(song), { firstBar: 1, barCount: bars, samplesPerBar, beatsPerBar: 4, rate });
  const notes = voices.map((n) => ({ start: n.start, held: n.held, pitch: f(n.pitch + f(n.fine / 100)), velocity: n.velocity }));
  const typedSeed = /^\d+$/.test(text('seed')) ? text('seed') : null;
  const seed = renderSeed('macro', songMasterSeed(song), 'fx', typedSeed);
  const { left, right } = renderMacro(k, notes, rate, seed, length, null, userData);
  const gain = gainFactor(text('gain'));
  const float = (x) => Float32Array.from(toInt16(x, gain), (v) => v / 32768);
  return { sampleRate: rate, channels: [float(left), float(right)] };
}
