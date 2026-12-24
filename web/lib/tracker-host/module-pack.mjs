// A module on its way to another thread: the sound of a sample goes over once. Every sample data that was sent before is a number in its place, and the other side puts its
// own copy back, so an edit of a cell never copies the samples again. A sound that no module used for a while is forgotten on both sides at the same time.

/** After so many modules without a sound, both sides let it go. */
const KEEP = 8;

/** The sending side of one port. */
export class ModulePacker {
  #known = new Map(); #next = 1; #turn = 0; #last = null;

  /** { module, data, gone }: the module with numbers for its sound, the sound that the other side does not have yet, and what it may forget; or
   *  { same: true } for the module that was sent last, which is then the same object there too. */
  pack(module) {
    if (module === this.#last) return { same: true };
    this.#last = module;
    const data = [], turn = ++this.#turn;
    const samples = module.samples.map((sample) => {
      const sound = sample.data;
      if (!sound || sound.length === 0) return sample;
      let kept = this.#known.get(sound);
      if (!kept) {
        kept = { id: this.#next++, turn };
        this.#known.set(sound, kept);
        data.push([kept.id, sound]);
      }
      kept.turn = turn;
      return { ...sample, data: kept.id };
    });
    const gone = [];
    for (const [sound, kept] of this.#known) {
      if (turn - kept.turn < KEEP) continue;
      this.#known.delete(sound);
      gone.push(kept.id);
    }
    // the bytes of the file it came from are only needed to save it again, and that is not done over there
    return { module: { ...module, samples, original: new Uint8Array(0), extras: [] }, data, gone };
  }
}

/** The receiving side of one port. */
export class ModuleUnpacker {
  #sounds = new Map(); #last = null;

  unpack({ same = false, module, data, gone }) {
    if (same) return this.#last;
    for (const [id, sound] of data) this.#sounds.set(id, sound);
    for (const id of gone) this.#sounds.delete(id);
    this.#last = { ...module, samples: module.samples.map((s) => (typeof s.data === 'number' ? { ...s, data: this.#sounds.get(s.data) } : s)) };
    return this.#last;
  }
}
