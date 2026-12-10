// The built-in bass of a bass block (set analog-808, pattern bass-A, no humanize) as the engine plays it when the set is no folder (Renderers Bass.HitsOf,
// BassHit): per bar the lowest note an octave down, one falling square per beat, whole numbers as the engine; the gain scales the take after the sum.
// Shared by the preview worker and the conformance render. Node-safe.
import { splitAtBars } from './note-frames.mjs';
import { gainFromCentiDb, hundredths, phaseIncrement } from './fixed-math.mjs';

const clip16 = (v) => Math.max(-32768, Math.min(32767, v));

/** ToneGain: the factor the take is scaled by after the sum (32768 is 0 dB), or 0 when the gain is 0 dB. */
export function bassToneGain(text) {
  const db = Math.max(-2400, Math.min(4800, hundredths(text ?? '', 0)));
  return db === 0 ? 0 : gainFromCentiDb(db);
}

/** One channel of frames: { sampleRate, firstBar, bars, samplesPerBar, beatsPerBar, gain }. */
export function renderBassFrames(notes, { sampleRate, firstBar, bars, samplesPerBar, beatsPerBar = 4, gain = '' }) {
  // a note held over a bar line comes as the engine's midi block gives it: a piece per bar, each played as a note of its own (the engine reads no tie here)
  const pieces = splitAtBars(notes, beatsPerBar), frames = bars * samplesPerBar, take = new Int16Array(frames), beat = Math.trunc(samplesPerBar / beatsPerBar);
  const byBar = new Map();
  for (const note of pieces) if (note.bar >= firstBar && note.bar < firstBar + bars) byBar.set(note.bar, Math.min(byBar.get(note.bar) ?? 128, note.pitch));
  for (const bar of [...byBar.keys()].sort((a, b) => a - b)) {
    const inc = phaseIncrement(byBar.get(bar) - 12, sampleRate);
    let phase = 0;   // the phase goes on from beat to beat in the bar (a 32-bit phase)
    for (let b = 0; b < Math.ceil(beatsPerBar); b++) {
      const count = Math.max(0, Math.min(beat, samplesPerBar - b * beat)), start = (bar - firstBar) * samplesPerBar + b * beat;
      let p = phase;
      for (let step = 0; step < count && start + step < frames; step++) {
        p = (p + inc) % 4294967296;
        const env = Math.trunc(20000 * (beat - step) / beat);
        take[start + step] = clip16(take[start + step] + (p < 0x80000000 ? env : -env));
      }
      phase = (phase + inc * count) % 4294967296;
    }
  }
  const factor = bassToneGain(gain), output = new Float32Array(frames);
  for (let i = 0; i < frames; i++) output[i] = (factor ? clip16(Math.trunc(take[i] * factor / 32768)) : take[i]) / 32768;
  return output;
}
