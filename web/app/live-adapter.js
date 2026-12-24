// The one door from the Nectar side to what plays and records live: takes, metronome, count-in and MIDI Learn. Those parts belong to the MIDI work (M25) and keys-live.js hands them over
// with provideLive(): there is no second take, metronome, device layer or learn store. While a part is not there its function says so and does nothing else. @ample:live-adapter
import { toast } from './ui.js';

/**
 * record: { toggle(), state() } with state 'off', 'armed' or 'recording'; metronome and countIn: { on(), toggle() }; learn: { start(target) }.
 */
const parts = { record: null, metronome: null, countIn: null, learn: null };
const listeners = new Set();
const NAMES = { record: 'Record', metronome: 'The metronome', countIn: 'The count-in', learn: 'MIDI Learn' };

/** Hands over parts that are there now; a part may be given again. */
export function provideLive(given) {
  for (const key of Object.keys(given)) if (!(key in parts)) throw new RangeError(`There is no live part ${key}.`);
  Object.assign(parts, given);
  liveChanged();
}
/** Whether a part is in this version. */
export const hasLive = (part) => parts[part] !== null;
/** Tells that a part has another state (a take began, the metronome went on). */
export const liveChanged = () => { for (const listener of [...listeners]) listener(); };
/** Runs listener after every change of state; gives back what ends it. */
export function onLive(listener) { listeners.add(listener); return () => listeners.delete(listener); }

const notYet = (part) => { toast(`${NAMES[part]} is not in this version yet.`); return false; };

/** 'off', 'armed' (it counts in, or waits for Play or the first note) or 'recording'. */
export const recordState = () => parts.record?.state() ?? 'off';
/** Starts or ends a take. Resolves to whether this version has takes. */
export async function toggleRecord() {
  if (!parts.record) return notYet('record');
  await parts.record.toggle(); liveChanged();
  return true;
}

export const metronomeOn = () => Boolean(parts.metronome?.on());
/** device: a button of a MIDI device asks, not the bar. */
export function toggleLiveMetronome(device = false) { if (!parts.metronome) return notYet('metronome'); parts.metronome.toggle(device); liveChanged(); return true; }
export const countInOn = () => Boolean(parts.countIn?.on());
export function toggleLiveCountIn() { if (!parts.countIn) return notYet('countIn'); parts.countIn.toggle(); liveChanged(); return true; }
export function startLearn(target) { if (!parts.learn) return notYet('learn'); parts.learn.start(target); return true; }
