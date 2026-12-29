// The slow half of a new version of the music for one player: it gets the same states as the player and answers what the player asks. No sound is made here.
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { samenessUntil } from '../tracker/playing/sameness.mjs';
import { ModuleUnpacker } from './module-pack.mjs';
import { TrackerMusicMaker } from './music.mjs';
import { prepareTracker } from './prepared.mjs';
import { plansOf } from './run.mjs';
import { openClock } from './song-time.mjs';
import { walkOf } from './walked.mjs';

/** So many states are kept for a question that is still on its way. */
const KEEP = 3;

export class WalkMaker {
  #unpacker = new ModuleUnpacker(); #states = new Map(); #newest = 0; #parked = null; #plans = new Map();

  constructor(port, rate) {
    this.port = port;
    this.maker = new TrackerMusicMaker(rate);
    port.onmessage = ({ data }) => this.answer(data);
  }

  take(v, { packed, names, missing, ...state }) {
    this.#states.set(v, { ...state, clock: openClock(state.clock), loaded: { module: this.#unpacker.unpack(packed), names, missing } });
    this.#newest = v;
    this.#states.delete(v - KEEP);
    const parked = this.#parked;
    this.#parked = null;
    if (parked) this.answer(parked);
  }

  /** { n, v, before, keys, play, chain }: of state v the plan of the keys, of what the editor plays, or all plans of the block; before: the plans it is compared with. */
  answer(asked) {
    const { n, v, before = [], keys, play, chain } = asked, state = this.#states.get(v);
    if (!state && v > this.#newest) { this.#parked = asked; return; }   // the question was faster than the state
    if (!state) { this.port.postMessage({ n, gone: true }); return; }
    const told = { n, keys: null, walk: null, walks: null, same: [] };
    try {
      if (keys) told.keys = walkOf(this.maker.keys(state.loaded, state.block, state.clock).plan);
      // one walk for each plan: with "placements restart" a placement has its own when the tempo of the song changes
      if (chain) told.walks = plansOf(prepareTracker(state.block, state.loaded, state.clock, state.bars, state.notes, TrackerLimitsK.Server)).map(walkOf);
      if (play) {
        const { plan } = this.maker.of(state, play);
        told.walk = walkOf(plan);
        for (const old of this.#plans.keys()) if (!before.includes(old)) this.#plans.delete(old);
        for (const [old, one] of this.#plans) told.same.push([old, samenessUntil(one, plan)]);
        this.#plans.set(n, plan);
      }
    } catch (error) { told.failed = String(error?.message ?? error); }
    this.port.postMessage(told);
  }

  close() { this.port.close(); }
}
