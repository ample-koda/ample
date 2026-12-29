// The twin of src/Ample.Tracker/Playing/Scan.cs: the same names, the same order of work, the same bits.
import { addTo, checkToken } from '../base.mjs';
import { TrackerPlaceK } from '../model/enums.mjs';
import { IssueList } from '../model/issue-list.mjs';
import { BuiltIn, BuiltInKind } from './built-in.mjs';
import { Engine } from './engine.mjs';
import { G, V, W } from './layout.g.mjs';
import { optionRulesText } from './option-rules.mjs';
import { TrackerTail } from './options.mjs';
import { TrackerCheckpoints, TrackerEnd, trackerCapabilities, trackerPlan, trackerRowTime } from './plan.mjs';
import { PluginChase } from './plugin-chase.mjs';
import { PluginRack } from './plugin-rack.mjs';
import { rowsKnown } from './row-walk.mjs';
import { Score } from './score.mjs';
import { silentMoveGo } from './silent-move.mjs';
import { VoiceReader } from './voice-reader.mjs';

// Only here: what a chase found at every row on its way, so another start in the same song goes on where the last one ended. Kept is what changes from row to row.
class ChaseTrail {
  static #last = new WeakMap();
  engine = null; seen = new Set(); n = 0;
  // The song stops by itself where the walk is.
  over = false;
  #text = ''; #now = null; #rows = new Map(); #ends = []; #places = []; #values = [];

