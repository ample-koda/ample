// A plan on its way between threads. What takes long in a plan is the walk through the whole song (its length, its end, its rows): on 25 minutes of 64 channels that is
// seconds, in which a thread that also makes the sound would be silent. So sound-maker.js walks, and sound-worker.js makes the same plan from what the walk gave.
import { PluginChase } from '../tracker/playing/plugin-chase.mjs';
import { rowsKnown, rowWalkAll } from '../tracker/playing/row-walk.mjs';
import { samenessKnown } from '../tracker/playing/sameness.mjs';
import { Score } from '../tracker/playing/score.mjs';

/** What a plan has besides its module and options, for postMessage. */
export function walkOf(plan) {
  const { lengthFrames, songFrames, loopStartFrame, end, issues, capabilities, passes, ticks, score } = plan;
  const rows = plan.options.repeats < 0 ? null : rowWalkAll(score, plan, null);
  return { lengthFrames, songFrames, loopStartFrame, end, issues, capabilities, passes, ticks, rows, chase: score.chase,
    plugChase: score.plugChase ? { ...score.plugChase } : null, fingerprint: score.fingerprint };
}

/** The values of the plugins at the first row, which lost their class on the way. */
export const plugChaseOf = (told) => (told ? Object.assign(new PluginChase(), told) : null);

/** The plan that was walked elsewhere, for the same module and options. */
export function planOfWalk(module, options, limits, { rows, chase, plugChase, fingerprint, ...plan }) {
  const score = new Score(module, options, limits);
  score.chase = chase;
  score.plugChase = plugChaseOf(plugChase);
  score.fingerprintField = fingerprint;
  const made = { module, options, ...plan, score };
  if (rows) rowsKnown(made, rows);
  return made;
}

export { samenessKnown };
