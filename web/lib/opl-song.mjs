// The opl block 'fx' of a song rendered by the browser twin (tracker-host/opl-block.mjs) as the 16-bit take of the build: the notes of the first midi-clip, the
// options and the sections of the block. For the conformance vectors (dsp-references.mjs). @ample:opl
import { songNotes, songTempo } from './dsp-song-render.mjs';
import { toInt16 } from './mda-dx10-core.mjs';
import { blockSections } from './synth-editing.mjs';
import { oplGain, oplNotes, oplSoundOf } from './tracker-host/opl-block.mjs';
import { OplEngine } from './tracker-host/opl-engine.mjs';

const fs = globalThis.process?.getBuiltinModule?.('node:fs');
const templateHere = () => JSON.parse(fs.readFileSync(new URL('../../spec/templates/opl.json', import.meta.url), 'utf8'));

/** The options of the block itself, without its sections (the last one of a name wins). */
function writtenOf(lines, header, sections) {
  const written = {};
  for (let i = header + 1; i < lines.length && !/^\}/.test(lines[i]); i++) {
    if (/^\s*from\s/.test(lines[i]) || sections.some((s) => s.line <= i && i <= s.closeLine)) continue;
    const m = /^\s*([a-z-]+)\s+(.*?)\s*$/.exec(lines[i]);
    if (m) written[m[1]] = m[2];
  }
  return written;
}

/** The options and the sound of the opl block 'fx' of a song, as the build reads them (the defaults of the template, what the block writes, its sections). */
export function oplBlockOf(song, template = null, files = {}) {
  const lines = song.split(/\r?\n/), header = lines.findIndex((l) => /^opl fx\b.*\{/.test(l));
  if (header < 0) throw new Error('the song has no opl block fx');
  const spec = template ?? templateHere(), sections = blockSections(lines, header);
  const params = { ...Object.fromEntries(spec.parameters.map((p) => [p.name, String(p.default ?? '')])), ...writtenOf(lines, header, sections) };
  return { params, sound: oplSoundOf('fx', params, sections, spec.sections, files) };
}

/** Renders the opl block 'fx' of a song (bars from bar 1): { sampleRate, channels: [left, right] }, -1..1 in steps of 16 bits. files: the bytes a block names. */
export async function renderSongOpl(song, template = null, rate = 44100, bars = 1, files = {}) {
  const lines = song.split(/\r?\n/), header = lines.findIndex((l) => /^opl fx\b.*\{/.test(l));
  if (header < 0) throw new Error('the song has no opl block fx');
  const spec = template ?? templateHere(), sections = blockSections(lines, header);
  const params = { ...Object.fromEntries(spec.parameters.map((p) => [p.name, String(p.default ?? '')])), ...writtenOf(lines, header, sections) };
  const bpm = songTempo(song), samplesPerBar = Math.floor(4 * 60 * rate * 1000 / Math.round(bpm * 1000)), length = bars * samplesPerBar;
  const left = new Float32Array(length), right = new Float32Array(length);
  if (params.enabled !== 'off') {
    const notes = oplNotes(songNotes(song), { barCount: bars, samplesPerBar, beatsPerBar: 4, rate });
    new OplEngine(oplSoundOf('fx', params, sections, spec.sections, files), notes, rate, rate * 240 / samplesPerBar, length).render(left, right, length);
  }
  const gain = oplGain(params) * 32768;
  return { sampleRate: rate, channels: [left, right].map((ch) => Float32Array.from(toInt16(ch, gain), (v) => v / 32768)) };
}
