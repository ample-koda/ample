// The effects the browser makes itself on the clock of a song with later tempos or meters (OD-11), from the sound that comes into them. One table for the preview, the live chain and
// the chain model: what plays here is equal to the build sample for sample (web/lib/tempo-map-vectors.json); anything else plays its take. Node-safe.
import { tremoloAudio, tremoloOnClock } from './clientside-tremolo.mjs';
import { applyFadeOnClock, fadeOnClock } from './fade-on-clock.mjs';
import { applyFilterOnClock, filterOnClock } from './filter-on-clock.mjs';
import { applyDelayOnClock, delayOnClock } from './delay-on-clock.mjs';
import { applyDuckOnClock, duckOnClock } from './duck-on-clock.mjs';

const EFFECTS = {
  tremolo: { plays: tremoloOnClock, apply: (audio, params, clock, bars, signal) => tremoloAudio(audio, params, 120, 1, signal, { clock, bars }) },
  fade: { plays: fadeOnClock, apply: (audio, params, clock) => applyFadeOnClock(audio, params, clock) },
  delay: { plays: delayOnClock, apply: (audio, params, clock) => applyDelayOnClock(audio, params, clock) },
  filter: { plays: filterOnClock, apply: (audio, params, clock, bars) => applyFilterOnClock(audio, params, clock, bars) },
  duck: { plays: duckOnClock, apply: (audio, params, clock) => applyDuckOnClock(audio, params, clock) },
};

/** The effect types that play on the clock. */
export const CLOCK_EFFECTS = new Set(Object.keys(EFFECTS));

/** Whether a block of this type with these parameters plays on the clock. */
export const effectPlaysOnClock = (tpl, params) => Boolean(EFFECTS[tpl]?.plays(params));

/** The effect applied to a sound that starts where the block does: clock from the bar of the block, bars of the block. */
export async function applyEffectOnClock(tpl, audio, params, clock, bars, signal) {
  return EFFECTS[tpl].apply(audio, params, clock, bars, signal);
}
