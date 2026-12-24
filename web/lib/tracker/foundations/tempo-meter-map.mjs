// The twin of src/Ample.Tracker/Foundations/Contract/TempoMeterMap.cs,
// src/Ample.Tracker/Foundations/TempoMeterMap.cs: the same names, the same order of work, the same bits.
import { bigAdd, bigCompare, bigExact, bigFloor, bigGcd, bigMul, bigOf, bigRatio, bigSub } from './big.mjs';

// A tempo from a place on. Bar and Beat count from 1 and a beat is a quarter note. RampBars above 0: the tempo moves there in a straight
// line over time, over so many bars, from the tempo that held before.
export function tempoEntry(bar, beat, tempoTenThousandths, rampBars = 0) {
  return { bar, beat, tempoTenThousandths, rampBars };
}

// A meter from the start of a bar on.
export function meterEntry(bar, numerator, denominator) {
  return { bar, numerator, denominator };
}

// A place: a bar from 1, and millionths of a quarter note from its start.
export function barPlace(bar, microbeats) {
  return { bar, microbeats };
}

// Bars of one meter: the first bar, its beat from the start of the song as a fraction, and the beats of a bar as a fraction.
export function meterSpan(bar, startNum, startDen, beatsNum, beatsDen) {
  return { bar, startNum, startDen, beatsNum, beatsDen };
}

// A stretch of one tempo or one ramp: its first beat and frame as fractions, both tempos, and the frames of a ramp as a fraction.
export function tempoPiece(beatNum, beatDen, frameNum, frameDen, from, to, rampNum, rampDen) {
  return { beatNum, beatDen, frameNum, frameDen, from, to, rampNum, rampDen };
}

// Tempo and meter changes of a song, with exact frames: every place is a fraction that is rounded down once. Immutable.
export class TempoMeterMap {
  static mostBars = 1 << 24;
  spans = [];
  pieces = [];
  starts = [];
  rate = 0;
  identity = null;

  constructor(rate, identity) {
    this.rate = rate;
    this.identity = identity;
  }

  get isConstant() { return this.pieces.length === 1 && this.spans.length === 1; }

  static create(tempos, meters, rate) {
    if (rate < 1000 || rate > 768000) throw new RangeError('The rate must be 1000 to 768000 frames per second.');
    if (tempos.length === 0 || meters.length === 0) throw new RangeError('A map needs a tempo and a meter at bar 1.');
    let identity = `${rate}`;
    for (const m of meters) identity += `;m${m.bar}=${m.numerator}/${m.denominator}`;
    for (const t of tempos) {
      identity += `;t${t.bar}:${t.beat.numerator}/${t.beat.denominator}=${t.tempoTenThousandths}~${t.rampBars}`;
    }

    let map = new TempoMeterMap(rate, identity);
    map.readMeters(meters);
    map.readTempos(tempos);
    let known = Math.min(65536, Math.max(tempos[tempos.length - 1].bar + tempos[tempos.length - 1].rampBars,
      meters[meters.length - 1].bar) + 1);
    for (let bar = 1; bar <= known; bar++) map.starts.push(map.frameAt(bar, bigOf(0), bigOf(1)));
    return map;
  }

  readMeters(meters) {
    for (let i = 0; i < meters.length; i++) {
      let m = meters[i];
      if (m.numerator < 1 || m.numerator > 64) throw new RangeError(`The meter at bar ${m.bar} has ${m.numerator} beats: 1 to 64.`);
      if (m.denominator < 1 || m.denominator > 64 || (m.denominator & (m.denominator - 1)) !== 0) {
        throw new RangeError(`The meter at bar ${m.bar} has notes of 1/${m.denominator}: 1, 2, 4, 8, 16, 32 or 64.`);
      }

      if (i === 0) {
        if (m.bar !== 1) throw new RangeError('The first meter must be at bar 1.');
        this.spans.push(meterSpan(1, bigOf(0), bigOf(1), 4 * m.numerator, m.denominator));
        continue;
      }

      let before = this.spans[this.spans.length - 1];
      if (m.bar <= before.bar || m.bar > TempoMeterMap.mostBars) throw new RangeError(`The meter at bar ${m.bar} does not come after bar ${before.bar}.`);
      let num = bigOf((m.bar - before.bar) * before.beatsNum), den = bigOf(before.beatsDen);
      this.spans.push(meterSpan(m.bar, TempoMeterMap.sum(before.startNum, before.startDen, num, den), bigMul(before.startDen, den),
        4 * m.numerator, m.denominator));
    }
  }

