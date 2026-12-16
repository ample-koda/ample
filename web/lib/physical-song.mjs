// The physical block 'fx' of a song rendered by the browser twin (stk/stk-models.mjs) as the build renders it (PhysicalRenderer.RenderAsync): the notes of
// the first midi-clip, the options of the block, the pressure curve, the seed and the gain. For the conformance vectors (dsp-references.mjs). @ample:physical
import { songNotes, songMasterSeed, songTempo } from './dsp-song-render.mjs';
import { synthOneVoices } from './synth-one.mjs';
import { renderSeed } from './stable-rng.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { knobsOf, PhysicalPlayer } from './stk/stk-models.mjs';
import { blockText, gainOf, withTuning } from './physical-stream.mjs';
import { songVersionOf } from './statements.mjs';

export { blockText, gainOf };

/** A player of the block's take: notes { start, held, pitch, velocity } in samples; null when the block is off. */
export function playerOf(text, notes, { rate, samplesPerBar, firstBar = 1, length, seed }) {
  if (text('enabled') === 'off') return null;
  const pressure = curvePerSample(text('pressure'), samplesPerBar, rate, firstBar, length, 0, 100);
  return new PhysicalPlayer(knobsOf(text), text, notes, rate, seed, length, pressure, gainOf(text));
}

/** Renders the physical block 'fx' of a song (bars from bar 1): { sampleRate, channels: [left, right] } as the 16-bit take of the build, -1..1. */
export function renderSongPhysical(song, template = null, rate = 44100, bars = 1) {
  const lines = song.split(/\r?\n/), header = lines.findIndex((l) => /^physical fx\b.*\{/.test(l));
  if (header < 0) throw new Error('the song has no physical block fx');
  const written = {};
  for (let i = header + 1; i < lines.length && !/^\}/.test(lines[i]); i++) {
    if (/^\s*from\s/.test(lines[i])) continue;
    const m = /^\s*([a-z-]+)\s+(.*?)\s*$/.exec(lines[i]);
    if (m) written[m[1]] = m[2];
  }
  const text = blockText(withTuning(written, songVersionOf(lines)), template ? Object.fromEntries(template.parameters.map((p) => [p.name, String(p.default ?? '')])) : undefined);
  const samplesPerBar = Math.floor(4 * 60 * rate * 1000 / Math.round(songTempo(song) * 1000)), length = bars * samplesPerBar;
  const left = new Float32Array(length);
  const { voices } = synthOneVoices(songNotes(song), { firstBar: 1, barCount: bars, samplesPerBar, beatsPerBar: 4, rate });
  const notes = voices.map((n) => ({ start: n.start, held: n.held, pitch: n.pitch + (n.fine / 100.0), velocity: n.velocity }));
  const typedSeed = /^\d+$/.test(text('seed')) ? text('seed') : null;
  const player = playerOf(text, notes, { rate, samplesPerBar, length, seed: renderSeed('physical', songMasterSeed(song), 'fx', typedSeed) });
  if (player) for (let i = 0; i < length; i++) left[i] = player.nextSample() / 32768;
  return { sampleRate: rate, channels: [left, Float32Array.from(left)] };
}
