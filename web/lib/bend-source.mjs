// Pitch bend for the live instruments that run in an AudioWorklet (M25, LK5): an instrument that has no wheel of its own is read a little faster or slower,
// as a tape. The base class bendable(AudioWorkletProcessor) gives it an AudioParam `detune` in cents. As long as nothing was ever bent the processor fills the output itself, sample for
// sample as before. After a bend it goes on through the reader, which gives the same samples at 0 cents. Nothing is allocated while it plays.

const BLOCK = 128, MOST_CENTS = 2400;   // two octaves: four frames of the instrument for one of the output
const ROOM = BLOCK * 6;

/** The reader: takes blocks of 128 frames from `fill(left, right)` and gives any number of frames at a rate that follows the cents. */
export function createBendReader(fill) {
  const left = new Float32Array(ROOM), right = new Float32Array(ROOM);
  // how many frames there are, where the output is among them, and the rate: in an array, because a number with decimals that a closure keeps is a new object each time it changes.
  // Frame 0 is the frame before the first one: silence
  const kept = Float64Array.of(1, 1, 1);
  return {
    read(outLeft, outRight, frames, cents) {
      let have = kept[0], at = kept[1], ratio = kept[2];
      // sample-math-ok: the bend of a key that is played now, never a take or a render
      const want = 2 ** (Math.max(-MOST_CENTS, Math.min(MOST_CENTS, cents)) / 1200), step = (want - ratio) / frames;
      if (want === 1 && ratio === 1) at = Math.round(at);   // back at rest: whole frames again
      for (let n = 0; n < frames; n++) {
        const i = Math.floor(at), f = at - i;
        while (i + 2 >= have) { fill(left, right, have); have += BLOCK; }
        // a curve through four frames (Catmull-Rom), written out for each side: a function that gives a number with decimals back makes an object of it until it is compiled in here
        const a = left[i - 1], b = left[i], c = left[i + 1], d = left[i + 2];
        outLeft[n] = f === 0 ? b : b + 0.5 * f * (c - a + f * (2 * a - 5 * b + 4 * c - d + f * (3 * (b - c) + d - a)));
        if (outRight) {
          const p = right[i - 1], q = right[i], r = right[i + 1], s = right[i + 2];
          outRight[n] = f === 0 ? q : q + 0.5 * f * (r - p + f * (2 * p - 5 * q + 4 * r - s + f * (3 * (q - r) + s - p)));
        }
        ratio = n === frames - 1 ? want : ratio + step;
        at += ratio;
        // the frames that were read make room, all but the one before the place
        const done = Math.floor(at) - 1;
        if (done >= BLOCK) {
          left.copyWithin(0, done, have); right.copyWithin(0, done, have);
          have -= done; at -= done;
        }
      }
      kept[0] = have; kept[1] = at; kept[2] = ratio;
    },
  };
}

/**
 * The base of a processor with a `detune` parameter in cents (`Base` is AudioWorkletProcessor). Its process() begins with
 *   if (this.bent || parameters?.detune?.[0]) return this.bend(outputs, parameters);
 * and is asked for blocks of 128 frames after that. Everything is made here, before it plays: the audio thread allocates nothing, and as long as nothing is
 * bent there is no call between the browser and the instrument (a layer around process() was compiled while it played and grew the heap).
 */
export const bendable = (Base) => class extends Base {
  static get parameterDescriptors() {
    return [{ name: 'detune', defaultValue: 0, minValue: -MOST_CENTS, maxValue: MOST_CENTS, automationRate: 'k-rate' }];
  }

  constructor(options) {
    super(options);
    this.bent = false;   // whether it was ever bent: the reader is ahead of the output then, and goes on
    const block = [new Float32Array(BLOCK), new Float32Array(BLOCK)], own = [block], none = [];
    this.reader = createBendReader((left, right, to) => {
      block[0].fill(0); block[1].fill(0);
      this.bent = false;
      this.process(none, own);
      this.bent = true;
      left.set(block[0], to); right.set(block[1], to);
    });
  }

  bend(outputs, parameters) {
    const out = outputs[0], detune = parameters?.detune;
    this.bent = true;
    this.reader.read(out[0], out[1], out[0].length, detune ? detune[0] : 0);
    return true;
  }
};
