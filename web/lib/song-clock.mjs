// The clock of a song in the browser: where a bar and a beat fall in frames, and which tempo holds there. The twin of src/Ample.Language/SongClock.cs; the shared
// cases are spec-tests/song-clock/cases.json. A song without later tempos and meters is constant: every value is then the formula of before (the samples of a bar
// rounded down, times the bars). A song with them asks TempoMeterMap, where every place is a fraction that is rounded down once.
import { TempoMeterMap, meterEntry, tempoEntry } from './tracker/foundations/tempo-meter-map.mjs';
import { quartersBefore, readSongTimeline } from './song-timeline.mjs';

/** The samples of a bar of a constant song, rounded down (the rule since the first version). */
export const samplesPerBar = (rate, tempoMilli, top, bottom) => Math.floor((4 * top * 60 * rate * 1000) / (bottom * tempoMilli));

/** micros * frames / over rounded down, with whole numbers: the product can pass 2^53. */
function mulDiv(a, b, over, up = 0) {
  const product = a * b + up;
  return Number.isSafeInteger(product) ? Math.floor(product / over) : Number((BigInt(a) * BigInt(b) + BigInt(up)) / BigInt(over));
}

export class SongClock {
  constructor(project, rate, map, stretches, first, zero) {
    this.project = project;
    this.rate = rate;
    this.map = map;
    this.stretches = stretches;
    this.first = first;   // the bar of the song that bar 1 of this clock is, less one
    this.zero = zero;     // the frame of the song that frame 0 of this clock is
    this.barLength = samplesPerBar(rate, Math.floor(project.tempo * 1000 + 0.5), project.meterNumerator, project.meterDenominator);
    this.barMicros = Math.floor((4_000_000 * project.meterNumerator) / project.meterDenominator);
    this.identity = map ? map.identity + (first === 0 ? '' : `;from${first + 1}`) : '';
  }

  /** The clock of a song: project as the server sends it (tempo, meterNumerator, meterDenominator, timeline: the entries) or as readSongTimeline gives it. */
  static of(song, rate) {
    const given = song ?? {};
    const project = {
      tempo: given.tempo ?? 92, meterNumerator: given.meterNumerator ?? 4, meterDenominator: given.meterDenominator ?? 4,
    };
    project.beatsPerBar = (4 * project.meterNumerator) / project.meterDenominator;
    project.timeline = given.timeline ?? [];
    if (!project.timeline.length) return new SongClock(project, rate, null, [], 0, 0);
    const tempos = project.timeline.filter((e) => e.kind === 'tempo'), meters = project.timeline.filter((e) => e.kind === 'meter');
    // later entries that all say what already holds change nothing, as in SongClock.cs
    const first = Math.floor(project.tempo * 10000 + 0.5);
    const changes = tempos.some((e) => e.tempo !== first) || meters.some((e) => e.top !== project.meterNumerator || e.bottom !== project.meterDenominator);
    if (!changes) return new SongClock(project, rate, null, [], 0, 0);
    const map = TempoMeterMap.create(
      [tempoEntry(1, { numerator: 1, denominator: 1 }, first), ...tempos.map((e) => tempoEntry(e.bar, e.beat, e.tempo, e.over))],
      [meterEntry(1, project.meterNumerator, project.meterDenominator), ...meters.map((e) => meterEntry(e.bar, e.top, e.bottom))], rate);
    return map.isConstant ? new SongClock(project, rate, null, [], 0, 0) : new SongClock(project, rate, map, stretchesOf(project, map, tempos, meters), 0, 0);
  }

  /** The clock of a song text (the Lite, tests). */
  static ofText(text, rate) {
    const read = readSongTimeline(text);
    return SongClock.of(read ? { ...read.project, timeline: read.entries } : null, rate);
  }

  get isConstant() { return this.map === null; }

  /** The clock as it runs from a bar on: bar 1 of the result is that bar and frame 0 its first frame. */
  from(bar) {
    if (!this.map || bar === 1) return this;
    return new SongClock(this.project, this.rate, this.map, this.stretches, this.first + bar - 1, this.map.barStart(this.first + bar));
  }

  barStart(bar) {
    if (!this.map) return (bar - 1) * this.barLength;
    return this.first + bar >= 1 ? this.map.barStart(this.first + bar) - this.zero : (this.first + bar - 1) * this.map.barStart(2) - this.zero;
  }

  barFrames(bar) { return this.map ? this.barStart(bar + 1) - this.barStart(bar) : this.barLength; }

  /** The frames of so many bars from a bar on. */
  frames(bar, bars) { return this.map ? this.barStart(bar + bars) - this.barStart(bar) : bars * this.barLength; }

  beatsInBar(bar) { return this.map ? this.map.beatsInBar(Math.max(1, this.first + bar)) : this.project.beatsPerBar; }

