// The mda-epiano block 'fx' of a song rendered by the browser twin (mda-epiano-core.mjs) as the build renders it (MdaEPianoRenderer.RenderAsync): the
// notes of the first midi-clip, the options of the block and the gain. For the conformance vectors (dsp-references.mjs). @ample:mda-epiano
import { songNotes, songTempo } from './dsp-song-render.mjs';
import { synthOneVoices } from './synth-one.mjs';
import { knobsOfText, renderEPiano, gainFactor, toInt16, loadNodeWaves } from './mda-epiano-core.mjs';

const fs = globalThis.process?.getBuiltinModule?.('node:fs');
const templateHere = () => JSON.parse(fs.readFileSync(new URL('../../spec/templates/mda-epiano.json', import.meta.url), 'utf8'));

/** The options written in the block 'fx' (the last one of a name wins). */
function writtenOf(lines, header) {
  const written = {};
  for (let i = header + 1; i < lines.length && !/^\}/.test(lines[i]); i++) {
    if (/^\s*from\s/.test(lines[i])) continue;
    const m = /^\s*([a-z-]+)\s+(.*?)\s*$/.exec(lines[i]);
    if (m) written[m[1]] = m[2];
  }
  return written;
}

/** Renders the mda-epiano block 'fx' of a song (bars from bar 1): { sampleRate, channels: [left, right] } as the 16-bit take of the build, -1..1. */
export async function renderSongEPiano(song, template = null, rate = 44100, bars = 1) {
  const lines = song.split(/\r?\n/), header = lines.findIndex((l) => /^mda-epiano fx\b.*\{/.test(l));
  if (header < 0) throw new Error('the song has no mda-epiano block fx');
  const given = writtenOf(lines, header);
  const defaults = Object.fromEntries((template ?? templateHere()).parameters.map((p) => [p.name, String(p.default ?? '')]));
  const written = (name) => { const v = String(given[name] ?? '').trim().replace(/^"+|"+$/g, ''); return v.length > 0 ? v : null; };
  const text = (name) => written(name) ?? defaults[name] ?? '';
  const samplesPerBar = Math.floor(4 * 60 * rate * 1000 / Math.round(songTempo(song) * 1000)), length = bars * samplesPerBar;
  if (text('enabled') === 'off') return { sampleRate: rate, channels: [new Float32Array(length), new Float32Array(length)] };
  await loadNodeWaves();
  const { voices } = synthOneVoices(songNotes(song), { firstBar: 1, barCount: bars, samplesPerBar, beatsPerBar: 4, rate });
  const { left, right } = renderEPiano(knobsOfText(text, written), voices, rate, length);
  const gain = gainFactor(text('gain'));
  const float = (x) => Float32Array.from(toInt16(x, gain), (v) => v / 32768);
  return { sampleRate: rate, channels: [float(left), float(right)] };
}
