// The mda-piano block as a live stream (plan/pulse-live P8; twin of src/Ample.Audio/Streaming/MdaPianoStream.cs): the stepper of mda-piano-core.mjs a frame
// at a time, then the gain and the rounding of the build, and each sample is the take's 16-bit value / 32768. Fed the notes of a take it gives the samples
// of renderMdaPiano + the gain bit for bit; live notes (noteOn/noteOff) are struck at the next frame; new knobs reach the next notes and releases, the
// sounding voices keep what their note-on gave them, as when a knob of the original turns. @ample:mda-piano
import { MdaPianoEngine, toSample } from './mda-piano-core.mjs';

export class MdaPianoStream {
  /**
   * @param {number} rate the output rate
   * @param {object} knobs knobsOf(...) of the block
   * @param {number} gain outputGain(...) of the block (0: silent)
   * @param {Array} notes the notes of a take ({ start, held, pitch, velocity } in frames at `rate`), or [] for live notes only
   * @param {number} length the frames to play (the take's length; Infinity for a live voice)
   */
  constructor(rate, knobs, gain, notes = [], length = Infinity) {
    this.length = length;
    this.gain = gain;
    this.engine = new MdaPianoEngine(knobs, notes, rate, length);
    this.lr = [0, 0];
    this.held = new Set();
  }

  /** New knobs (and gain) while it plays: the piano that sounds is kept. */
  settings(knobs, gain) { this.engine.retune(knobs); this.gain = gain; }

  /** A live note now. */
  noteOn(pitch, velocity = 96) { this.held.add(pitch); this.engine.live(pitch, Math.max(1, Math.min(127, velocity))); }

  /** Lets go of a live note. */
  noteOff(pitch) { this.held.delete(pitch); this.engine.live(pitch, 0); }

  /** Lets go of every live note. */
  allOff() { for (const pitch of [...this.held]) this.noteOff(pitch); }

  /** The next `frames` samples into `outL` and `outR` (-1..1, each the take's 16-bit value / 32768). */
  render(outL, outR, frames, at = 0) {   // at: the first index of outL and outR written (the worklet's place in its block, no subarray, #2744)
    const e = this.engine, lr = this.lr;
    for (let f = at; f < at + frames; f++) {
      if (e.position >= this.length) { outL[f] = 0; outR[f] = 0; continue; }
      e.next(lr);
      outL[f] = toSample(lr[0], this.gain) / 32768;
      outR[f] = toSample(lr[1], this.gain) / 32768;
    }
  }
}
