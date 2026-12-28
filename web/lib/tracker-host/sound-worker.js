// Makes the sound of every tracker that plays on the page: the editor and the blocks of the live chain. One worker, one source per player; the pieces go straight to the
// audio thread (sound-worklet.mjs), and a piece that comes back asks for the next one. What takes long, a walk through a whole song, is asked from sound-maker.js: the old
// music plays on until the answer is there, however long that takes. Play does not wait for it either: the sound begins on an open plan (open-plan.mjs), which knows the
// song a little further than it plays, and the walk gives it its end, its length and its rows later.
import { trackerTimeline } from '../tracker/index.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { ModuleUnpacker } from './module-pack.mjs';
import { TrackerMusicMaker } from './music.mjs';
import { INFO, prepareTracker } from './prepared.mjs';
import { openPlan } from './open-plan.mjs';
import { plansOf } from './run.mjs';
import { openClock } from './song-time.mjs';
import { PIECE, STEP_TICKS, TrackerLoopEngine, TrackerSoundEngine } from './sound-engine.mjs';
import { planOfWalk, plugChaseOf, samenessKnown } from './walked.mjs';

/** Pieces ahead: few for a person who plays along, more in the live chain, more still when some came too late or something slow is about to run. */
const EDITOR_AHEAD = 8, CHAIN_AHEAD = 32, MOST_AHEAD = 24, MOST_STOCK = 72;
/** Milliseconds of a turn that go to the way to a first sound. */
const WARM = 6;
const sources = new Map();
const settled = (walk) => ({ ...walk, plugChase: plugChaseOf(walk.plugChase) });
let slowest = 5;   // milliseconds that the last preparations took at most

class Source {
  constructor(id, port, rate, outputs, maker) {
    this.id = id;
    this.port = port;
    this.rate = rate;
    this.count = outputs;
    this.unpacker = new ModuleUnpacker();
    this.free = [];
    this.out = 0;          // pieces that are on their way or waiting
    this.engine = null;
    this.maker = maker;    // the port of the walks
    this.asked = null;     // one question at a time; what is wanted meanwhile is asked after it
    this.again = null;
    this.questions = 0;
    maker.onmessage = ({ data }) => {
      const { asked, again } = this;
      this.asked = this.again = null;
      if (!data.gone) guarded(this, () => slow(() => this.answered(asked, data)));
      if (again) this.ask(again);
      pump();
    };
    port.onmessage = ({ data }) => {
      for (const sounds of data.back) { this.out--; this.free.push(sounds); }
      if (data.short > 0) this.late();
      pump();
    };
  }

  sounds() { return this.free.pop() ?? Array.from({ length: this.count }, () => new Float32Array(2 * PIECE)); }
  send(message, sounds = []) { this.port.postMessage(message, sounds.map((s) => s.buffer)); if (sounds.length > 0) this.out++; }
  loaded({ packed, names, missing }) { return { module: this.unpacker.unpack(packed), names, missing }; }
  close() { this.send({ flush: true, close: true }); this.port.close(); this.maker.close(); sources.delete(this.id); }

  ask(what) {
    if (this.asked) { this.again = { ...this.again, ...what, keys: what.keys || this.again?.keys }; return; }
    this.asked = { ...what, n: ++this.questions, state: this.state, off: false };
    this.maker.postMessage({ n: this.asked.n, v: this.state.v, before: this.before(), keys: what.keys, play: what.play, chain: what.chain });
  }

  before() { return []; }
}

class EditorSource extends Source {
  ahead = EDITOR_AHEAD; version = 0; turn = 0; what = null; saidOf = new WeakMap();

  constructor(id, port, rate, outputs, maker) {
    super(id, port, rate, 1, maker);
    this.walk = null;
    this.music = new TrackerMusicMaker(rate, (module, options, limits) => planOfWalk(module, options, limits, this.walk));
    this.opener = new TrackerMusicMaker(rate, openPlan);
    this.question = new WeakMap();   // the question that a music is the answer of
    this.madeOf = new WeakMap();     // the state that an open music was made of
    this.opening = null;             // a Play on its way to its first sound: { music, what, state }
    this.waiting = [];               // keys that were pressed before there was anything to play them
    this.keysOf = 0;
    this.over = false;
    this.engine = new TrackerSoundEngine(rate, () => { this.over = true; });
  }

