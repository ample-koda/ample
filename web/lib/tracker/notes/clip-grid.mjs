// The twin of src/Ample.Tracker/Notes/ClipGrid.cs: the same names, the same order of work, the same bits.
import { bigAdd, bigFloor, bigMul, bigOf } from '../foundations/big.mjs';
import { TempoMode } from '../model/profile.mjs';

// The bars of the song that takes the notes: one tempo, whole ticks in a beat.
export class ClipGrid {
  // The ticks of a bar.
  barTicks = 0;
  ppq = 0;
  tempo = 0;
  rate = 0;

  constructor(ppq, beatsPerBar, tempo, rate) {
    this.ppq = ppq;
    this.tempo = tempo;
    this.rate = rate;
    this.barTicks = ppq * beatsPerBar;
  }

  // The nearest tick of a frame, from the start of the song.
  tickOf(frame) { return this.near(frame, this.ppq); }

  // The nearest millionth of a beat of a frame.
  microOf(frame) { return this.near(frame, 1_000_000); }

  // The nearest millionth of a beat of a tick.
  microOfTick(tick) { return Math.trunc((tick * 2_000_000 + this.ppq) / (this.ppq * 2)); }

  // frame x parts x tempo / (60 seconds x 10,000 x rate), to the nearest whole number.
  near(frame, parts) { return bigFloor(bigAdd(bigMul(bigMul(bigOf(frame), bigOf(2 * parts)), bigOf(this.tempo)),
    bigOf(600_000 * this.rate)), bigOf(1_200_000 * this.rate)); }

  // The beats per minute of a row, in ten-thousandths. In the classic mode a tick is 2.5 seconds over the tempo, in the alternative mode
  // one second over it, and in the modern mode the tempo is what it says.
  static tempoOf(mode, written, speed, rowsPerBeat, factor) {
    let above = mode === TempoMode.Modern ? 1 : mode === TempoMode.Alternative ? 60 : 24;
    let below = mode === TempoMode.Modern ? 1 : Math.max(1, speed) * Math.max(1, rowsPerBeat);
    let down = below * factor.denominator;
    return Math.min(2147483647, Math.max(1, bigFloor(bigAdd(bigMul(bigMul(bigOf(above * 2), bigOf(written)), bigOf(factor.numerator)),
      bigOf(down)), bigOf(down * 2))));
  }
}
