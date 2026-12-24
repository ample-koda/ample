// What a browser range preview of an instrument twin costs, estimated before anything is rendered (#2018 review, owner 2026-12-07): from the notes, the patch and
// a table of measured costs, never from a render. Above PREVIEW_COST_LIMIT_S the preview plays the range from the built take. @ample:preview-cost
import { readSynthPatch } from './voice-synth-patch.mjs';
import { readSampler } from './voice-sampler-patch.mjs';
import { blockSections } from './synth-editing.mjs';
import { DEFAULT_ENVELOPE, NECTAR_TAIL_LENGTH_MS } from './voice-core.mjs';
import { beatFrames } from './note-frames.mjs';
import { synth2PreRollBar, noteStart } from './clientside-synth2.mjs';
import { sampler2RunsFree } from './clientside-sampler-two.mjs';
import { LIMIT_CLEAN_SINCE, llamaSettings } from './clientside-delay-llama.mjs';

/** The estimated render time (seconds) above which the built take plays (owner: 10 s from 2026-12-09, was 3 s). The one value every preview cost is checked against. */
export const PREVIEW_COST_LIMIT_S = 10;

/**
 * Seconds of render per second of sound, measured on the owner's PC at 44.1 kHz; MARGIN covers a busy machine (the same renders took 1.5 to 2.4 times as long
 * while other work ran). Synth 2.0 (#2027 follow-up, a fresh process as a new worker, rounded up): per second a voice is heard (held and the amp release once;
 * the twin stops a voice where its amp stays silent), a saw 0.02, a filter +0.016, a further oscillator +0.005, unison voices +0.003 each, a mod (with its LFO)
 * +0.008, an FM operator +0.006 (four operators 0.036); the voices are shared by the workers of synth2Workers, which give 0.6 of a worker each after the first
 * (pad of the demo: 1 worker 2.9 s, 3 workers 1.2 s). Sampler 2.0, per second a note sounds: plain 0.004, with a filter, envelope, LFO or mod 0.016.
 * Delay llama, per second of the take: 0.041 per unison voice. Guitar, per string and second: 0.0005.
 */
export const COSTS = {
  margin: 1.5,
  synth2: { voice: 0.02, filter: 0.016, oscillator: 0.005, unison: 0.003, mod: 0.008, operator: 0.006, extraWorker: 0.6 },
  sampler2: { plain: 0.004, shaped: 0.016, sampleSeconds: 1 },
  llama: { unisonVoice: 0.041 },
  guitar: { string: 0.0005, strings: 6 },
  tracker: { channel: 0.0012, base: 0.003 },
};

/** The text of a fallback for its cost. */
export const costText = (seconds) => `built take (about ${Math.ceil(seconds)} s to render in the browser)`;

/** Throws the fallback when the estimate is over the limit. */
export function checkPreviewCost(seconds, limit = PREVIEW_COST_LIMIT_S) {
  if (seconds > limit) throw new Error(costText(seconds));
  return seconds;
}

// the frames of [start, end) inside [from, to)
const overlap = (start, end, from, to) => Math.max(0, Math.min(end, to) - Math.max(start, from));

/**
 * Synth 2.0: the frames each note is heard (held, then the amp release and the nectar tail) inside the render from its pre-roll bar, times the patch's cost,
 * shared by the workers (one voice is not shared).
 */
export function synth2Cost({ lines, header, block, specs, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar = 4, bpm = 120, gainDb = -6, workers = 1, ...rest }) {
  const exactSamplesPerBar = rest.exactSamplesPerBar ?? beatsPerBar * 60 * rate / bpm, { patch } = readSynthPatch(block, blockSections(lines, header), specs, rate, gainDb, false);
  const from = synth2PreRollBar(patch, notes, { rate, firstBar, samplesPerBar, beatsPerBar, exactSamplesPerBar });
  const amp = patch.amp ?? {}, tail = Math.ceil((Math.max(0, amp.release ?? DEFAULT_ENVELOPE.release) + (amp.noteEnd === 'nectar' ? NECTAR_TAIL_LENGTH_MS : 0)) * rate / 1000);
  const lo = (from - 1) * samplesPerBar, hi = (firstBar - 1 + bars) * samplesPerBar;
  let frames = 0, voices = 0;
  for (const n of notes) {
    if (n.bar >= firstBar + bars) continue;
    voices++;
    const start = noteStart(n, { firstBar: 1, samplesPerBar, beatsPerBar, nearest: patch.startNearest, offset: patch.startOffset ?? 0, exactSamplesPerBar });
    frames += overlap(start, start + Math.max(1, beatFrames(n.beats ?? 1, samplesPerBar, beatsPerBar)) + tail, lo, hi);
  }
  const c = COSTS.synth2, oscillators = patch.oscillators.filter((o) => !o.mute);
  const perSecond = c.voice + c.filter * (patch.filters?.length ?? 0) + c.oscillator * Math.max(0, oscillators.length - 1)
    + c.unison * oscillators.reduce((sum, o) => sum + Math.max(0, (o.unison?.voices ?? 1) - 1), 0) + c.mod * (patch.mods?.length ?? 0)
    + c.operator * (patch.fm?.operators?.length ?? 0);
  const shared = 1 + c.extraWorker * (Math.max(1, Math.min(workers, voices)) - 1);
  return frames / rate * perSecond * COSTS.margin / shared;
}

/** Sampler 2.0: the frames each note sounds (held, the amp release and a second of sample) inside the render from its pre-roll bar, times plain or shaped. */
export function sampler2Cost({ lines, header, block, specs, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar = 4 }) {
  const patch = readSampler(block, blockSections(lines, header), specs, rate * 60 * beatsPerBar / samplesPerBar, Math.trunc(beatsPerBar));
  const from = notes.some((n) => (n.bar ?? 1) < firstBar) || sampler2RunsFree(patch) ? 1 : firstBar, c = COSTS.sampler2;
  const after = Math.ceil(((patch.amp?.release ?? 0) / 1000 + c.sampleSeconds) * rate), lo = (from - 1) * samplesPerBar, hi = (firstBar - 1 + bars) * samplesPerBar;
  let frames = 0;
  for (const n of notes) {
    if ((n.bar ?? 1) >= firstBar + bars) continue;
    const start = ((n.bar ?? 1) - 1) * samplesPerBar + beatFrames(n.beat ?? 0, samplesPerBar, beatsPerBar);
    frames += overlap(start, start + Math.max(1, beatFrames(n.beats ?? 1, samplesPerBar, beatsPerBar)) + after, lo, hi);
  }
  return frames / rate * (patch.voice ? c.shaped : c.plain) * COSTS.margin;
}

/** Delay llama: the take from bar 1 to the end of the range, per unison voice. */
export function llamaCost(params, rate, firstBar, bars, samplesPerBar) {
  return (firstBar - 1 + bars) * samplesPerBar / rate * COSTS.llama.unisonVoice * Math.max(1, llamaSettings(params, LIMIT_CLEAN_SINCE).unison) * COSTS.margin;
}

/** Guitar: at most every string from bar 1 to the end of the range (the worker starts later when nothing rings into the range). */
export function guitarCost(rate, firstBar, bars, samplesPerBar) {
  return (firstBar - 1 + bars) * samplesPerBar / rate * COSTS.guitar.strings * COSTS.guitar.string * COSTS.margin;
}

/** A tracker: one voice for every channel over the part that is played (what stands before a range is played without output, and costs the same). */
export function trackerCost(channels, rate, frames) {
  return frames / rate * (COSTS.tracker.base + COSTS.tracker.channel * Math.max(1, channels)) * COSTS.margin;
}