  readTempos(tempos) {
    for (let i = 0; i < tempos.length; i++) {
      let t = tempos[i];
      if (t.tempoTenThousandths < 1000 || t.tempoTenThousandths > 100_000_000) {
        throw new RangeError(`The tempo at bar ${t.bar} is not between 0.1 and 10000.`);
      }

      if (t.bar < 1 || t.bar > TempoMeterMap.mostBars || t.rampBars < 0
        || t.rampBars > TempoMeterMap.mostBars || t.beat.numerator < t.beat.denominator) {
        throw new RangeError(`The tempo at bar ${t.bar} has no valid place.`);
      }

      let den = bigOf(t.beat.denominator), num = bigOf(t.beat.numerator - t.beat.denominator);
      let bn = this.beatNum(t.bar, num, den), bd = this.beatDen(t.bar, den);
      if (i === 0) {
        if (bigCompare(bn, bigOf(0)) !== 0 || t.rampBars !== 0) throw new RangeError('The first tempo must be at bar 1, without a ramp.');
        this.pieces.push(tempoPiece(bigOf(0), bigOf(1), bigOf(0), bigOf(1), t.tempoTenThousandths, t.tempoTenThousandths, bigOf(0),
          bigOf(1)));
        continue;
      }

      let before = this.pieces[this.pieces.length - 1];
      if (bigCompare(bigMul(bn, before.beatDen), bigMul(before.beatNum, bd)) < 0) {
        throw new RangeError(`The tempo at bar ${t.bar} does not come after the one before it, or lies inside its ramp.`);
      }

      let old = before.to;
      if (t.rampBars === 0) {
        this.push(before, bn, bd, t.tempoTenThousandths, t.tempoTenThousandths, bigOf(0), bigOf(1));
        continue;
      }

      let en = this.beatNum(t.bar + t.rampBars, num, den), ed = this.beatDen(t.bar + t.rampBars, den);
      let ln = bigSub(bigMul(en, bd), bigMul(bn, ed)), ld = bigMul(ed, bd);
      let rn = bigMul(ln, bigOf(this.rate * 1_200_000)), rd = bigMul(ld, bigOf(old + t.tempoTenThousandths));
      this.push(before, bn, bd, old, t.tempoTenThousandths, rn, rd);
      let ramp = this.pieces[this.pieces.length - 1];
      let fn = TempoMeterMap.sum(ramp.frameNum, ramp.frameDen, rn, rd), fd = bigMul(ramp.frameDen, rd);
      this.put(en, ed, fn, fd, t.tempoTenThousandths, t.tempoTenThousandths, bigOf(0), bigOf(1));
    }
  }

  // a/b + c/d, the part above the line; the part below it is b times d.
  static sum(a, b, c, d) { return bigAdd(bigMul(a, d), bigMul(c, b)); }

  // A piece that starts at a beat; the piece before it is constant and gives the frame. One at the same beat is replaced.
  push(before, bn, bd, from, to, rn, rd) {
    let xn = bigSub(bigMul(bn, before.beatDen), bigMul(before.beatNum, bd)), xd = bigMul(bd, before.beatDen);
    let num = bigMul(xn, bigOf(this.rate * 600_000)), den = bigMul(xd, bigOf(before.to));
    if (bigCompare(xn, bigOf(0)) === 0) this.pieces.splice(this.pieces.length - 1, 1);
    this.put(bn, bd, TempoMeterMap.sum(before.frameNum, before.frameDen, num, den), bigMul(before.frameDen, den), from, to, rn, rd);
  }

  // Adds a piece with its fractions in lowest terms.
  put(bn, bd, fn, fd, from, to, rn, rd) {
    let b = bigGcd(bn, bd), f = bigGcd(fn, fd), r = bigGcd(rn, rd);
    this.pieces.push(tempoPiece(bigExact(bn, b), bigExact(bd, b), bigExact(fn, f), bigExact(fd, f), from, to, bigExact(rn, r),
      bigExact(rd, r)));
  }

  spanOf(bar) {
    let i = this.spans.length - 1;
    while (i > 0 && this.spans[i].bar > bar) i--;
    return this.spans[i];
  }

  // The beat of a place from the start of the song, the part above the line.
  beatNum(bar, num, den) {
    let s = this.spanOf(bar);
    let n = TempoMeterMap.sum(s.startNum, s.startDen, bigOf((bar - s.bar) * s.beatsNum), bigOf(s.beatsDen));
    return TempoMeterMap.sum(n, bigMul(s.startDen, bigOf(s.beatsDen)), num, den);
  }

  // The part below the line of the same beat.
  beatDen(bar, den) {
    let s = this.spanOf(bar);
    return bigMul(bigMul(s.startDen, bigOf(s.beatsDen)), den);
  }

