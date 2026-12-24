// The beats of the metronome on the clock of the audio (M25): which clicks are due, and when a moment of that clock is heard. Pure: the page makes the sound (web/app/click.js).

/** The choices of the count-in, in bars. */
export const COUNT_INS = [[0, 'Off'], [1, '1 bar'], [2, '2 bars']];
/**
 * The clicks of a tempo: beat 0 is at `zero` (seconds of the audio clock), the first is beat `from` (below 0 for a count-in) and the last before beat `until`.
 * due(to): the clicks that begin before `to` and were not given yet, [{ at, beat, accent }]; one that is already past `now` is left out, never played late.
 */
export function createClickPlan({ tempo, beatsPerBar, zero, from = 0, until = Infinity }) {
  const seconds = 60 / tempo;
  let next = Math.ceil(from - 1e-9);
  return {
    due(to, now = -Infinity) {
      const found = [];
      for (; next < until - 1e-9 && zero + next * seconds < to; next++) {
        const at = zero + next * seconds;
        if (at >= now) found.push({ at, beat: next, accent: ((next % beatsPerBar) + beatsPerBar) % beatsPerBar === 0 });
      }
      return found;
    },
  };
}
/** The beats that are left before beat 0, as they are counted down: 4, 3, 2, 1; 0 once it is there. */
export const beatsLeft = (zero, now, tempo) => Math.max(0, Math.ceil(((zero - now) * tempo) / 60 - 1e-6));
/**
 * When a moment of the audio clock is heard, in milliseconds of performance.now(). stamp: AudioContext.getOutputTimestamp(), { contextTime, performanceTime }; without one (a browser that does
 * not have it, or a clock that has not started) the clock now, the time now and the latency that the browser reports.
 */
export function heardAt(moment, { stamp = null, contextNow, now, latency = 0 }) {
  if (stamp && stamp.contextTime > 0 && stamp.performanceTime > 0) return stamp.performanceTime + (moment - stamp.contextTime) * 1000;
  return now + (moment - contextNow + latency) * 1000;
}
