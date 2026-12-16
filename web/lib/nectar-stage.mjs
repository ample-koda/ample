// The measured reverb (room { model nectar }) live: the rooms of clientside-reverb-nectar.mjs (twin of ReverbNectar.Room) one sample at a time with their state, then the dry and wet
// levels, with the sound on the 16-bit grid of the build at both ends (twin of NectarTwoStream in StreamingNectar.cs). nectar-worklet.mjs runs it in the audio thread. @ample:nectar
import { nectarRun } from './clientside-reverb-nectar.mjs';
import { floatAll } from './float-all.mjs';
import { GridScratch, gridRound, to16Block } from './sample-grid.mjs';

/** The 16-bit grid of the build: the sample as the engine reads it in. */
export const grid16 = (value) => (floatAll() ? value : Math.round(value * 32768) / 32768);   // float mode (ample 3): no 16-bit grid

/** Math.Round of .NET (half to even) on the 16-bit grid, clipped as FixedAudio.Clip: what the build writes for one output sample. */
export function to16(value) {
  if (floatAll()) return value;
  const scaled = value * 32768, floor = Math.floor(scaled), diff = scaled - floor;
  const rounded = diff < 0.5 ? floor : diff > 0.5 ? floor + 1 : (floor % 2 === 0 ? floor : floor + 1);
  return Math.max(-32768, Math.min(32767, rounded)) / 32768;
}

export class NectarStage {
  /** knobs: readReverb(...).nectar (all 0..1, shape 'lines' or 'tank', dry and wet levels); origin: the song frame of the first sample (the lines move on the song clock). */
  constructor(rate, knobs, origin = 0) { this.rate = rate; this.origin = origin; this.knobs = null; this.configure(knobs); }

  /** The same knobs keep the tail; a changed knob makes the rooms again (their lines are made for the knobs). */
  configure(knobs) {
    if (this.knobs !== null && JSON.stringify(knobs) === JSON.stringify(this.knobs)) return;
    this.knobs = knobs;
    this.left = nectarRun(knobs, this.rate, false, this.origin);   // { io, run }: no number passed or returned per sample (#2744)
    this.right = nectarRun(knobs, this.rate, true, this.origin);
  }

  /** One block: `ins` has one or two channels (a mono source feeds both sides), `outs` two channels. */
  process(ins, outs, start, end) {
    const l = ins[0], r = ins[ins.length - 1], k = this.knobs, tank = k.shape === 'tank', dry = k.dry, wet = k.wet;
    const left = this.left, right = this.right, ioL = left.io, ioR = right.io, two = outs.length > 1;
    // the grid at both ends over the whole block (sample-grid.mjs): no number into or out of a call per sample (#2744)
    const s = (this.scratch ??= new GridScratch()).of(end), inL = s.inL, inR = s.inR, outL = s.outL, outR = s.outR;
    gridRound(l, inL, start, end); gridRound(r, inR, start, end);
    for (let i = start; i < end; i++) {
      const a = inL[i], b = inR[i], intoL = tank ? (a + b) / 2 : a, intoR = tank ? intoL : b;
      ioL[0] = intoL; left.run();
      outL[i] = a * dry + ioL[1] * wet;
      if (two) { ioR[0] = intoR; right.run(); outR[i] = b * dry + ioR[1] * wet; }
    }
    to16Block(outL, outs[0], start, end);
    if (two) to16Block(outR, outs[1], start, end);
  }
}