  frameAt(bar, num, den) {
    let bn = this.beatNum(bar, num, den), bd = this.beatDen(bar, den);
    let i = this.pieces.length - 1;
    while (i > 0 && bigCompare(bigMul(this.pieces[i].beatNum, bd), bigMul(bn, this.pieces[i].beatDen)) > 0) i--;
    let p = this.pieces[i];
    let xn = bigMul(bigSub(bigMul(bn, p.beatDen), bigMul(p.beatNum, bd)), bigOf(this.rate * 600_000)), xd = bigMul(bd, p.beatDen);
    if (p.from !== p.to) return TempoMeterMap.inRamp(p, xn, xd);
    let d = bigMul(xd, bigOf(p.from));
    return bigFloor(TempoMeterMap.sum(p.frameNum, p.frameDen, xn, d), bigMul(p.frameDen, d));
  }

  // The last frame of a ramp at or before a place: a guess with a square root, set right by comparing whole numbers.
  static inRamp(p, xn, xd) {
    let x = bigRatio(xn, xd), length = bigRatio(p.rampNum, p.rampDen), a = p.from;
    let t = 2 * x / (a + Math.sqrt(Math.max(0.0, a * a + 2 * (p.to - a) * x / length)));
    let frame = (Math.trunc(Math.floor(bigRatio(p.frameNum, p.frameDen) + t)) + 0);
    while (!TempoMeterMap.reached(p, frame, xn, xd)) frame--;
    while (TempoMeterMap.reached(p, frame + 1, xn, xd)) frame++;
    return frame;
  }

  // Whether the beats that a ramp has passed at a frame are at most x: a t + (b - a) t^2 / (2 T) against x, all times the same.
  static reached(p, frame, xn, xd) {
    let t = bigSub(bigMul(bigOf(frame), p.frameDen), p.frameNum), two = bigMul(bigOf(2), p.rampNum);
    if (bigCompare(t, bigOf(0)) <= 0) return true;
    let line = bigMul(bigMul(bigMul(bigOf(p.from), t), bigMul(two, p.frameDen)), xd);
    let bend = bigMul(bigMul(bigOf(p.to - p.from), bigMul(t, t)), bigMul(p.rampDen, xd));
    return bigCompare(bigAdd(line, bend), bigMul(bigMul(xn, two), bigMul(p.frameDen, p.frameDen))) <= 0;
  }

  barStart(bar) {
    if (bar < 1 || bar > TempoMeterMap.mostBars) throw new RangeError('Bars count from 1.');
    return bar <= this.starts.length ? this.starts[bar - 1] : this.frameAt(bar, bigOf(0), bigOf(1));
  }

  frame(bar, beat) {
    if (bar < 1 || bar > TempoMeterMap.mostBars
      || beat.numerator < beat.denominator) throw new RangeError('Bars and beats count from 1.');
    return this.frameAt(bar, bigOf(beat.numerator - beat.denominator), bigOf(beat.denominator));
  }

  frameOf(bar, microbeats) {
    if (bar < 1 || bar > TempoMeterMap.mostBars || microbeats < 0) throw new RangeError('Bars count from 1, microbeats from 0.');
    return microbeats === 0 ? this.barStart(bar) : this.frameAt(bar, bigOf(microbeats), bigOf(1_000_000));
  }

  place(frame) {
    if (frame <= 0) return barPlace(1, 0);
    let low = 1, high = 2;
    while (high < TempoMeterMap.mostBars && this.barStart(high) <= frame) {
      low = high;
      high *= 2;
    }
    while (high - low > 1) {
      let middle = Math.trunc((low + high) / 2);
      if (this.barStart(middle) <= frame) low = middle;
      else high = middle;
    }

    let s = this.spanOf(low);
    let last = Math.trunc(s.beatsNum * 1_000_000 / s.beatsDen), from = 0, to = last;
    while (from < to) {
      let half = Math.trunc((from + to) / 2);
      if (this.frameOf(low, half) >= frame) to = half;
      else from = half + 1;
    }

    return from >= last ? barPlace(low + 1, 0) : barPlace(low, from);
  }

  tempoAt(frame) {
    let i = this.pieces.length - 1;
    while (i > 0 && bigCompare(this.pieces[i].frameNum, bigMul(bigOf(frame), this.pieces[i].frameDen)) > 0) i--;
    let p = this.pieces[i];
    if (p.from === p.to) return p.from / 10000.0;
    let t = frame - bigRatio(p.frameNum, p.frameDen);
    return (p.from + (p.to - p.from) * Math.max(0.0, t) / bigRatio(p.rampNum, p.rampDen)) / 10000.0;
  }

  beatsInBar(bar) {
    let s = this.spanOf(bar);
    return s.beatsNum / s.beatsDen;
  }
}