  /** The meter of a bar: [top, bottom]. */
  meterAt(bar) {
    let found = [this.project.meterNumerator, this.project.meterDenominator];
    if (this.map) for (const e of this.project.timeline) if (e.kind === 'meter' && e.bar <= this.first + bar) found = [e.top, e.bottom];
    return found;
  }

  /** The frame of a place: millionths of a quarter note from the start of a bar; past the bar it goes on in the next. */
  frameOf(bar, microbeats) {
    return this.map ? this.map.frameOf(this.first + bar, microbeats) - this.zero : this.barStart(bar) + mulDiv(microbeats, this.barLength, this.barMicros);
  }

  /** The place of a frame, { bar, microbeats }: the earliest one that frameOf puts at this frame or later. */
  placeOf(frame) {
    if (this.map) {
      const place = this.map.place(frame + this.zero);
      return place.bar <= this.first ? { bar: 1, microbeats: 0 } : { bar: place.bar - this.first, microbeats: place.microbeats };
    }
    if (frame <= 0) return { bar: 1, microbeats: 0 };
    const bars = Math.floor(frame / this.barLength), rest = frame - bars * this.barLength;
    const micro = mulDiv(rest, this.barMicros, this.barLength, this.barLength - 1);
    return micro >= this.barMicros ? { bar: bars + 2, microbeats: 0 } : { bar: bars + 1, microbeats: micro };
  }

  /** The bar that a frame lies in. */
  barAt(frame) {
    if (frame <= 0) return 1;
    if (!this.map) return Math.floor(frame / this.barLength) + 1;
    let { bar } = this.placeOf(Math.floor(frame));
    while (bar > 1 && this.barStart(bar) > frame) bar--;
    while (this.barStart(bar + 1) <= frame) bar++;
    return bar;
  }

  /** The bar and how far into it a frame lies: 1 at the start, 2.5 halfway bar 2. */
  barsAt(frame) {
    if (!this.map) return 1 + frame / this.barLength;
    const bar = this.barAt(Math.max(0, frame)), start = this.barStart(bar);
    return bar + (frame - start) / Math.max(1, this.barStart(bar + 1) - start);
  }

  /** The frame of a place given in bars with a fraction (barsAt the other way round), not rounded. */
  frameAt(bars) {
    if (!this.map) return (bars - 1) * this.barLength;
    const bar = Math.floor(bars), start = this.barStart(bar);
    return start + (bars - bar) * (this.barStart(bar + 1) - start);
  }

  secondsAt(bars) { return this.frameAt(bars) / this.rate; }

  barsAtSeconds(seconds) { return this.barsAt(seconds * this.rate); }

  tempoAt(frame) { return this.map ? this.map.tempoAt(Math.max(0, frame + this.zero)) : this.project.tempo; }

  framesPerQuarterAt(frame) { return this.map ? (this.rate * 60) / this.tempoAt(frame) : this.barLength / this.project.beatsPerBar; }

  /** The quarter notes that have passed at a frame, counted from frame 0. */
  quartersAt(frame) {
    if (!this.map) return frame / this.framesPerQuarterAt(0);
    return this.#quarters(frame + this.zero) - (this.zero === 0 ? 0 : this.#quarters(this.zero));
  }

  #quarters(frame) {
    let low = 0, high = this.stretches.length - 1;
    while (low < high) {
      const middle = (low + high + 1) >> 1;
      if (this.stretches[middle].frame <= frame) low = middle;
      else high = middle - 1;
    }
    const s = this.stretches[low], t = frame - s.frame;
    return s.quarter + t * (s.perFrame + s.growth * t);
  }
}

// the pieces of the map in doubles: a tempo b (ten thousandths) plays b / (600,000 * rate) quarter notes a frame, and a ramp goes there in a straight line of time
function stretchesOf(project, map, tempos, meters) {
  const unit = 1 / (600_000 * map.rate);
  let from = Math.floor(project.tempo * 10000 + 0.5);
  const made = [{ frame: 0, quarter: 0, perFrame: from * unit, growth: 0 }];
  for (const e of tempos) {
    const beat = e.beat.numerator / e.beat.denominator;
    let at = map.frame(e.bar, e.beat), quarter = quartersBefore(e.bar, project, meters) + beat - 1;
    if (e.over > 0) {
      const end = map.frame(e.bar + e.over, e.beat), length = Math.max(1, end - at);
      made.push({ frame: at, quarter, perFrame: from * unit, growth: ((e.tempo - from) * unit) / (2 * length) });
      at = end;
      quarter = quartersBefore(e.bar + e.over, project, meters) + beat - 1;
    }
    made.push({ frame: at, quarter, perFrame: e.tempo * unit, growth: 0 });
    from = e.tempo;
  }
  return made;
}
