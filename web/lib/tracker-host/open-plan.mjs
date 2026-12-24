// A plan that is played while the song is still walked. A walk of 25 minutes of 64 channels takes seconds, and the first sound needs only the frames that come first: so a
// player goes on the first seconds of the walk and lets it run ahead of itself, until the whole walk is done here or comes from sound-maker.js (walked.mjs).
import { optionRulesCheck } from '../tracker/playing/option-rules.mjs';
import { TrackerCheckpoints, TrackerEnd, trackerCapabilities, trackerPlan } from '../tracker/playing/plan.mjs';
import { rowsKnown } from '../tracker/playing/row-walk.mjs';
import { Scan } from '../tracker/playing/scan.mjs';
import { Score } from '../tracker/playing/score.mjs';

/** The walk stays so many seconds ahead of the sound. */
const AHEAD = 10;
const UNKNOWN = Number.MAX_SAFE_INTEGER;

export class OpenPlan {
  #scan;

  /** The arguments of TrackerPlayer.prepare. plan is an ordinary plan, but its lengths are not known: it has them, and open is null, once the walk is done. */
  constructor(module, options, limits) {
    optionRulesCheck(module, options);
    this.#scan = new Scan(new Score(module, options, limits), null);
    const { score, passes, rows } = this.#scan;
    this.plan = trackerPlan(module, options, UNKNOWN, UNKNOWN, -1, TrackerEnd.Finished, [], trackerCapabilities(TrackerCheckpoints.Anywhere, true, 0, false, false, false, false, false, 0),
      { score, passes, open: this });
    rowsKnown(this.plan, rows);
    this.rows = rows;   // of the frames below known, so what is in it is right
    this.ahead = AHEAD * options.sampleRate;
  }

  /** Up to this frame everything is known. */
  get known() { return this.plan.open ? this.#scan.engine.frame : UNKNOWN; }

  /** Whether a player can be made: the way to a start in the middle was gone. */
  get stands() { return this.#scan.stands; }

  /** Walks until a frame of the song is this far behind, for so many ticks at most. True when it is. */
  reach(frame, ticks = UNKNOWN) {
    if (!this.plan.open || (this.stands && this.known >= frame + this.ahead)) return true;
    if (this.#scan.goOn(frame + 2 * this.ahead, ticks)) { this.settle(this.#scan.plan, this.#scan.rows); return true; }
    return this.stands && this.known >= frame + this.ahead;
  }

  /** What a whole walk gave: that of planOfWalk, or the one that was done here. Every player of the plan is told by its planGrew. */
  settle({ lengthFrames, songFrames, loopStartFrame, end, issues, capabilities, passes, ticks, chase, plugChase, fingerprint = null }, rows) {
    if (!this.stands) {   // the walk was faster than the way to the start here
      this.plan.score.chase = chase;
      this.plan.score.plugChase = plugChase;
    }
    if (fingerprint) this.plan.score.fingerprintField = fingerprint;
    Object.assign(this.plan, { lengthFrames, songFrames, loopStartFrame, end, issues, capabilities, passes, ticks, open: null });
    if (rows) { this.rows = rows; rowsKnown(this.plan, rows); }
  }
}

/** For TrackerMusicMaker and prepareTracker, in the place of TrackerPlayer.prepare. */
export const openPlan = (module, options, limits) => new OpenPlan(module, options, limits).plan;
