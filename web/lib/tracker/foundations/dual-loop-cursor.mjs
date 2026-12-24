// The twin of src/Ample.Tracker/Foundations/Contract/DualLoopCursor.cs,
// src/Ample.Tracker/Foundations/DualLoopCursor.cs: the same names, the same order of work, the same bits.

// What a sample cursor runs through: the length, a loop, and a loop while the key is held. An End of 0 is no loop.
export function loopSpec(length, loopStart = 0, loopEnd = 0, loopPingPong = false, holdStart = 0, holdEnd = 0, holdPingPong = false) {
  return { length, loopStart, loopEnd, loopPingPong, holdStart, holdEnd, holdPingPong };
}

// A place in a sample that runs through two loops, one while the key is held and one after. Whole frames and a 32-bit fraction, so nothing
// drifts.
export class DualLoopCursor {
  spec = null;
  at = 0;
  // the way walked: a frame, and inside a loop its start plus the place in the period
  part = 0;
  // 1/2^32
  held = false;
  wrapped = false;

  // the loop has turned at least once

  get start0() { return this.held && this.spec.holdEnd > this.spec.holdStart ? this.spec.holdStart : this.spec.loopStart; }

  get end0() { return this.held && this.spec.holdEnd > this.spec.holdStart ? this.spec.holdEnd : this.spec.loopEnd; }

  get turns() { return this.held && this.spec.holdEnd > this.spec.holdStart ? this.spec.holdPingPong : this.spec.loopPingPong; }

  get period() { return this.turns ? 2 * (this.end0 - this.start0) : this.end0 - this.start0; }

  start(spec, start) {
    this.spec = spec;
    this.at = Math.max(0, start);
    this.part = 0;
    this.held = true;
    this.wrapped = false;
    this.settle();
  }

  release() {
    if (!this.held) return;
    let frame = this.position;
    let back = this.backward;
    this.held = false;
    this.wrapped = false;
    this.at = frame;
    if (back && this.turns && frame >= this.start0 && frame < this.end0) this.at = this.start0 + this.period - 1 - (frame - this.start0);
    this.settle();
  }

  // Puts a place behind the end of the loop back in it.
  settle() {
    let start = this.start0, period = this.period;
    if (period <= 0) {
      this.at = Math.min(this.at, this.spec.length);
      return;
    }
    if (this.at < start + period) return;
    this.at = start + (this.at - start) % period;
    this.wrapped = true;
  }

  advance(whole, fraction, steps) {
    let left = steps;
    while (left > 0 && !this.ended) {
      let now = Math.min(left, 1 * 2 ** 20);
      let sum = this.part + fraction * now, carry = Math.trunc(sum / 4294967296);
      this.part = sum - carry * 4294967296;
      let target = this.at + whole * now + carry;
      let start = this.start0, period = this.period;
      if (period <= 0) this.at = Math.min(target, this.spec.length);
      else if (target < start + period) this.at = target;
      else {
        this.at = (start + (target - start) % period);
        this.wrapped = true;
      }

      left -= now;
    }

    if (this.ended) this.part = 0;
  }

  get position() { return this.frameAt(this.at); }

  get fraction() { return (this.part >>> 0); }

  get backward() { return this.period > 0 && this.turns && this.at >= this.end0; }

  get ended() { return this.period <= 0 && this.at >= this.spec.length; }

  frameAt(place) {
    if (this.period <= 0 || !this.turns || place < this.end0) return place;
    return this.end0 - 1 - (place - this.end0);
  }

  neighbour(offset) {
    let place = this.at + offset, start = this.start0, period = this.period;
    if (period > 0) {
      if (place >= start + period) place = start + (place - start) % period;
      else if (place < start && this.wrapped) place += period;
      return place < 0 ? -1 : this.frameAt(place);
    }

    return place < 0 || place >= this.spec.length ? -1 : place;
  }
}
