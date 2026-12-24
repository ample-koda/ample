// The twin of src/Ample.Tracker/Notes/ControlTimeline.cs: the same names, the same order of work, the same bits.
import { checkToken } from '../base.mjs';
import { TrackerLimitsK } from '../model/limits.mjs';
import { TrackerControlKind } from '../model/notes.mjs';
import { Engine } from '../playing/engine.mjs';
import { G, V, W } from '../playing/layout.g.mjs';
import { PluginRack } from '../playing/plugin-rack.mjs';
import { Score } from '../playing/score.mjs';
import { silentMoveGo } from '../playing/silent-move.mjs';
import { VoiceReader } from '../playing/voice-reader.mjs';

// One step of a movement: from this frame on it has this value.
export function controlStep(frame, value) {
  return { frame, value };
}

// Follows one value of a module from tick to tick.

// The steps of a source, from 0 to 1000. The first is at frame 0.
export function controlTimelineOf(plan, source, token) {
  checkToken(token);
  let score = plan.score ?? new Score(plan.module, plan.options, TrackerLimitsK.Default);
  let rack = source.kind === TrackerControlKind.Plugin && score.module.plugins.length > 0 ? new PluginRack(score, null) : null;
  let engine = new Engine(score, rack, null, false);
  engine.endFrame = plan.songFrames;
  engine.passes = plan.passes;
  let reader = new VoiceReader(engine);
  let steps = [];
  let ticks = 0, last = -1;
  while (engine.frame < plan.lengthFrames) {
    engine.beginTick();
    if (engine.gi[G.Ended] !== 0) break;
    let value = Math.min(1000, Math.max(0, controlTimelineValueOf(engine, rack, source)));
    if (value !== last) steps.push(controlStep(engine.frame, value));
    last = value;
    while (engine.gi[G.Left] > 0) {
      if (engine.nextOutside <= engine.frame) engine.strikeInside();
      silentMoveGo(engine, reader);
    }

    rack?.settle();
    ticks++;
    if (ticks % 1024 === 0) checkToken(token);
  }

  if (steps.length === 0) steps.push(controlStep(0, 0));
  return steps;
}

export function controlTimelineValueOf(engine, rack, source) {
  let song = engine.gi;
  switch (source.kind) {
    case TrackerControlKind.Global:
      return controlTimelinePart(song[G.GlobalVolume], 256);
    case TrackerControlKind.Plugin:
      return rack === null ? 0 : (Math.floor(Math.max(0, rack.get(source.a, source.b)) * 1000 + 0.5) | 0);
    case TrackerControlKind.Row:
      return controlTimelinePart(song[G.Row], Math.max(1, controlTimelineRowsOf(engine.score, song[G.Pattern]) - 1));
    case TrackerControlKind.Beat:
      return controlTimelineBeat(engine);
  }

  if (source.a < 1 || source.a > engine.score.channels) return 0;
  let c = source.a - 1, v = c * V.Size;
  if (source.kind === TrackerControlKind.Pan) return controlTimelinePart(engine.vi[v + V.RealPan], 256);
  if (source.kind === TrackerControlKind.Macro) return controlTimelinePart(engine.vi[v + V.MacroValue], 127);
  if (engine.vi[v + V.Length] === 0 || song[G.GlobalVolume] === 0) return 0;

  // the level holds the global volume as well, and that is a control of its own
  return (Math.floor(engine.vd[c * W.Size + W.Level] * 256 / song[G.GlobalVolume] * 1000 + 0.5) | 0);
}

export function controlTimelineRowsOf(score, pattern) { return pattern >= 0
  && pattern < score.module.patterns.length ? score.module.patterns[pattern].rows : 1; }

export function controlTimelinePart(value, whole) { return Math.trunc((value * 2000 + whole) / (whole * 2)); }

// 1000 on the beat and a straight line down to 0 at the next, one step per tick.
export function controlTimelineBeat(engine) {
  let song = engine.gi;
  if (song[G.Tail] !== 0 || song[G.Pattern] < 0) return 0;
  let rows = engine.score.beatOf(song[G.Pattern]), ticks = Math.max(1, engine.ticksOnRow);
  let done = song[G.Row] % rows * ticks + Math.min(song[G.Tick], ticks - 1), whole = rows * ticks;
  return (1000 - Math.trunc((done * 2000 + whole) / (whole * 2)));
}
