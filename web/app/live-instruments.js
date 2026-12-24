// The instruments the browser plays LIVE with the engine of the build (an AudioWorklet per audio context), one table for every place that plays
// notes: the keyboard dock and a MIDI keyboard (keys-play.js) and the piano roll (roll-preview.js). @ample:live-instruments
//
// To plug in another instrument: write a module that exports `xLive(ctx)`, a promise (made once per audio context) of a voice
//   { set(params, defaults?, node?), noteOn(pitch, velocity, at), noteOff(pitch, at), allOff(), connect(destination) }
// where `params` are the block's options as text (the voice reads them as the build does), `node` is the block they belong to (for a sound that is
// written in sections) and `at` is a time on the audio context's clock (0: now). epiano-live.js is the example:
// its worklet runs the twin core with no notes of its own and starts each note at its own frame.
// Then add a row below and the type to `instruments` in web/lib/roll-instrument.mjs (so the roll routes its notes to the block); nothing else in
// keys-play.js or roll-preview.js changes. A row's `tail` is how many seconds the roll keeps the voice
// after the last note's end (the release).
import { ePianoLive } from './epiano-live.js';
import { dx10Live } from './dx10-live.js';
import { oplLive } from './opl-live.js';
import { modalLive } from './modal-live.js';
import { mdaPianoLive } from './mda-piano-live.js';

const LIVE = new Map([
  ['mda-epiano', { live: ePianoLive, tail: 3 }],
  ['mda-dx10', { live: dx10Live, tail: 3 }],
  ['opl', { live: oplLive, tail: 3 }],
  ['modal', { live: modalLive, tail: 4 }],   // the resonator rings on after the note
  ['mda-piano', { live: mdaPianoLive, tail: 3 }],
]);

/** The live instrument of a block type: { live(ctx), tail } or null when the type is not played live this way. */
export const liveInstrumentOf = (tpl) => LIVE.get(tpl) ?? null;

/** Whether a block of this type plays live through this table. */
export const playsLive = (tpl) => LIVE.has(tpl);
