// The twin of src/Ample.Tracker/Playing/RowWalk.cs: the same names, the same order of work, the same bits.
import { checkToken } from '../base.mjs';
import { Engine } from './engine.mjs';
import { G } from './layout.g.mjs';
import { trackerRowTime } from './plan.mjs';

// Plays a plan without sound and keeps where every row starts.

// A plan does not change, so its rows are walked once (only here: the C# side keeps nothing).
const known = new WeakMap();
export function rowsKnown(plan, rows) { known.set(plan, rows); }

// Every row in the order of play.
export function rowWalkAll(score, plan, token) {
  checkToken(token);
  if (score === plan.score && known.has(plan)) return known.get(plan);
  let rows = [];
  if (!score.options.playPatterns) return rows;
  let engine = new Engine(score, null, null, false);
  engine.endFrame = plan.songFrames;
  engine.passes = plan.passes;
  let count = 0;
  while (engine.frame < plan.songFrames) {
    engine.beginTick();
    let g = engine.gi;
    if (g[G.Ended] !== 0) break;
    if (engine.rowBegan) {
      rows.push(trackerRowTime(engine.frame, g[G.Order], g[G.Pattern], g[G.Row], g[G.Pass], g[G.Speed], g[G.Tempo]));
    }
    engine.frame += g[G.Left];
    g[G.Left] = 0;
    if ((++count & 1023) === 0) checkToken(token);
  }

  if (score === plan.score) rowsKnown(plan, rows);
  return rows;
}
