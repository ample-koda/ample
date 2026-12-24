// Places of a song in seconds, quarter notes and bars for the views and the players around the sound: rulers, tips, a cursor, a loop. With one tempo and one meter these are
// the plain formulas they always were; a song with later ones (tempo 140 at 17, meter 7/8 at 9) is asked through its clock. Bars count from 1; 2.5 is halfway bar 2.
// The twin of src/Ample.Language/SongPlaces.cs; the shared cases are spec-tests/song-clock/places.json.
import { ClipBars } from './clip-bars.mjs';
import { SongClock } from './song-clock.mjs';

const RATE = 48000, BEAT = 1_000_000;

export class SongPlaces {
  /** project: { tempo, beatsPerBar, meterNumerator, meterDenominator, timeline }, as the server sends it or readSongTimeline gives it. */
  constructor(project) {
    this.project = project ?? {};
    /** Whether the tempo or the meter changes in the song. */
    this.changes = Boolean(this.project.timeline?.length);
    this.beatsPerBar = Number(this.project.beatsPerBar) > 0 ? Number(this.project.beatsPerBar) : 4;
    this.tempo = Number(this.project.tempo) > 0 ? Number(this.project.tempo) : 120;
    this.barSeconds = (this.beatsPerBar * 60) / this.tempo;   // of a song with one tempo, and of bar 1
    if (!this.changes) return;
    this.clock = SongClock.of(this.project, RATE);
    this.bars = ClipBars.of(this.project, 1);
  }

  /** The seconds from the start of the song to a place. */
  secondsAt(bars) { return this.changes && bars >= 1 ? this.clock.frameAt(bars) / RATE : (bars - 1) * this.barSeconds; }

  /** The place at a number of seconds from the start of the song. */
  barsAt(seconds) { return this.changes && seconds >= 0 ? this.clock.barsAt(seconds * RATE) : 1 + seconds / this.barSeconds; }

  /** The quarter notes from the start of the song to a place. */
  quartersAt(bars) {
    if (!this.changes || bars < 1) return (bars - 1) * this.beatsPerBar;
    const bar = Math.floor(bars);
    return this.bars.start(bar) / BEAT + (bars - bar) * this.bars.beats(bar);
  }

  /** The place at a number of quarter notes from the start of the song. */
  barsOfQuarters(quarters) {
    if (!this.changes || quarters < 0) return 1 + quarters / this.beatsPerBar;
    const { bar, into } = this.bars.place(Math.round(quarters * BEAT));
    return bar + into / BEAT / this.bars.beats(bar);
  }

  /** The quarter notes of a bar. */
  beatsIn(bar) { return this.changes ? this.bars.beats(Math.max(1, Math.floor(bar))) : this.beatsPerBar; }

  /** The tempo at a place. */
  tempoAt(bars) { return this.changes && bars >= 1 ? this.clock.tempoAt(Math.floor(this.clock.frameAt(bars))) : this.tempo; }

  /** The meter of a bar: [top, bottom]. */
  meterAt(bar) {
    return this.changes ? this.clock.meterAt(Math.max(1, Math.floor(bar))) : [this.project.meterNumerator ?? 4, this.project.meterDenominator ?? 4];
  }

  /** The seconds of a number of bars from a bar on. */
  lengthOf(bar, bars) { return this.secondsAt(bar + bars) - this.secondsAt(bar); }

  /** The places of a block that starts at a bar of the song, counted from its own bar 1: what a window of one block shows and what its own take plays. */
  from(origin) { return this.changes && origin > 1 ? new BlockPlaces(this, origin) : this; }
}

class BlockPlaces extends SongPlaces {
  constructor(song, origin) {
    super(null);
    const [top, bottom] = song.meterAt(origin);
    this.song = song;
    this.shift = origin - 1;
    this.project = { ...song.project, tempo: song.tempoAt(origin), beatsPerBar: song.beatsIn(origin), meterNumerator: top, meterDenominator: bottom };
    this.changes = true;
    this.beatsPerBar = song.beatsIn(origin);
    this.tempo = song.tempoAt(origin);
    this.barSeconds = song.lengthOf(origin, 1);
    this.bars = ClipBars.of(song.project, origin);
    this.zero = song.secondsAt(origin);
    this.quarters = song.quartersAt(origin);
  }

  secondsAt(bars) { return bars >= 1 ? this.song.secondsAt(bars + this.shift) - this.zero : (bars - 1) * this.barSeconds; }

  barsAt(seconds) { return seconds >= 0 ? this.song.barsAt(this.zero + seconds) - this.shift : 1 + seconds / this.barSeconds; }

  quartersAt(bars) { return bars >= 1 ? this.song.quartersAt(bars + this.shift) - this.quarters : (bars - 1) * this.beatsPerBar; }

  barsOfQuarters(quarters) { return quarters >= 0 ? this.song.barsOfQuarters(this.quarters + quarters) - this.shift : 1 + quarters / this.beatsPerBar; }

  beatsIn(bar) { return this.song.beatsIn(Math.max(1, bar) + this.shift); }

  tempoAt(bars) { return this.song.tempoAt(Math.max(1, bars) + this.shift); }

  meterAt(bar) { return this.song.meterAt(Math.max(1, bar) + this.shift); }

  from(origin) { return this.song.from(origin + this.shift); }
}