  late() { this.ahead = Math.min(MOST_AHEAD, this.ahead + 4); }
  get wants() { return this.engine.busy; }

  // every version of the music has a number, so the page finds the row that is heard in the rows of that version; as long as the song is still walked, the rows below the
  // frame known are there, and the length is not
  #number(music) {
    if (!this.saidOf.has(music)) {
      this.saidOf.set(music, ++this.version);
      this.#tell(music);
    }
    return this.saidOf.get(music);
  }

  #tell(music) {
    const { open, lengthFrames } = music.plan;
    postMessage({ id: this.id, version: this.saidOf.get(music), rows: music.rows, pattern: music.pattern, frames: open ? null : lengthFrames, known: open ? open.known : null, rate: this.rate });
  }

  before() { return [this.engine.music, this.engine.coming].filter(Boolean).map((music) => this.question.get(music)); }

  /** what: { sequence, start: [order, row], pattern, near, fromRow, rows }; turn: the number of this Play, which goes back with everything that is told about it. */
  play(what, turn = 0) {
    this.what = what;
    this.turn = turn;
    if (this.asked?.play) this.asked.off = true;
    this.#open();
    this.ask({ play: what });
  }

  // the first sound needs the start of the walk only; the whole one is asked as well
  #open() {
    const { state, what } = this;
    if (this.engine.playing) { this.engine.stop(); this.send({ flush: true }); }
    this.opener.said = [];
    const music = this.opener.of(state, what);
    this.madeOf.set(music, state);
    this.opening = { music, what };
    if (this.opener.said.length > 0) postMessage({ id: this.id, said: [...new Set(this.opener.said)] });
    this.warm();
  }

  get warming() { return this.opening !== null; }
  warm() {
    const until = performance.now() + WARM, { music, what } = this.opening, { plan } = music, { open } = plan;
    const last = what.rows > 0 ? (what.fromRow ?? 0) + what.rows : what.fromRow ?? 0;   // a row by itself needs the frame where it ends
    let there = false;
    while (!there) {
      there = !plan.open || open.reach(open.stands && last > 0 ? open.known : 0, STEP_TICKS) && (!plan.open || last === 0 || open.rows.some((r) => r.row >= last));
      if (performance.now() >= until) break;
    }
    if (!there) return;
    this.opening = null;
    this.#begin(music, what);
  }

  /** The text changed: what plays goes over to the new music, the keys play the new instruments. */
  state = null;
  take(v, state) {
    this.state = { v, loaded: this.loaded(state), block: state.block, clock: openClock(state.clock) };
    const on = this.what && (this.opening || (this.engine.playing && !(this.what.rows > 0)));   // a row by itself is not changed while it plays
    const { module } = this.state.loaded;
    if (on && (this.what.pattern >= module.patterns.length || (this.what.pattern < 0 && Math.max(0, this.what.sequence) >= module.sequences.length))) this.stop();
    // the way in was a place in the old order list; the new music is made from the same place, so the frames agree
    const plays = on && this.what;
    if (plays && this.opening) this.#open();
    this.ask(plays ? { keys: true, play: this.what } : { keys: true });
  }

  answered(asked, { keys, walk, same, failed }) {
    if (failed) { if (!asked.off || !asked.play) throw new Error(failed); return; }
    const { state } = asked;
    if (keys) {
      this.walk = keys;
      this.engine.setKeys(this.music.keys(state.loaded, state.block, state.clock));
      this.keysOf = state.v;
      for (const work of this.waiting.splice(0)) work();
    }
    if (!walk || asked.off) return;
    const plays = this.opening?.music ?? this.engine.music;
    if (plays && this.madeOf.get(plays) === state) { this.#walked(plays, walk, asked.n); return; }
    this.walk = walk;
    this.music.said = [];
    const music = this.music.of(state, asked.play);
    this.question.set(music, asked.n);
    for (const old of [this.engine.music, this.engine.coming]) {
      const known = old && same.find(([n]) => n === this.question.get(old));
      if (known) samenessKnown(old.plan, music.plan, known[1]);
    }
    this.#number(music);
    if (this.music.said.length > 0) postMessage({ id: this.id, said: [...new Set(this.music.said)] });
    this.engine.change(music);
  }

  // the walk of what plays already: its end and all its rows
  #walked(music, walk, n) {
    this.question.set(music, n);
    const { open } = music.plan;
    if (open) open.settle(settled(walk), walk.rows); else music.plan.score.fingerprintField ??= walk.fingerprint;   // a short song was walked here already
    if (open) this.#grew(music);
  }

  #grew(music) {
    if (music.plan.options.repeats >= 0 && !music.plan.open) music.rows = trackerTimeline.rows(music.plan, null);
    if (music === this.engine.music) this.engine.planGrew();
    if (this.saidOf.has(music)) this.#tell(music);
  }

  #begin(music, what) {
    let from = 0, until = Infinity;
    if (what.fromRow > 0) from = music.rows.find((r) => r.row >= what.fromRow)?.frame ?? 0;
    if (what.rows > 0) until = music.rows.find((r) => r.row >= (what.fromRow ?? 0) + what.rows)?.frame ?? music.plan.lengthFrames;
    this.send({ flush: true });
    this.over = false;
    this.engine.play(music, from, until);
  }

  /** A key that is pressed before the first instruments are there sounds as soon as they are. */
  key(work) { if (this.keysOf > 0 || this.engine.playing) work(); else this.waiting.push(work); }

  stop() {
    this.opening = null;
    if (this.asked) this.asked.off = true;
    this.again = this.again?.keys ? { keys: true } : null;
    this.engine.stop();
    this.send({ flush: true });
    this.what = null;
    this.waiting = [];
    postMessage({ id: this.id, stopped: this.turn });
  }

  next() {
    const sounds = this.sounds(), music = this.engine.music, known = music?.plan.open?.known, place = this.engine.fill(sounds[0]);
    if (known !== undefined && known !== music.plan.open?.known) this.#grew(music);
    const levels = this.engine.levels ? this.engine.levels.slice() : null, last = this.over;
    this.over = false;
    const now = this.engine.music ?? music;
    this.send({ at: -1, place, turn: this.turn, version: now && place >= 0 ? this.#number(now) : 0, sounds, levels, last, pause: !this.engine.busy }, sounds);
  }
}

class ChainSource extends Source {
  ahead = CHAIN_AHEAD;
  constructor(id, port, rate, outputs, maker) {
    super(id, port, rate, outputs.length, maker);
    this.outputs = outputs;
  }

  late() {}
  get wants() { return this.engine !== null; }
  prepare({ loaded, block, clock, bars, notes }, plan = undefined) {
    const made = prepareTracker(block, loaded, clock, bars, notes, TrackerLimitsK.Server, null, plan);
    this.#say(made.warnings);
    return made;
  }

  #say(warnings) { if (warnings.length > 0) postMessage({ id: this.id, said: [...new Set(warnings)] }); }
  get warming() { return this.engine?.underway === true; }
  warm() { this.engine.warm(WARM); }

  #own(v, state) { this.state = { ...state, clock: openClock(state.clock), v, loaded: this.loaded(state) }; return this.state; }

  begin(v, state, loop, at, now) {
    if (this.asked) this.asked.off = true;
    this.again = null;
    this.send({ cut: now });
    this.opened = this.#own(v, state);
    this.engine = new TrackerLoopEngine(this.rate, this.prepare(this.opened, openPlan), this.outputs, loop, at);
    if (now > at) this.engine.goTo(now);
    this.warm();
    if (plansOf(this.engine.prepared).some((plan) => plan.open)) this.ask({ chain: true });
  }

  take(v, state) {
    const own = this.#own(v, state);
    if (!this.engine) return;
    // a value that glides in needs no new plan
    if (own.loaded.module === this.engine.prepared.module && this.engine.changeValues(this.prepare(own, () => this.engine.prepared.plan))) {
      // the walk of an open plan is still wanted, whatever the values are now
      if (this.asked && this.asked.state !== this.opened) this.asked.off = true;
      this.again = null;
    } else this.ask({ chain: true });
  }

  // walks: one for each plan of the block, in the order prepareTracker makes them
  answered(asked, { walks, failed }) {
    if (asked.off || !this.engine) return;
    if (failed) throw new Error(failed);
    if (asked.state === this.opened) {
      const plans = plansOf(this.engine.prepared);
      if (!plans.some((plan) => plan.open)) return;
      plans.forEach((plan, i) => plan.open?.settle(settled(walks[i]), walks[i].rows));
      this.engine.planGrew();
      this.#say(plans[0].issues.filter((i) => i.severity !== INFO).map((i) => `${i.message} (${i.code})`));
      return;
    }
    let made = 0;
    this.engine.change(this.prepare(asked.state, (module, options, limits) => planOfWalk(module, options, limits, walks[made++])));
  }

  move({ from, length, at, position }) { this.send({ cut: at }); this.engine.moveLoop(from, length, at, position); }
  next() {
    const sounds = this.sounds(), at = this.engine.fill(sounds);
    this.send({ at, place: this.engine.placeAt(at), version: 0, sounds, levels: null, last: false, pause: false }, sounds);
  }
}

const turn = new MessageChannel();
let waiting = false;
turn.port1.onmessage = () => { waiting = false; pump(); };
const goOnSoon = () => { if (!waiting) { waiting = true; turn.port2.postMessage(0); } };

// a little work for every source in turn, then the messages that came meanwhile
function pump() {
  for (const source of [...sources.values()]) {
    if (!source.warming) continue;
    guarded(source, () => source.warm());
    if (source.warming) goOnSoon();
  }
  const until = performance.now() + 8;
  for (let more = true; more;) {
    more = false;
    for (const source of [...sources.values()]) {
      if (!source.wants || source.out >= source.ahead) continue;
      guarded(source, () => source.next());
      more = true;
      if (performance.now() < until) continue;
      goOnSoon();
      return;
    }
  }
}

// something slow comes: what plays gets as much ahead as the slowest one took
function stock(least = 0) {
  for (const source of sources.values()) {
    if (!source.wants) continue;
    const pieces = Math.min(MOST_STOCK, Math.max(least, source.ahead + Math.ceil(1.5 * slowest * source.rate / 1000 / PIECE)));
    while (source.wants && source.out < pieces) if (!guarded(source, () => source.next())) break;
  }
}

function slow(work) {
  stock();
  const began = performance.now();
  work();
  slowest = Math.max(5, 0.8 * slowest, performance.now() - began);
}

function guarded(source, work) {
  try { work(); return true; } catch (error) {
    postMessage({ id: source.id, failed: String(error?.message ?? error) });
    if (source instanceof EditorSource) { source.engine.stop(); source.opening = null; } else source.engine = null;
    return false;
  }
}

// what a message asks; a name that is no task does nothing. The calls are written out: a function is never looked up by a name that came in a message
function editorTask(s, m) {
  switch (m.do) {
    case 'play': s.play(m.what, m.turn); break;
    case 'soon': stock(MOST_STOCK); break;   // a big message is on its way, which takes long to unpack
    case 'state': slow(() => s.take(m.v, m.state)); break;
    case 'stop': s.stop(); break;
    case 'mute': s.engine.setMute(m.channel, m.on); break;
    case 'keyDown': s.key(() => s.engine.keyDown(m.key, m.cell)); break;
    case 'keyUp': s.key(() => s.engine.keyUp(m.key)); break;
    case 'keysUp': s.engine.keysUp(); break;
    default:
  }
}

function chainTask(s, m) {
  switch (m.do) {
    case 'begin': slow(() => s.begin(m.v, m.state, m.loop, m.at, m.now)); break;
    case 'state': slow(() => s.take(m.v, m.state)); break;
    case 'move': if (s.engine) s.move(m); break;
    case 'soon': stock(MOST_STOCK); break;
    default:
  }
}

globalThis.onmessage = ({ data }) => {
  if (data.open) {
    const source = data.open === 'editor' ? new EditorSource(data.id, data.port, data.rate, data.outputs, data.maker)
      : new ChainSource(data.id, data.port, data.rate, data.outputs, data.maker);
    sources.set(data.id, source);
    return;
  }
  const source = sources.get(data.id);
  if (!source) return;
  if (data.close) { source.close(); return; }
  if (source instanceof EditorSource) guarded(source, () => editorTask(source, data));
  else guarded(source, () => chainTask(source, data));
  pump();
};
