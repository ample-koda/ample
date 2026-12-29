// The takes of the keyboard dock (M25): the recorder and the last takes live as long as the page, so closing the dock loses nothing, and the browser keeps them for each project. What is on the
// screen is keys-dock.js; how a take is made is keys-take.js. @ample:virtual-keyboard
import { S, subscribe } from './store.js';
import { createAdhocTake } from './keys-take.js';
import { recordKnobsWhen } from './knob-tape.js';
import { readCurves, readKnobs } from '../lib/take-knobs.mjs';

const STORE = 'ample.takes:', MOST_TAKES = 8, MOST_CHARS = 1_500_000;
export const NOT_IN_SONG = 'Not in a song yet';
const listeners = new Set(), tell = () => { for (const listener of [...listeners]) listener(); };
/** What the next take uses; the dock sets them. */
export const takeSettings = { click: true, countIn: 0, playSong: false, loopBars: 0, punchIn: 0, punchOut: 0, knobMoves: true };
recordKnobsWhen(() => takeSettings.knobMoves !== false);
const enders = new Set();
/** Tells of a take that ended, by Stop or because the song did: the entry of the list, or null when nothing was played. */
export const onTakeEnd = (listener) => { enders.add(listener); return () => enders.delete(listener); };
export const recorder = createAdhocTake({
  settings: () => takeSettings, onChange: tell, onFinish: (made) => { const one = made && takes.add(made); for (const listener of [...enders]) listener(one); },
});

let list = [], of = null, stored = true;   // of: the project they were played in; stored: whether the browser has every take that is not in a song
const isTake = (take) => Array.isArray(take?.parts) && take.bars > 0 && take.beatsPerBar > 0 && take.parts.every((part) => Array.isArray(part.notes) && Array.isArray(part.lanes));
// what was read back: the knobs go into the song when the take is kept, so only what is one is let in
function checked(finished) {
  const { knobs, ...take } = finished.take, read = readKnobs(knobs, take.laps);
  return { ...finished, take: read.length ? { ...take, knobs: read } : take };
}
function read() {
  try {
    const saved = JSON.parse(localStorage.getItem(STORE + of) || '[]');
    return (Array.isArray(saved) ? saved : []).filter((one) => isTake(one?.finished?.take)).slice(0, MOST_TAKES)
      .map((one) => ({ finished: checked(one.finished), state: String(one.state), clips: one.clips ?? null, curves: readCurves(one.curves), at: new Date(one.at) }));
  } catch { return []; }
}
function follow() {
  const now = S.project?.id ?? '';
  if (now === of) return;
  of = now; list = read(); stored = true; tell();
}
/** Keeps them in the browser. When there is no room, a take that is in a song goes first, then the oldest. */
function keep() {
  const kept = [...list];
  for (;;) {
    const text = JSON.stringify(kept);
    let fits = text.length <= MOST_CHARS;
    if (fits) try { localStorage.setItem(STORE + of, text); } catch { fits = false; }
    if (fits || !kept.length) break;
    const done = kept.findLastIndex((one) => one.state !== NOT_IN_SONG);
    kept.splice(done >= 0 ? done : kept.length - 1, 1);
  }
  stored = list.every((one) => one.state !== NOT_IN_SONG || kept.includes(one));
}

export const takes = {
  /** The last eight, the newest first: { finished: { take }, state, clips (what it wrote: { melody, drums }), curves (what it wrote on knobs), at }. */
  get list() { follow(); return list; },
  add(finished) {
    follow();
    list.unshift({ finished, state: NOT_IN_SONG, clips: null, curves: [], at: new Date() }); list.length = Math.min(list.length, MOST_TAKES);
    keep(); tell();
    return list[0];
  },
  /** Changes what is known of a take: its state or the clips it wrote. */
  change(one, patch) { Object.assign(one, patch); if (list.includes(one)) keep(); tell(); },
  onChange(listener) { listeners.add(listener); return () => listeners.delete(listener); },
};
subscribe(follow);
// a take that runs, or one the browser had no room for, would be lost
window.addEventListener('beforeunload', (event) => { if (recorder.active || !stored) event.preventDefault(); });