  // The trail of this song with these options; the start of the song does not matter to it.
  static of(score, options) {
    let own = { ...options, startOrder: 0, startRow: 0, notes: [] }, text = optionRulesText(own), trail = ChaseTrail.#last.get(score.module);
    if (trail?.#text === text) return trail;
    trail = new ChaseTrail();
    trail.#text = text;
    trail.engine = new Engine(new Score(score.module, own, score.limits), null, null, false);
    trail.#now = new Int32Array(trail.engine.makeChase().length);
    ChaseTrail.#last.set(score.module, trail);
    return trail;
  }

  // Takes the row that comes next, the first time.
  keep(engine) {
    let key = engine.aheadOrder * 1024 + engine.aheadRow;
    if (this.#rows.has(key)) return;
    let chase = engine.makeChase();
    for (let i = 0; i < chase.length; i++) {
      if (chase[i] === this.#now[i]) continue;
      this.#places.push(i);
      this.#values.push(chase[i]);
    }

    this.#now = chase;
    this.#rows.set(key, this.#ends.length);
    this.#ends.push(this.#places.length);
  }

  // What the rows before a row leave behind, or null when no walk came there yet.
  at(order, row) {
    let number = this.#rows.get(order * 1024 + row);
    if (number === undefined) return null;
    let chase = new Int32Array(this.#now.length);
    for (let i = 0; i < this.#ends[number]; i++) chase[this.#places[i]] = this.#values[i];
    return chase;
  }
}

// Plays a whole song without sound: how long it is, where it ends and goes on again, how many voices it wants.
export class Scan {
  // So many first frames of ticks are kept for RestorePoint.
  static mostTicks = 4_000_000;
  score = null;
  options = null;
  token = null;
  issues = null;
  visited = new Map();
  passes = [];
  ticks = [];
  engine = null;
  reader = null;
  reached = new Map();
  worked = 0;
  voices = 0;
  loopStart = -1;
  end = TrackerEnd.Finished;
  whole = null;
  from = 0;

  // Only here: the walk can be done in steps, so a player can play beside it (goOn), and it keeps the rows, which the C# side walks again.
  rows = [];
  left = 0;
  seeking = null;
  song = -1;
  plan = null;

  // A song that starts at its own first row, or, with the plan of the whole song, at a frame of that plan where a row starts.
  constructor(score, token, whole = null, from = 0) {
    this.whole = whole;
    this.from = from;
    this.score = score;
    this.token = token;
    this.options = score.options;
    this.issues = new IssueList(score.limits.maxIssues);
    this.engine = new Engine(score, null, null, false);
    this.reader = new VoiceReader(this.engine);
    this.left = this.options.repeats;
    let seeks = this.options.playPatterns && (whole !== null || this.options.startOrder > 0 || this.options.startRow > 0);
    if (seeks) this.seeking = {};
  }

  // The plan.
  run() {
    checkToken(this.token);
    while (!this.goOn(Number.MAX_SAFE_INTEGER, Number.MAX_SAFE_INTEGER));
    return this.plan;
  }

  // Whether the engine stands at the first row, so that the song can be played as far as it was walked.
  get stands() { return this.seeking === null; }

  // Goes on to a frame, for so many ticks at most. True when the whole song was walked: then the plan is there.
  goOn(until, ticks) {
    if (this.plan !== null) return true;
    if (this.seeking !== null && !this.chase(ticks)) return false;
    let song = this.options.playPatterns ? this.playSong(until, ticks) : this.playNotes(until, ticks);
    if (song < 0) return false;
    this.plan = this.finish(song);
    return true;
  }

  finish(song) {
    let plugins = this.needsPlugins(false), built = this.needsPlugins(true);
    let length = song;
    if (this.options.tail === TrackerTail.Ring && this.end !== TrackerEnd.LimitReached) length = this.ring(song, plugins || built);
    if (this.end === TrackerEnd.LimitReached) {
      this.issues.warn('AMP5800',
        `The song is cut at frame ${song}: it passes the limit of ${this.options.maxFrames} frames or ${this.score.limits.maxTicks} ticks.`,
        TrackerPlaceK.None);
    }

    if (this.engine.turned.limited) {
      this.issues.warn('AMP5800',
        `Samples that an effect (EFx) changes pass the limit of ${this.score.limits.maxMutatedBytes} bytes; they stay as they are.`,
        TrackerPlaceK.None);
    }

    this.tellPlugins();
    let can = trackerCapabilities(TrackerCheckpoints.Anywhere, !plugins, this.voices, this.engine.lost > 0, this.score.hasOpl,
      this.score.hasPaula, built, plugins, 0);
    let plan = trackerPlan(this.score.module, this.options, length, song, this.loopStart, this.end, this.issues.items, can,
      { score: this.score, passes: [...this.passes], ticks: Int32Array.from(this.ticks) });
    while (this.rows.length > 0 && this.rows[this.rows.length - 1].frame >= song) this.rows.pop();
    rowsKnown(plan, this.rows);
    return plan;
  }

  // One tick of silence: everything moves on as it does with sound.
  move() {
    while (this.engine.gi[G.Left] > 0) {
      if (this.engine.nextOutside <= this.engine.frame) this.engine.strikeInside();
      this.voices = Math.max(this.voices, silentMoveGo(this.engine, this.reader));
    }
  }

  begin() {
    if (this.ticks.length < Scan.mostTicks && this.engine.frame < 2147483647) this.ticks.push(this.engine.frame);
    this.engine.beginTick();
    if (this.engine.rowBegan) {
      let g = this.engine.gi;
      this.rows.push(trackerRowTime(this.engine.frame, g[G.Order], g[G.Pattern], g[G.Row], this.passes.length, g[G.Speed], g[G.Tempo]));
    }

    if (++this.worked % 1024 === 0) checkToken(this.token);
  }

  // What makes a row the same as one that was played: its place, and the pattern loops that are running.
  keyOf() {
    let key = this.engine.aheadOrder * 1024 + this.engine.aheadRow;
    let hash = 0;
    for (let c = 0; c < this.score.channels; c++) {
      let v = c * V.Size;
      if (this.engine.vi[v + V.LoopCount] === 0) continue;
      hash = Scan.mixed(Scan.mixed(hash, c + 1), this.engine.vi[v + V.LoopCount]);
    }

    if (this.engine.gi[G.Broken] !== 0 && this.engine.gi[G.RowDelay] > 1) hash = Scan.mixed(hash, 7);
    return key + (hash & 0x3FFFFFF) * 67108864;
  }

  loopsRun() {
    for (let c = 0; c < this.score.channels; c++) {
      if (this.engine.vi[c * V.Size + V.LoopCount] !== 0) return true;
    }

    return false;
  }

  static mixed(hash, value) { return Math.imul(hash ^ value ^ (hash >> 15), 16777619) + 1 | 0; }

  // Plays up to the first row, for the speed, the tempo, the volumes and the values of the plugins that it finds there. Without the
  // whole plan that is the first time that the song comes at that row.
  chase(ticks) {
    // two starts may be on the same trail, a step each in turn, so both look where it is by now
    if ((!this.seeking.before || this.seeking.trail) && !this.beginChase()) return true;
    let { trail, kept, rack, before, most, voice, seen } = this.seeking;
    let own = this.engine, n = this.seeking.n, stop = Math.min(this.score.limits.maxTicks, n + ticks), found = false;
    this.engine = before;
    for (; n < stop && before.frame < most; n++) {
      let here = this.whole !== null && before.frame >= this.from;
      if (this.whole === null && before.rowEnds) {
        before.lookAhead();
        found = before.aheadEmpty || (before.aheadOver && !this.loopsRun()) || !addTo(seen, this.keyOf());
        if (found) break;
        trail?.keep(before);
        here = before.aheadOrder === this.options.startOrder && before.aheadRow === this.options.startRow;
      }

      if (here) {
        this.score.chase = before.makeChase();
        if (kept !== null) rack.give(kept);
        this.score.plugChase = kept;
        trail?.seen.delete(this.keyOf());   // the next start goes on from this very row
        found = true;
        break;
      }

      before.beginTick();
      Scan.pass(before, voice);
      rack?.settle();
      found = before.gi[G.Stopped] !== 0;
      if (found && trail) trail.over = true;
      if (found) break;
      if (n % 1024 === 0) checkToken(this.token);
    }

    this.engine = own;
    this.seeking.n = n;
    if (trail) trail.n = n;
    if (!found && n < this.score.limits.maxTicks && before.frame < most) return false;
    this.seeking = null;
    this.engine.reset();
    return true;
  }

  // False when an earlier walk came by this row: then it is done.
  beginChase() {
    let trail = this.whole === null && this.score.module.plugins.length === 0 ? ChaseTrail.of(this.score, this.options) : null;
    if (trail !== null) {
      let known = trail.at(this.options.startOrder, this.options.startRow);
      if (known !== null || trail.over) {
        this.score.chase = known ?? this.score.chase;
        this.seeking = null;
        this.engine.reset();
        return false;
      }

      this.seeking = { trail, kept: null, rack: null, before: trail.engine, most: this.options.maxFrames, voice: null, seen: trail.seen, n: trail.n };
      return true;
    }

    let all = this.whole === null
      ? new Score(this.score.module, { ...this.options, startOrder: 0, startRow: 0, notes: [] }, this.score.limits)
      : this.whole.score ?? new Score(this.whole.module, this.whole.options, this.score.limits);
    let kept = all.module.plugins.length > 0 ? new PluginChase() : null;
    let rack = kept === null ? null : new PluginRack(all, kept);
    if (rack !== null) rack.keeps = kept;
    let before = new Engine(all, rack, null, false);
    if (this.whole !== null) {
      before.endFrame = this.whole.songFrames;
      before.passes = this.whole.passes;
    }

    this.seeking = {
      kept, rack, before, most: this.whole === null ? this.options.maxFrames : this.whole.songFrames,
      voice: all.options.notes.length > 0 ? new VoiceReader(before) : null, seen: new Set(), n: 0,
    };
    return true;
  }

  // Leaves a tick behind; the voices are followed only when notes from outside may start inside it.
  static pass(before, voice) {
    if (voice === null) {
      before.frame += before.gi[G.Left];
      before.gi[G.Left] = 0;
      return;
    }

    while (before.gi[G.Left] > 0) {
      if (before.nextOutside <= before.frame) before.strikeInside();
      silentMoveGo(before, voice);
    }
  }

  playSong(until, ticks) {
    let limit = this.options.endOrder;
    while (true) {
      if (this.engine.frame >= until || ticks-- <= 0) return -1;
      if (this.engine.rowEnds) {
        this.engine.lookAhead();
        if (this.engine.aheadEmpty) return this.engine.frame;
        // a pattern loop that still runs goes on after the list starts again: that is no row that was played (RowVisitor.cpp, Visit)
        let over = this.engine.aheadOver && !this.loopsRun();
        if (limit >= 0 && this.engine.frame > 0 && this.engine.aheadOrder === limit
          && this.engine.aheadRow === this.options.endRow && !over) return this.engine.frame;
        let key = this.keyOf(), first = (this.visited.get(key) ?? -1);
        if (over || first >= 0) {
          if (this.left === 0 || this.engine.frame === 0) {
            this.end = over ? TrackerEnd.Finished : TrackerEnd.LoopsBack;
            this.loopStart = over && this.score.restart < 0 ? -1 : first;
            return this.engine.frame;
          }

          if (this.left > 0) this.left--;
          this.passes.push(this.engine.frame);
          this.visited.clear();
        }

        this.visited.set(key, this.engine.frame);
      }

      if (this.worked >= this.score.limits.maxTicks) return this.cut(this.engine.frame);
      this.begin();
      if (this.engine.frame + this.engine.gi[G.Left] > this.options.maxFrames) return this.cut(this.options.maxFrames);
      this.move();
      if (this.engine.gi[G.Stopped] === 0) continue;
      this.end = TrackerEnd.StopEffect;
      return this.engine.frame;
    }
  }

  cut(frame) {
    this.end = TrackerEnd.LimitReached;
    return frame;
  }

  // Only notes from outside: the song ends at the first tick after the last of them.
  playNotes(until, ticks) {
    while (this.engine.nextOutside !== Number.MAX_SAFE_INTEGER) {
      if (this.engine.frame >= until || ticks-- <= 0) return -1;
      if (this.worked >= this.score.limits.maxTicks) return this.cut(this.engine.frame);
      this.begin();
      if (this.engine.frame + this.engine.gi[G.Left] > this.options.maxFrames) return this.cut(this.options.maxFrames);
      this.move();
    }

    return this.engine.frame;
  }

  // Whether a voice is not heard any more and will not be again.
  isOver(c) {
    let v = c * V.Size, w = c * W.Size;
    if (this.engine.vi[v + V.Length] === 0 || this.engine.vi[v + V.Opl] !== 0) return true;
    let still = this.engine.vd[w + W.GoalL] === 0 && this.engine.vd[w + W.GoalR] === 0
      && this.engine.vd[w + W.GainL] === 0 && this.engine.vd[w + W.GainR] === 0;
    return (still || this.engine.leavesOut(v)) && this.engine.vi[v + V.VolOn] === 0;
  }

  // What rings on after the song: until every voice is silent, or the whole time when a plugin may echo.
  ring(song, whole) {
    let most = song + this.options.tailSeconds * this.score.rate, fm = song;
    if (whole) this.keepTicks(most);
    if (whole) return most;
    this.engine.endFrame = song;
    if (this.engine.opl !== null) fm = Math.min(most, song + this.engine.opl.tailFrames(this.score));
    while (this.engine.frame < most && this.worked < this.score.limits.maxTicks) {
      this.begin();
      let over = this.engine.nextOutside === Number.MAX_SAFE_INTEGER;
      for (let c = 0; c < this.score.voices; c++) over = over && this.isOver(c);
      if (over) break;
      this.move();
    }

    let until = Math.min(most, this.engine.frame);
    this.engine.gi[G.Left] = 0;
    return Math.max(until, fm);
  }

  // The ticks of a tail whose sound does not matter for its length.
  keepTicks(until) {
    this.engine.endFrame = this.engine.frame;
    while (this.engine.frame < until && this.worked < this.score.limits.maxTicks) {
      this.begin();
      this.move();
    }
  }

  // Whether a slot that something plays through holds a built-in effect, or a plugin of the machine.
  needsPlugins(builtIn) {
    for (const plugin of this.score.module.plugins) {
      let kind = BuiltIn.kindOf(plugin);
      if (plugin.id === 0 && plugin.magic === 0) continue;
      if (builtIn ? kind === BuiltInKind.None || kind === BuiltInKind.Midi : kind !== BuiltInKind.None) continue;
      if (this.isReached(plugin.slot)) return true;
    }

    return false;
  }

  // Whether a channel, an instrument, the sum or a slot before it leads to a slot.
  // Each slot is worked out once: a file can have more ways through its slots than anyone can walk (issue 3272).
  isReached(slot) {
    let known = this.reached.get(slot);
    if (known === undefined) {
      known = this.leadsTo(slot);
      this.reached.set(slot, known);
    }

    return known;
  }

  leadsTo(slot) {
    for (const plugin of this.score.module.plugins) {
      if (plugin.slot === slot && (plugin.routing & 1) !== 0) return true;
      if (plugin.output === slot && plugin.slot < slot && this.isReached(plugin.slot)) return true;
    }

    for (const channel of this.score.module.channels) {
      if (channel.plugin === slot) return true;
    }

    for (let i = 1; i < this.score.instruments.length; i++) {
      if (this.score.instruments[i].source.plugin === slot) return true;
    }

    return false;
  }

  tellPlugins() {
    for (const plugin of this.score.module.plugins) {
      if (BuiltIn.kindOf(plugin) !== BuiltInKind.None || (plugin.id === 0
        && plugin.magic === 0) || !this.isReached(plugin.slot)) continue;
      let notes = this.engine.unplayed[plugin.slot & 255];
      let name = plugin.name !== '' ? plugin.name : plugin.library !== '' ? plugin.library : 'a plugin without a name';
      this.issues.warn('AMP7051', notes > 0 ? `Slot ${plugin.slot} is ${name}. Without it ${notes} notes are silent.`
        : `Slot ${plugin.slot} is ${name}. Without it the sound passes unchanged.`, TrackerPlaceK.None);
    }
  }
}
