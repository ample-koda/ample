// The twin of src/Ample.Tracker/Playing/SilentMove.cs: the same names, the same order of work, the same bits.
import { G, V, W } from './layout.g.mjs';

// Moves the voices of an engine on without making sound.

// Goes to the end of the tick, or to the next note from outside when that comes first. Gives how many voices sounded.
export function silentMoveGo(engine, reader) {
  let frames = Math.min(engine.gi[G.Left], engine.nextOutside - engine.frame), count = 0;
  for (let c = 0; c < engine.score.voices; c++) {
    let v = c * V.Size, w = c * W.Size;
    if (engine.vi[v + V.Length] === 0 || engine.vi[v + V.Sounding] === 0) continue;
    count++;
    if (engine.vi[v + V.Opl] !== 0) continue;
    let after = Math.max(0, engine.vi[v + V.Ramp] - reader.skip(c, frames));
    engine.vd[w + W.GainL] = engine.vd[w + W.GoalL] - engine.vd[w + W.StepL] * after;
    engine.vd[w + W.GainR] = engine.vd[w + W.GoalR] - engine.vd[w + W.StepR] * after;
    engine.vi[v + V.Ramp] = after;
  }

  engine.moveMaster(frames);
  engine.frame += frames;
  engine.gi[G.Left] -= frames;
  return count;
}
