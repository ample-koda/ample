// The sound of the tracker editor and of the live chain, in pieces of 256 frames. It runs in a worker (sound-worker.js), so the audio thread only copies.
// TrackerSoundEngine is the twin of src/Ample.Serendipity/Tracker/TrackerSound.cs; TrackerLoopEngine plays a block of a song in the loop of the live chain.
import { TrackerPlayer } from '../tracker/index.mjs';
import { samenessUntil } from '../tracker/playing/sameness.mjs';
import { placeInNew } from './music.mjs';
import { SongClock } from '../song-clock.mjs';
import { OUTPUTS, plansOf, TrackerRun } from './run.mjs';

export const PIECE = 256;
/** The virtual channels of the keys; those below them are for the notes of a song. */
export const FIRST_KEY = 57, LAST_KEY = 64;
const MOST_STATES = 48, MOST_MUTE = 64;
/** The frames that a new version of the music is caught up with between two pieces, so the sound never waits. */
const CATCH_UP = 8192;

export class TrackerSoundEngine {
  #rate; #music = null; #song = null; #keys = null; #stopAt = Infinity; #states = []; #nextState = 0; #muted = new Set(); #held = new Map(); #nextKey = FIRST_KEY; #quiet = 0;
  #coming = null; #levels = new Float32Array(0);

  /** ended(why): the music came to its end (null) or could not go on. */
  constructor(rate, ended = () => {}) {
    this.#rate = rate;
    this.ended = ended;
  }

