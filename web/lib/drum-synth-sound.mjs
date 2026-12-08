// A synth block of the song played at one note for a lane of a drums block (`voice cowbell { source synth:bell  note C5  length 300 ms }`), as DrumSynthSounds makes it on the
// server: one note of the given length in bars of the tempo of the song, together at least length + half a second (room for the
// release), mixed down to mono, 16 bit. A plain synth is made integer for integer,
// a synth with sections by the synth 2.0 twin (within its limit). @ample:drum-synth-sound
import { renderSynth2Channels } from './clientside-synth2.mjs';
import { plainSynthNote } from './synth-plain-note.mjs';

/** The most frames of the sound: ten seconds at 192 kHz, as the server. */
export const MAX_FRAMES = 10 * 192_000;

/**
 * The sound of a synth block at one note: an Int16Array of frames + rate / 2 samples, or null when the length is not usable.
 * block: { params, sections: { lines, header, specs } or null, name, seed }.
 */
export function synthAtNote({ block, pitch, frames, rate, beatsPerBar = 4, bpm = 120, samplesPerBar = Math.floor((rate * 60 * beatsPerBar) / bpm) }) {
  if (!(frames >= 1) || frames > MAX_FRAMES) return null;
  // the plain synth (no sections) is made integer for integer as the server makes it
  if (!block.sections) return plainSynthNote({ params: block.params, pitch, frames, rate, beatsPerBar, samplesPerBar });
  const barFrames = frames + Math.trunc(rate / 2), spb = Math.max(1, samplesPerBar), bars = Math.ceil(barFrames / spb), beats = (beatsPerBar * frames) / spb;
  const notes = [{ bar: 1, beat: 0, beats, pitch, velocity: 100, pan: 0, fine: 0 }];
  let left, right;
  {
    const { lines, header, specs } = block.sections, gainDb = Number.parseFloat(block.params.gain ?? '-6');
    ({ left, right } = renderSynth2Channels({
      lines, header, block: block.name, specs, notes, rate, firstBar: 1, bars, samplesPerBar: spb, beatsPerBar, bpm,
      gainDb: Number.isFinite(gainDb) ? gainDb : -6, seed: block.seed ?? 1,
    }));
  }
  const mono = block.params.channels === 'mono';
  const out = new Int16Array(barFrames);
  for (let i = 0; i < barFrames; i++) {
    const v = mono ? left[i] : (left[i] + right[i]) * 0.5;
    out[i] = Math.max(-32768, Math.min(32767, Math.round(Math.max(-1, Math.min(1, v)) * 32767)));
  }
  return out;
}
