// The measured reverb (room { model nectar }) live: the rooms of clientside-reverb-nectar.mjs (twin of ReverbNectar.Room) one sample at a time with their state, then the dry and wet
// levels, with the sound on the 16-bit grid of the build at both ends (twin of NectarTwoStream in StreamingNectar.cs). nectar-worklet.mjs runs it in the audio thread. @ample:nectar
import { nectarRoom } from './clientside-reverb-nectar.mjs';

/** The 16-bit grid of the build: the sample as the engine reads it in. */
export const grid16 = (value) => Math.round(value * 32768) / 32768;

/** Math.Round of .NET (half to even) on the 16-bit grid, clipped as FixedAudio.Clip: what the build writes for one output sample. */
export function to16(value) {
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
    this.left = nectarRoom(knobs, this.rate, false, this.origin);
    this.right = nectarRoom(knobs, this.rate, true, this.origin);
  }

  /** One block: `ins` has one or two channels (a mono source feeds both sides), `outs` two channels. */
  process(ins, outs, start, end) {
    const l = ins[0], r = ins[ins.length - 1], k = this.knobs, tank = k.shape === 'tank', dry = k.dry, wet = k.wet;
    for (let i = start; i < end; i++) {
      const a = grid16(l[i]), b = grid16(r[i]), intoL = tank ? (a + b) / 2 : a, intoR = tank ? intoL : b;
      outs[0][i] = to16(a * dry + this.left(intoL) * wet);
      if (outs.length > 1) outs[1][i] = to16(b * dry + this.right(intoR) * wet);
    }
  }
}
