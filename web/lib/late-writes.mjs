// The one write that a knob still owes when a take ends while it moves: a wheel that rests 400 ms later, a mouse that is let go. That movement belongs to the take, so its write is dropped.
// Nothing else is: the first new movement of the knob takes the note away, and a write with another value is somebody's own. Pure; the Studio has the same in LateWrites.cs.
export class LateWrites {
  #owed = new Map();
  /** A take ended; moving: [[knob, the last value it showed]] of the knobs that still moved. */
  ended(moving) { this.#owed = new Map(moving); }
  /** A knob moves again: what it writes from now on is written. */
  moved(knob) { this.#owed.delete(knob); }
  /** Whether a write is the one that was owed; it is asked once. */
  drops(knob, value) { const last = this.#owed.get(knob); return this.#owed.delete(knob) && last === value; }
  clear() { this.#owed.clear(); }
}
