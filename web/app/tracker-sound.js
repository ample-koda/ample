// The way from the page to the sound of a tracker: one worker for everything that plays (web/lib/tracker-host/sound-worker.js), one that walks through new versions of the
// music meanwhile (sound-maker.js), and an audio node per player that copies what the first one makes. @ample:tracker-sound
import { ModulePacker } from '../lib/tracker-host/module-pack.mjs';
import { sentClock } from '../lib/tracker-host/song-time.mjs';

const ready = new WeakMap(), players = new Map();
let worker = null, maker = null, next = 0;
/** A music of so many cells takes long to unpack, so what plays gets some more ahead first. */
const BIG = 50_000;

/** Loads the audio side of the tracker into a context; every caller waits for the same load. */
export function prepareTrackerSound(context) {
  if (!ready.has(context)) {
    const loading = context.audioWorklet.addModule(new URL('../lib/tracker-host/sound-worklet.mjs', import.meta.url));
    loading.catch(() => ready.delete(context));
    ready.set(context, loading);
  }
  return ready.get(context);
}

function theWorker() {
  if (worker) return worker;
  worker = new Worker(new URL('../lib/tracker-host/sound-worker.js', import.meta.url), { type: 'module' });
  worker.onmessage = ({ data }) => players.get(data.id)?.told(data);
  maker = new Worker(new URL('../lib/tracker-host/sound-maker.js', import.meta.url), { type: 'module' });
  worker.onerror = maker.onerror = (event) => {
    const failed = event.message || 'The sound of the tracker could not be started.';
    worker?.terminate();
    maker?.terminate();
    worker = maker = null;
    for (const player of [...players.values()]) player.told({ failed });
  };
  return worker;
}

/** What both kinds of player share: a number, the node, and the module that goes over once. */
class Player {
  constructor(context, kind, outputs, told) {
    this.context = context;
    this.id = ++next;
    this.packers = [new ModulePacker(), new ModulePacker()];   // each worker has its own copy of the samples
    this.version = 0;
    this.told = told;
    this.node = new AudioWorkletNode(context, 'ample-tracker-sound', { numberOfInputs: 0, numberOfOutputs: outputs.length, outputChannelCount: outputs.map(() => 2) });
    const line = new MessageChannel(), walks = new MessageChannel();
    this.node.port.postMessage({ port: line.port1 }, [line.port1]);
    players.set(this.id, this);
    theWorker().postMessage({ open: kind, id: this.id, port: line.port2, maker: walks.port1, rate: context.sampleRate, outputs }, [line.port2, walks.port1]);
    maker.postMessage({ open: true, id: this.id, port: walks.port2, rate: context.sampleRate }, [walks.port2]);
  }

  tell(message) { if (players.has(this.id)) theWorker().postMessage({ id: this.id, ...message }); }

  /** Both workers get the state, with a number. state: { block, loaded, clock, bars, notes }: the settings and the music. */
  give({ block, loaded, clock, bars = 1, notes = null }, message) {
    if (!players.has(this.id)) return;
    const { module, names, missing } = loaded, v = ++this.version, state = { block, names, missing, clock: sentClock(clock), bars, notes };
    if (module.patterns.reduce((n, p) => n + p.cells.length, 0) > BIG) this.tell({ do: 'soon' });
    theWorker();
    maker.postMessage({ id: this.id, v, state: { ...state, packed: this.packers[1].pack(module) } });
    this.tell({ ...message, v, state: { ...state, packed: this.packers[0].pack(module) } });
  }

  close() {
    if (!players.has(this.id)) return;
    this.tell({ close: true });
    maker?.postMessage({ id: this.id, close: true });
    players.delete(this.id);
    this.node.port.postMessage({ close: true });
    setTimeout(() => this.node.disconnect(), 200);   // its last pieces fade out first
  }
}

/** Plays a block of a song in the loop of the live chain; outputs: 0 for the mix, 1 to 8 for a lane. */
export class TrackerChainPlayer extends Player {
  constructor(context, outputs, failed) { super(context, 'chain', outputs, (data) => { if (data.failed) failed(new Error(data.failed)); }); }

  /** loop: { from, length, lead } in seconds of the song; when: the time of the context where it begins; now: where the sound comes in, when that is later. */
  begin(state, loop, when, now = when) {
    const { sampleRate } = this.context;
    this.give(state, { do: 'begin', loop, at: Math.round(when * sampleRate), now: Math.round(now * sampleRate) });
  }

  change(state) { this.give(state, { do: 'state' }); }

  /** Another loop range from a moment on; position: where the song is then, in seconds. */
  move(from, length, when, position) { this.tell({ do: 'move', from, length, at: Math.round(when * this.context.sampleRate), position }); }
}

/** Plays what the tracker editor asks for: the song, a pattern, the keys. heard is called about 25 times a second with what a person hears then. */
export class TrackerEditorPlayer extends Player {
  // Every Play has a number, and what is told about an earlier one is old news: a Stop just before a Play is answered after that Play has begun.
  #turn = 0;
  #versions = new Map(); #heard = null;

  /** on: { failed(message), said(texts), ended(), changed() }. */
  constructor(context, on) {
    super(context, 'editor', [0], (data) => this.#told(data));
    this.on = on;
    this.playing = false;
    this.node.port.onmessage = ({ data }) => {
      if (data.ended !== undefined) { if (data.ended !== this.#turn) return; this.playing = false; this.#heard = null; on.ended(); return; }
      const [place, version, at, , turn] = data.said;
      if (turn !== this.#turn) return;
      this.#heard = { place, version, at, levels: data.levels };
    };
  }

  #told(data) {
    if (data.version) {
      this.#versions.set(data.version, data);
      for (const old of this.#versions.keys()) { if (this.#versions.size <= 12) break; this.#versions.delete(old); }
    } else if (data.said) this.on.said(data.said);
    else if (data.failed) { this.playing = false; this.on.failed(data.failed); } else if (data.stopped === this.#turn) { this.playing = false; this.#heard = null; this.on.changed(); }
  }

  state(state) { this.give(state, { do: 'state' }); }
  play(what) { this.playing = true; this.#heard = null; this.tell({ do: 'play', what, turn: ++this.#turn }); this.on.changed(); }
  stop() { this.playing = false; this.#heard = null; this.tell({ do: 'stop' }); }
  mute(channel, on) { this.tell({ do: 'mute', channel, on }); }
  keyDown(key, cell) { this.tell({ do: 'keyDown', key, cell }); }
  keyUp(key) { this.tell({ do: 'keyUp', key }); }
  keysUp() { this.tell({ do: 'keysUp' }); }

  /** The rows of a version of the music when it is known which one sounds at a frame of it; null while that is not known yet, or no more. A music without rows has an empty list. */
  rowsAt(version, frame) {
    const music = this.#versions.get(version);
    return !music || (music.known !== null && frame >= music.known) ? null : music.rows;
  }

  /** What is heard now: { version, frame, rows, pattern, rate, levels }, or null when nothing plays or is told of yet. */
  heard() {
    const h = this.#heard, music = h && this.#versions.get(h.version);
    if (!this.playing || !music || h.place < 0) return null;
    const { context } = this, late = (context.outputLatency || context.baseLatency || 0) * context.sampleRate, gone = context.currentTime * context.sampleRate - h.at - late;
    const frame = Math.max(0, Math.min(h.place + gone, h.place + context.sampleRate));
    // while a long song is still walked, its rows are known as far as the frame known
    const rows = this.rowsAt(h.version, frame) ?? [];
    return { version: h.version, frame, rows, pattern: music.pattern, rate: music.rate, levels: h.levels };
  }
}