  get playing() { return this.#song !== null; }
  get music() { return this.#music; }
  /** The version that is caught up with, or null. */
  get coming() { return this.#coming?.music ?? null; }
  get position() { return this.#song?.position ?? -1; }
  /** The peak of every channel in the last piece. */
  get levels() { return this.#song ? this.#levels : null; }

  /** Plays from a frame up to another one. */
  play(music, from = 0, until = Infinity) {
    const player = new TrackerPlayer(music.plan);
    if (from > 0) player.advance(Math.min(from, music.plan.lengthFrames), null);
    this.#take(music, player);
    this.#stopAt = until;
    this.#coming = null;
  }

  /** The walk of what plays is done, so its end is known now. */
  planGrew() { this.#song?.planGrew(); }

  #take(music, player) {
    this.#music = music;
    this.#song = player;
    this.#states = [];
    this.#nextState = player.position;
    this.#held.clear();
    for (const channel of this.#muted) this.#mute(player, channel, true);
    this.#levels = new Float32Array(music.plan.module.channels.length);
  }

  /** Goes over to another version of the music at a frame that is still to come; false when something else plays. */
  change(next) {
    if (!this.#song || this.#music.pattern !== next.pattern) return false;
    this.#coming = this.#version(next, 0.05);
    return true;
  }

  #place(next, lead) {
    const before = this.#music.plan, there = this.#song.position + Math.trunc(lead * this.#rate);
    return { there, place: Math.min(placeInNew(before, next.plan, there, this.#music.rows, next.rows), next.plan.lengthFrames) };
  }

  #version(next, lead) {
    const before = this.#music.plan, { there, place } = this.#place(next, lead), same = samenessUntil(before, next.plan), player = new TrackerPlayer(next.plan);
    const state = this.#states.findLast((s) => s.frame <= same && s.frame <= place);
    if (state) player.adoptState(state.words, before);
    return { music: next, player, there, place, lead };
  }

  // a little of the way each time; when the song passed the frame before the new version was there, a later frame is taken
  #catchUp() {
    const c = this.#coming;
    if (!c || c.player.position >= c.place) return;
    c.player.advance(Math.min(CATCH_UP, c.place - c.player.position), null);
    if (c.player.position >= c.place || this.#song.position <= c.there) return;
    const later = this.#place(c.music, c.lead * 2);
    this.#coming = later.place < c.player.position ? this.#version(c.music, c.lead * 2) : { ...c, ...later, lead: c.lead * 2 };   // the way that was made is kept
  }

  stop() {
    this.#music = null;
    this.#song = null;
    this.#coming = null;
    this.#states = [];
    this.#held.clear();
  }

  setMute(channel, on) {
    if (on) this.#muted.add(channel); else this.#muted.delete(channel);
    if (this.#song) this.#mute(this.#song, channel, on);
  }

  setKeys(music) { this.#keys = music ? new TrackerPlayer(music.plan) : null; }

  #mute(player, channel, on) { if (channel >= 1 && channel <= MOST_MUTE) player.setMute(channel, on); }
  get #sounding() { return this.#song ?? this.#keys; }

  keyDown(key, cell) {
    const player = this.#sounding;
    if (!player) return;
    if (this.#held.has(key)) player.stopNote(this.#held.get(key));
    const channel = this.#nextKey;
    this.#nextKey = channel === LAST_KEY ? FIRST_KEY : channel + 1;
    this.#held.set(key, channel);
    player.playNote(channel, cell);
    this.#quiet = 0;
  }

  keyUp(key) {
    if (this.#held.has(key)) this.#sounding?.stopNote(this.#held.get(key));
    this.#held.delete(key);
  }

  keysUp() { for (const key of [...this.#held.keys()]) this.keyUp(key); }

  /** Whether there is something to hear: the song, or a key that has not died away. */
  get busy() { return this.#song !== null || (this.#keys !== null && this.#quiet < 8); }

  /** Makes the next piece, interleaved stereo; gives the frame of the music at its start, or -1. */
  fill(piece) {
    if (this.#coming) this.#catchUp();
    const frames = piece.length / 2;
    if (!this.#song) {
      const own = this.#keys;
      if (!own) { piece.fill(0); return -1; }
      if (own.position + frames > own.lengthFrames) own.restart();
      own.render(piece, null, frames);
      this.#quiet = this.#held.size === 0 && own.voicesInUse === 0 ? this.#quiet + 1 : 0;
      return -1;
    }
    const place = this.#song.position, { plan } = this.#music;
    if (plan.open) { plan.open.reach(place); if (!plan.open) this.planGrew(); }
    for (let done = 0; done < frames;) {
      const player = this.#song, c = this.#coming;
      if (c && c.player.position >= c.place && player.position >= c.there) {
        this.#coming = null;
        this.#take(c.music, c.player);
        continue;
      }
      const end = Math.min(this.#stopAt, player.lengthFrames);
      if (player.position >= end) {
        if (this.#music.pattern < 0 || this.#stopAt !== Infinity) {
          piece.fill(0, done * 2);
          this.stop();
          this.ended(null);
          return place;
        }
        player.restart();   // a pattern alone begins again
        for (const channel of this.#muted) this.#mute(player, channel, true);
        continue;
      }
      if (player.position >= this.#nextState) this.#keep(player);
      let most = Math.min(frames - done, end - player.position);
      if (c && player.position < c.there) most = Math.min(most, c.there - player.position);
      player.render(piece.subarray(done * 2, (done + most) * 2), null, most);
      done += most;
    }
    this.#song.channelPeaks(this.#levels);
    return place;
  }

  // a state every two seconds; when there are many, every second one goes, so a long song has them everywhere
  #keep(player) {
    // a state is made with a hash of the whole module, which comes with the walk
    if (this.#music.plan.open) { this.#nextState = player.position + this.#rate; return; }
    if (this.#states.length >= MOST_STATES) this.#states = this.#states.filter((_, i) => i === 0 || i === this.#states.length - 1 || i % 2 === 1);
    if ((this.#states.at(-1)?.frame ?? -1) < player.position) this.#states.push({ frame: player.position, words: player.saveState() });
    this.#nextState = player.position + 2 * this.#rate;
  }
}

/** The seconds of a way that are gone at once; a longer one goes in steps, with silence meanwhile. */
const NEAR = 5;
/** The ticks of a walk between two looks at the clock. */
export const STEP_TICKS = 128;
/** On such a way a state is kept every minute, for the next one. */
const KEEP_EVERY = 60, MOST_KEPT = 32;

/**
 * A block of a song in the loop of the live chain. The chain gives its loop in seconds of the block's own time: { from, length }, and t0, the frame of the context where it
 * begins. Every piece belongs to a frame of the context, so the block stays with the other sounds of the chain whatever happens. A block that begins later in the song has a
 * lead: its first frame is that much after the start of the song, and it is silent before.
 */
export class TrackerLoopEngine {
  #rate; #prepared; #run; #loop; #t0; #at; #start = null; #coming = null; #outputs; #piece; #view = new Array(OUTPUTS).fill(null); #lead; #under = false; #kept = []; #farthest = new Map();

  /** prepared: of prepareTracker; outputs: the numbers of the outputs that are heard (0 the mix, 1 to 8). */
  constructor(rate, prepared, outputs, { from, length, lead = 0 }, t0) {
    this.#rate = rate;
    this.#lead = Math.round(lead * rate);
    this.#outputs = outputs;
    this.#loop = { from: Math.round(from * rate), length: Math.max(1, length * rate) };
    this.#t0 = t0;
    this.#at = t0;
    this.#prepared = prepared;
    this.#run = null;
    if (this.#open) this.#under = true;
    else this.#run = this.#ready(prepared, this.#first);
    this.#piece = outputs.map(() => new Float32Array(2 * PIECE));
  }

  get at() { return this.#at; }
  get outputs() { return this.#outputs; }

  #ready(prepared, frame) {
    const run = new TrackerRun(prepared);
    run.advance(frame);
    this.#start = { frame, state: run.saveState() };
    return run;
  }

  /** Whether the walk of a plan is not done yet; a block has more than one plan when its placements begin again at other tempos of the song. */
  get #open() { const { plan, plans } = this.prepared; return Boolean(plan.open) || (plans?.some((p) => p.open) ?? false); }

  // walks the plans that are open so far ahead of a place that it can sound; false when that takes more than so many ticks
  #ahead(position, ticks) { return this.#run.needsAt(position).every(({ plan, frame }) => !plan.open || plan.open.reach(frame, ticks)); }

  /** The place where the loop begins. */
  get #first() { return Math.max(0, this.#loop.from - this.#lead); }

  /** Whether it is still on its way to its place: warm() goes on, and it is silent until it is there. */
  get underway() { return this.#under; }

  /** Goes on for some milliseconds; false when it is there, and sounds from the next piece on. */
  warm(milliseconds) {
    const until = performance.now() + milliseconds;
    while (this.#under) {
      this.#step();
      if (performance.now() >= until) break;
    }
    return this.#under;
  }

  // first to the begin of the loop, whose state is kept, then to where the song is by now
  #step() {
    const open = plansOf(this.prepared).filter((plan) => plan.open), position = this.#run?.position ?? 0, first = open.find((plan) => !plan.open.stands);
    if (first) { first.open.reach(0, STEP_TICKS); return; }
    this.#run ??= new TrackerRun(this.#prepared);
    const goal = this.#start ? Math.max(0, this.placeAt(this.#at)) : this.#first;
    if (position > goal) this.#back(goal);
    else if (goal - position > (this.#start ? this.#rate / 4 : 0)) {
      if (position - (this.#kept.at(-1)?.frame ?? 0) >= KEEP_EVERY * this.#rate && this.#kept.length < MOST_KEPT) this.#kept.push({ frame: position, state: this.#run.saveState() });
      // it does not wait for the walk, which another thread does meanwhile; planGrew goes back when the song turns out to end before
      this.#run.advance(Math.min(CATCH_UP, goal - position));
      const { player } = this.#run;
      this.#farthest.set(player.plan, Math.max(this.#farthest.get(player.plan) ?? 0, player.position));
    } else if (!this.#start) this.#start = { frame: goal, state: goal > 0 ? this.#run.saveState() : null };
    else if (open.length > 0 && !this.#ahead(position, STEP_TICKS)) return;
    else if (open.some((plan) => !plan.open)) this.planGrew();
    else {
      this.#under = false;
      this.#seek(this.placeAt(this.#at));
    }
  }

  /** The whole walk of what plays is done, or that of one of its plans. */
  planGrew() {
    if (this.#run && this.#under && [...this.#farthest].some(([plan, frame]) => !plan.open && frame > plan.songFrames)) {
      this.#prepared = this.#run.prepared;
      this.#run = this.#start = null;
      this.#kept = [];
      this.#farthest.clear();
    }
    this.#run?.planGrew();
  }

  /** The first frame of the context of a pass through the loop. */
  #passStart(pass) { return this.#t0 + Math.round(pass * this.#loop.length); }
  #passOf(at) {
    let pass = Math.max(0, Math.floor((at - this.#t0) / this.#loop.length));
    while (this.#passStart(pass + 1) <= at) pass++;
    while (pass > 0 && this.#passStart(pass) > at) pass--;
    return pass;
  }

  /** The place in the block's own time at a frame of the context; below 0 before the block begins. */
  placeAt(at) { return this.#loop.from - this.#lead + at - this.#passStart(this.#passOf(at)); }

  /** Another loop from a frame of the context on: position is where the block is then, in seconds. */
  moveLoop(from, length, at, position) {
    this.#loop = { from: Math.round(from * this.#rate), length: Math.max(1, length * this.#rate) };
    this.#t0 = at - Math.round(position * this.#rate) + this.#loop.from;
    this.#start = null;
    this.goTo(at);
  }

  /** Goes on at a frame of the context (the pieces behind it were thrown away). */
  goTo(at) {
    this.#at = at;
    this.#coming = null;
    if (this.#under) return;
    const place = Math.max(0, this.placeAt(at)), from = this.#run.position <= place ? this.#run.position : this.#nearest(place)?.frame ?? 0;
    if (place - from > NEAR * this.#rate) this.#under = true; else this.#seek(place);
  }

  /** The nearest state that was kept before a place, or null for the start. */
  #nearest(place) {
    const near = this.#kept.findLast((k) => k.frame <= place) ?? null, start = this.#start;
    return start?.state && start.frame <= place && start.frame >= (near?.frame ?? 0) ? start : near;
  }

  /** To a place behind it, or as near before it as a state was kept. */
  #back(place) {
    const near = this.#nearest(place);
    if (near) this.#run.restoreState(near.state); else this.#run.skipTo(0);
  }

  #seek(place) {
    const run = this.#run;
    if (place < 0) { if (run.position !== 0) run.skipTo(0); return; }
    if (place < run.position || (this.#start?.state && place >= this.#start.frame && run.position < this.#start.frame)) this.#back(place);
    run.advance(place - run.position);
  }

  get prepared() { return this.#run?.prepared ?? this.#prepared; }

  /** Takes over what may change while it sounds; false when anything else differs. */
  changeValues(prepared) {
    if (prepared.module !== this.prepared.module || !sameButValues(prepared, this.prepared)) return false;
    if (!this.#run) { this.#prepared = { ...prepared, plan: this.#prepared.plan, plans: this.#prepared.plans }; return true; }
    if (!this.#run.takeValues(prepared)) return false;
    this.#coming = null;
    return true;
  }

  /** Other settings or another module: values glide in, anything else is caught up with and taken over at a frame that is still to come. */
  change(prepared) {
    if (this.changeValues(prepared)) return;
    const at = this.#at + Math.round(this.#rate / 10);
    this.#coming = { run: new TrackerRun(prepared), at, place: Math.max(0, this.placeAt(at)) };
  }

  #catchUp() {
    const c = this.#coming;
    if (this.#at > c.at) { c.at = this.#at + Math.round(this.#rate / 5); c.place = Math.max(0, this.placeAt(c.at)); if (c.run.position > c.place) c.run.skipTo(0); }
    if (c.run.position < c.place) c.run.advance(Math.min(CATCH_UP, c.place - c.run.position));
  }

  /** The next piece: { at, sounds } with a Float32Array per output, interleaved. The arrays are the caller's. */
  fill(sounds) {
    const begin = this.#at;
    if (this.#under) {
      for (const sound of sounds) sound.fill(0);
      this.#at += PIECE;
      return begin;
    }
    if (this.#open) {
      const open = plansOf(this.prepared).filter((plan) => plan.open);
      this.#ahead(this.#run.position);
      if (open.some((plan) => !plan.open)) this.planGrew();
    }
    if (this.#coming) this.#catchUp();
    for (let done = 0; done < PIECE;) {
      const c = this.#coming;
      if (c && c.run.position === c.place && this.#at === c.at) {
        this.#run = c.run;
        this.#start = null;
        this.#kept = [];
        this.#coming = null;
      }
      const pass = this.#passOf(this.#at), end = this.#passStart(pass + 1), place = this.#loop.from - this.#lead + this.#at - this.#passStart(pass);
      if (this.#run.position !== place) this.#seek(place);
      if (!this.#start && place >= 0 && this.#at === this.#passStart(pass)) this.#start = { frame: place, state: this.#run.saveState() };
      let most = Math.min(PIECE - done, end - this.#at);
      if (this.#coming && this.#at < this.#coming.at) most = Math.min(most, this.#coming.at - this.#at);
      if (place < 0) {
        most = Math.min(most, -place);
        sounds.forEach((sound) => sound.fill(0, done * 2, (done + most) * 2));
        done += most;
        this.#at += most;
        continue;
      }
      this.#view.fill(null);
      this.#outputs.forEach((o, i) => { this.#view[o] = this.#piece[i].subarray(0, most * 2); });
      this.#run.render(this.#view, most);
      this.#outputs.forEach((_, i) => sounds[i].set(this.#piece[i].subarray(0, most * 2), done * 2));
      done += most;
      this.#at += most;
    }
    // channels mono: both sides are the middle, as the build folds a take
    if (this.#run.prepared.settings.mono) for (const sound of sounds) for (let i = 0; i < 2 * PIECE; i += 2) { sound[i] = (sound[i] + sound[i + 1]) * 0.5; sound[i + 1] = sound[i]; }
    return begin;
  }
}

const VALUES = new Set(['controls', 'gain', 'gainText', 'problems', 'warnings']);
/** Whether two versions of a block differ only in what may change while it sounds. */
export function sameButValues(a, b) {
  const same = (settings) => ({ ...settings, options: { ...settings.options, mutedChannels: [], soloChannels: [] } });
  const plain = (_, v) => (typeof v === 'bigint' ? `${v}n` : v instanceof Map ? [...v] : v instanceof SongClock ? v.identity : v);
  const rest = (p) => JSON.stringify([p.places, Object.entries(same(p.settings)).filter(([name]) => !VALUES.has(name))], plain);
  return rest(a) === rest(b);
}
