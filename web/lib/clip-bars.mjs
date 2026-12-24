// How long the bars of a clip are: the twin of src/Ample.Language/ClipBars.cs. A clip counts its bars from the bar it is placed at, and in a song with later meters
// (meter 7/8 at 9) they are not all of one length. Lengths and places are whole millionths of a quarter note. The shared cases are spec-tests/song-clock/places.json.
const BEAT = 1_000_000;
const micros = (beats) => Math.max(1, Math.trunc(beats * BEAT));

export class ClipBars {
  // stretches: [{ bar, start, length }], the first one at bar 1
  constructor(stretches) { this.stretches = stretches; }

  /** Bars that all have one length. */
  static ofBeats(beatsPerBar) { return new ClipBars([{ bar: 1, start: 0, length: micros(beatsPerBar) }]); }

  /** The bars from a bar of the song on (project as the server sends it: beatsPerBar and timeline). */
  static of(project, origin = 1) {
    const beats = project?.beatsPerBar ?? 4, meters = (project?.timeline ?? []).filter((e) => e.kind === 'meter').sort((a, b) => a.bar - b.bar);
    const list = [{ bar: 1, start: 0, length: micros(beats) }];
    for (const e of meters) {
      const length = micros((4 * e.top) / e.bottom), before = list[list.length - 1], bar = e.bar - origin + 1;
      if (e.bar <= origin) list[0] = { bar: 1, start: 0, length };
      else if (length !== before.length) list.push({ bar, start: before.start + (bar - before.bar) * before.length, length });
    }
    return new ClipBars(list);
  }

  /** Whether all bars have one length. */
  get even() { return this.stretches.length === 1; }

  #at(bar) {
    let found = this.stretches[0];
    for (const s of this.stretches) if (s.bar <= bar) found = s;
    return found;
  }

  length(bar) { return this.#at(bar).length; }

  beats(bar) { return this.length(bar) / BEAT; }

  /** Where a bar starts, counted from the start of the clip. */
  start(bar) { const s = this.#at(bar); return s.start + (bar - s.bar) * s.length; }

  /** The bar of a time in the clip and the place in it. */
  place(at) {
    let found = this.stretches[0];
    for (const s of this.stretches) if (s.start <= at) found = s;
    const bars = Math.trunc((at - found.start) / found.length);
    return { bar: found.bar + bars, into: at - found.start - bars * found.length };
  }

  /** How many whole bars a length from the start of the clip needs, at least 1. */
  count(length) {
    if (length <= 0) return 1;
    const { bar, into } = this.place(length);
    return into === 0 ? Math.max(1, bar - 1) : bar;
  }
}
