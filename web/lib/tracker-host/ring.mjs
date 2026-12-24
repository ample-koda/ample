// The queue between the worker that makes the sound of a tracker and the audio thread that plays it. Pure, so that a test can pull it without an AudioContext.
// A piece is { at, place, version, turn, sounds: [Float32Array per output, interleaved stereo], levels, pause, last }: at is the frame of the context where it belongs, or -1 for
// a piece that plays as soon as it is its turn. pull makes no garbage.
const MOST = 256;

export class PieceRing {
  #queue = new Array(MOST).fill(null); #used = new Array(MOST).fill(null); #ends = new Int32Array(MOST);
  // head, count, frame inside the first piece, pieces in used, pieces to let go after a fade
  #n = new Int32Array(5);
  #idle = true;

  constructor(outputs) {
    this.outputs = outputs;
    /** The pieces that were not there in time. */
    this.short = 0;
    /** The last piece that was begun: what a person hears now. */
    this.heard = null;
    this.ended = false;
  }

  get waiting() { return this.#n[1]; }
  get idle() { return this.#idle; }

  push(piece) {
    const n = this.#n;
    if (n[1] === MOST) { this.#give(piece); return; }
    const slot = (n[0] + n[1]) % MOST;
    this.#queue[slot] = piece;
    this.#ends[slot] = piece.sounds[0].length / 2;
    n[1]++;
    this.#idle = false;
  }

  /** What is waiting fades out over the next pull and goes; pieces that are pushed after it play. */
  flush() { this.#n[4] = this.#n[1]; if (this.#n[1] === 0) this.#idle = true; }

  /** What belongs at or after a frame of the context goes: another loop begins there. */
  cut(at) {
    const n = this.#n;
    for (let i = n[1] - 1; i >= 0; i--) {
      const slot = (n[0] + i) % MOST, piece = this.#queue[slot];
      if (piece.at < 0) continue;
      if (piece.at < at) { this.#ends[slot] = Math.min(this.#ends[slot], at - piece.at); break; }
      this.#give(piece);
      this.#queue[slot] = null;
      n[1]--;
    }
  }

  /** The pieces that were played, for the worker to fill again; the list is emptied. */
  takeUsed() {
    const n = this.#n, out = [];
    for (let i = 0; i < n[3]; i++) { out.push(this.#used[i]); this.#used[i] = null; }
    n[3] = 0;
    return out;
  }

  /** Fills a list with the sounds of the pieces that were played last and forgets those; there must be as many. */
  takeSounds(into) {
    const n = this.#n;
    for (let i = 0; i < into.length; i++) { n[3]--; into[i] = this.#used[n[3]].sounds; this.#used[n[3]] = null; }
  }

  get usedCount() { return this.#n[3]; }

  /** channels: per output [left, right], each a Float32Array of the same length; now: the frame of the context of the first one. */
  pull(channels, now) {
    const n = this.#n, frames = channels[0][0].length, fading = n[4] > 0;
    for (let o = 0; o < channels.length; o++) { channels[o][0].fill(0); channels[o][1].fill(0); }
    let done = 0;
    while (done < frames && n[1] > 0) {
      const slot = n[0], piece = this.#queue[slot], end = this.#ends[slot];
      if (piece.at >= 0) {
        if (piece.at + end <= now + done) { if (n[2] === 0) this.short++; this.#next(); continue; }
        if (piece.at > now + done) { done = Math.min(frames, piece.at - now); continue; }
        n[2] = now + done - piece.at;
      }
      if (this.heard !== piece) this.heard = piece;
      const from = n[2], most = Math.min(frames - done, end - from);
      for (let o = 0; o < channels.length && o < piece.sounds.length; o++) {
        const sound = piece.sounds[o], left = channels[o][0], right = channels[o][1];
        for (let i = 0; i < most; i++) { left[done + i] = sound[2 * (from + i)]; right[done + i] = sound[2 * (from + i) + 1]; }
      }
      done += most;
      n[2] = from + most;
      if (n[2] >= end) this.#next();
    }
    if (done < frames && !this.#idle && !fading) { this.short++; this.#idle = true; }
    if (!fading) return;
    for (let o = 0; o < channels.length; o++) {
      const left = channels[o][0], right = channels[o][1];
      for (let i = 0; i < frames; i++) { left[i] = left[i] * (frames - i) / frames; right[i] = right[i] * (frames - i) / frames; }
    }
    while (n[4] > 0 && n[1] > 0) this.#next();
    n[4] = 0;
    if (n[1] === 0) this.#idle = true;
  }

  /** How far into the piece that is heard the sound is. */
  get into() { return this.#n[2]; }

  #next() {
    const n = this.#n, piece = this.#queue[n[0]];
    this.#queue[n[0]] = null;
    n[0] = (n[0] + 1) % MOST;
    n[1]--;
    n[2] = 0;
    if (n[4] > 0) n[4]--;
    if (piece.last || piece.pause) this.#idle = true;
    if (piece.last) this.ended = true;
    this.#give(piece);
  }

  #give(piece) { if (this.#n[3] < MOST) this.#used[this.#n[3]++] = piece; }
}
