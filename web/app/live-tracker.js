// A tracker block in the live chain: every output that the chain hears is a source that plays on (web/lib/tracker-host/sound-worker.js makes its sound), so an edit or a knob
// is heard from the next moment on, without a render of the loop. The outputs of one block share one player. It looks like a looping source to the chain.
// @ample:live-tracker
import { trackerProblem } from '../lib/clientside-tracker.mjs';
import { songLine } from '../lib/tracker-host/song-time.mjs';
import { prepareTrackerSound, TrackerChainPlayer } from './tracker-sound.js';
import { trackerOrigin } from './tracker-source.js';

const outputOf = (port) => (/^lane[1-8]$/.test(port) ? Number(port.slice(4)) : 0);

/** The players of one session of the chain: a map from a block to its player. */
export class LiveTrackers {
  #blocks = new Map(); #context; #clock; #failed;

  /** clock: { span() → { start, length } of the loop in seconds of the window, positionAt(time) → place in it, first() → seconds of the song before the window }. */
  constructor(context, clock, failed) {
    this.#context = context;
    this.#clock = clock;
    this.#failed = failed;
  }

  static prepare(context) { return prepareTrackerSound(context); }

  /** Takes a block in, with its state (tracker-source.js); ports: the outputs that the chain hears. It throws when a browser cannot play it. */
  add(id, node, state, ports) {
    const problem = trackerProblem(state.loaded.module, state.block.params.plugins !== 'off');
    if (problem) throw new Error(`${id}: ${problem}.`);
    this.#blocks.set(id, { state, lead: trackerOrigin(node), outputs: [...new Set(ports.map(outputOf))].sort((a, b) => a - b), player: null, users: 0 });
  }

  has(id) { return this.#blocks.has(id); }
  /** The seconds of the song before the block. */
  #lead({ lead, state: { clock } }) { return songLine(clock, lead, lead) / clock.rate; }

  /** New settings, notes or music of a block. */
  change(id, state, node) {
    const block = this.#blocks.get(id);
    if (!block) return;
    const lead = trackerOrigin(node), moved = lead !== block.lead;
    block.state = state;
    block.lead = lead;
    if (!block.player) return;
    if (moved) this.#begin(block, this.#context.currentTime + .1); else block.player.change(state);
  }

  #begin(block, when) {
    const { start, length } = this.#clock.span(), first = this.#clock.first(), position = this.#clock.positionAt(when);
    block.player.begin(block.state, { from: first + start, length, lead: this.#lead(block) }, when - (position - start), when);
  }

  /** The source of one output; the chain starts, stops and resets it. */
  source(id, port, destination) {
    const block = this.#blocks.get(id), clock = this.#clock, context = this.#context;
    let started = false;
    return {
      start: (when) => {
        if (started) return;
        started = true;
        block.users++;
        if (!block.player) {
          block.player = new TrackerChainPlayer(context, block.outputs, (error) => this.#failed(id, error));
          const { start, length } = clock.span();
          block.player.begin(block.state, { from: clock.first() + start, length, lead: this.#lead(block) }, when);
        }
        block.player.node.connect(destination, block.outputs.indexOf(outputOf(port)));
      },
      stop: () => {
        if (!started) return;
        started = false;
        if (--block.users > 0) { try { block.player.node.disconnect(destination, block.outputs.indexOf(outputOf(port))); } catch { /* apart */ } return; }
        block.player.close();
        block.player = null;
      },
      /** The loop range or the window moved. */
      reset: () => {
        if (!started || block.outputs.indexOf(outputOf(port)) !== 0) return;   // the first output speaks for the block
        const at = context.currentTime + .05, { start, length } = clock.span();
        block.player.move(clock.first() + start, length, at, clock.first() + clock.positionAt(at));
      },
      disconnect() {},
      buffer: null, loopStart: 0, loopEnd: 0,
    };
  }
}
