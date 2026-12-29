// The knobs while nothing is recorded: what was turned in the last two minutes, so Capture can keep it with the notes. It only listens: every value is written into the song as always. The twin of
// src/Ample.Serendipity/KnobTape.Played.cs. Pure: the page says when it was, which song and what the song has now.
// @ample:virtual-keyboard
const PLAYED_MS = 120_000, MOST = 20_000;
const keyOf = ({ block, name }) => `${block}.${name}`;

export class PlayedKnobs {
  #turns = [];           // { song, movement, block, name, ms, value, from }
  #going = new Map();    // the movements that go on: knob -> { movement, value }
  #wrote = new Map();    // what a movement wrote when it was let go
  #movements = 0;

  /** A knob ({ block, name }) of a song shows a value; stood(): what the song has now, or null for a curve. */
  moved(song, knob, value, ms, stood) {
    if (!Number.isFinite(value)) return;
    this.#trim(ms);
    const key = keyOf(knob), now = this.#going.get(key), movement = now?.movement ?? ++this.#movements;
    this.#turns.push({ song, movement, block: knob.block, name: knob.name, ms, value, from: now ? now.value : stood() });
    this.#going.set(key, { movement, value });
  }
  /** A knob writes its value. One that is written at once, without a turn that was heard first (a double click on a fader), is one point. */
  letGo(song, knob, value, ms, stood) {
    const key = keyOf(knob);
    if (!this.#going.has(key) && stood() !== value) this.moved(song, knob, value, ms, stood);
    const now = this.#going.get(key);
    if (now) this.#wrote.set(now.movement, value);
    this.#going.delete(key);
  }
  /** The movement that goes on was taken back: it was not played. */
  takenBack(knob) {
    const now = this.#going.get(keyOf(knob));
    this.#going.delete(keyOf(knob));
    if (now) this.#turns = this.#turns.filter((t) => t.movement !== now.movement);
  }
  /**
   * What was turned in a song: [{ block, name, ms, value, from }], in the order it came; from: what the knob showed before that turn, or null. stood(knob): what the song has now. A turn that was
   * undone, or whose value was replaced by something else than a knob, does not count.
   */
  played(song, ms, stood) {
    const all = this.#turns.filter((t) => t.song === song && ms - t.ms <= PLAYED_MS), knobs = new Map(), undone = new Set();
    for (const turn of all) {
      const movements = knobs.get(keyOf(turn)) ?? new Map();
      if (!movements.has(turn.movement)) movements.set(turn.movement, turn);
      knobs.set(keyOf(turn), movements);
    }
    for (const movements of knobs.values()) {
      // back from the value of the song: a movement counts when it left what stood there next. A parameter that follows a curve has no value, and its turns count
      const firsts = [...movements.values()];
      let stands = stood(firsts[0]);
      for (const first of firsts.reverse()) {
        const wrote = this.#wrote.get(first.movement);
        if (stands !== null && wrote !== undefined && Math.abs(wrote - stands) > 1e-6) undone.add(first.movement); else stands = first.from;
      }
    }
    return all.filter((t) => !undone.has(t.movement)).map(({ block, name, ms: at, value, from }) => ({ block, name, ms: at, value, from }));
  }
  #trim(ms) {
    let gone = 0;
    while (gone < this.#turns.length && ms - this.#turns[gone].ms > PLAYED_MS) gone++;
    if (this.#turns.length - gone >= MOST) gone += MOST / 10;
    if (gone) this.#turns.splice(0, gone);
    if (!this.#turns.length) this.#wrote.clear();
  }
}
