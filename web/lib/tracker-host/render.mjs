// A tracker block as sound in one go, for the preview of a build in the browser: the bars of a range out of the block, every output from one run.
// The twin of what src/Ample.Audio/Tracker/TrackerRenderer.cs asks of TrackerRun.
import { OUTPUTS, TrackerRun } from './run.mjs';

const CHUNK = 4096;

/** The bytes a render takes: the outputs that come back, stereo. */
export const trackerWorkingSetBytes = (frames, outputs) => frames * 2 * 4 * outputs;

/**
 * prepared: of prepareTracker. lead: the frames of the song before the block begins; from, frames: the part of the song that is wanted; outputs: 'mix' and 'lane1' … 'lane8'.
 * Gives { mix: [left, right], lane1: … } as Float32Arrays. work(done) is called between the pieces: 0 to 1.
 */
export function renderTracker(prepared, { lead = 0, from = 0, frames, outputs = ['mix'] }, work = () => {}, signal = null) {
  const run = new TrackerRun(prepared), numbers = outputs.map((name) => (name === 'mix' ? 0 : Number(name.slice(4)))), sounds = numbers.map(() => [new Float32Array(frames), new Float32Array(frames)]);
  const view = new Array(OUTPUTS).fill(null), piece = numbers.map(() => new Float32Array(2 * CHUNK));
  numbers.forEach((n, i) => { view[n] = piece[i]; });
  // before the block there is silence; a range inside it is reached by playing on without output
  let done = Math.min(frames, Math.max(0, lead - from));
  if (from > lead) run.advance(from - lead, signal);
  while (done < frames) {
    signal?.throwIfAborted();
    const count = Math.min(CHUNK, frames - done);
    run.render(view, count);
    sounds.forEach(([left, right], o) => {
      const sound = piece[o];
      for (let i = 0; i < count; i++) { left[done + i] = sound[2 * i]; right[done + i] = sound[2 * i + 1]; }
    });
    done += count;
    work(done / frames);
  }
  if (prepared.settings.mono) for (const [left, right] of sounds) for (let i = 0; i < frames; i++) { left[i] = (left[i] + right[i]) * 0.5; right[i] = left[i]; }
  return Object.fromEntries(outputs.map((name, i) => [name, sounds[i]]));
}
