// Twin of src/Ample.Audio/Mutable/Plaits/FxEngine.cs (the delay-line FX helper of Mutable Instruments, MIT; ported for the macro block): the
// fixed-point or float delay memory, the LFOs, and the diffuser of the particle engine.
import { f, trunc, clip16, CosineOscillator } from './macro-stmlib.mjs';

export const BITS12 = 0, BITS16 = 1, BITS32 = 2;

/** The lines of a memory, one after another with one sample between: [base, length]. */
export function layout(...lengths) {
  const lines = [];
  let b = 0;
  for (const length of lengths) { lines.push([b, length]); b += length + 1; }
  return lines;
}

export class FxEngine {
  constructor(size, format) {
    this.mask = size - 1; this.format = format;
    this.memory = format === BITS32 ? new Float32Array(size) : new Int16Array(size);
    this.lfo = [new CosineOscillator(), new CosineOscillator()]; this.lfoValue = new Float32Array(2);
    this.writePtr = 0; this.accumulator = 0; this.previousRead = 0;
  }
  clear() { this.memory.fill(0); this.writePtr = 0; }
  setLfoFrequency(index, frequency) { this.lfo[index].init(false, f(frequency * 32)); }
  start() {
    --this.writePtr;
    if (this.writePtr < 0) this.writePtr += this.mask + 1;
    this.accumulator = 0; this.previousRead = 0;
    if ((this.writePtr & 31) === 0) { this.lfoValue[0] = this.lfo[0].next(); this.lfoValue[1] = this.lfo[1].next(); }
    else { this.lfoValue[0] = this.lfo[0].value; this.lfoValue[1] = this.lfo[1].value; }
  }
  get(i) { return this.format === BITS12 ? f(this.memory[i] / 4096) : this.format === BITS16 ? f(this.memory[i] / 32768) : this.memory[i]; }
  set(i, value) {
    if (this.format === BITS12) this.memory[i] = clip16(trunc(f(value * 4096)));
    else if (this.format === BITS16) this.memory[i] = clip16(trunc(f(value * 32768)));
    else this.memory[i] = value;
  }
  load(value) { this.accumulator = value; }
  read(value, scale) { this.accumulator = scale === undefined ? f(this.accumulator + value) : f(this.accumulator + f(value * scale)); }
  /** Write(out value) and Write(out value, scale): returns the value. */
  writeOut(scale) { const v = this.accumulator; if (scale !== undefined) this.accumulator = f(this.accumulator * scale); return v; }
  index(d, offset) { return offset === -1 ? (this.writePtr + d[0] + d[1] - 1) & this.mask : (this.writePtr + d[0] + offset) & this.mask; }
  write(d, offset, scale) { this.set(this.index(d, offset), this.accumulator); this.accumulator = f(this.accumulator * scale); }
  writeAllPass(d, offset, scale) { this.write(d, offset, scale); this.accumulator = f(this.accumulator + this.previousRead); }
  readLine(d, offset, scale) { const r = this.get(this.index(d, offset)); this.previousRead = r; this.accumulator = f(this.accumulator + f(r * scale)); }
  readTail(d, scale) { this.readLine(d, -1, scale); }
  /** Lp(ref state): returns the new state. */
  lp(state, coefficient) { state = f(state + f(coefficient * f(this.accumulator - state))); this.accumulator = state; return state; }
  hp(state, coefficient) { state = f(state + f(coefficient * f(this.accumulator - state))); this.accumulator = f(this.accumulator - state); return state; }
  interpolate(d, offset, scale) {
    const oi = trunc(offset), of = f(offset - oi);
    const a = this.get((this.writePtr + oi + d[0]) & this.mask), b = this.get((this.writePtr + oi + d[0] + 1) & this.mask);
    const x = f(a + f(f(b - a) * of));
    this.previousRead = x;
    this.accumulator = f(this.accumulator + f(x * scale));
  }
  interpolateLfo(d, offset, lfoIndex, amplitude, scale) { this.interpolate(d, f(offset + f(amplitude * this.lfoValue[lfoIndex])), scale); }
}

const DIFFUSER_LINES = layout(126, 180, 269, 444, 1653, 2010, 3411);
export class Diffuser {
  constructor() { this.engine = new FxEngine(8192, BITS12); this.lpDecay = 0; }
  init() { this.engine.setLfoFrequency(0, f(f(0.3) / 48000)); this.lpDecay = 0; }
  reset() { this.engine.clear(); }
  process(amount, rt, io) {
    const [ap1, ap2, ap3, ap4, dapa, dapb, del] = DIFFUSER_LINES, e = this.engine, kap = 0.625, klp = 0.75;
    let lp = this.lpDecay;
    for (let i = 0; i < io.length; i++) {
      e.start();
      e.read(io[i]);
      e.readTail(ap1, kap); e.writeAllPass(ap1, 0, -kap);
      e.readTail(ap2, kap); e.writeAllPass(ap2, 0, -kap);
      e.readTail(ap3, kap); e.writeAllPass(ap3, 0, -kap);
      e.interpolateLfo(ap4, 400, 0, 43, kap); e.writeAllPass(ap4, 0, -kap);
      e.interpolateLfo(del, 3070, 0, 340, rt);
      lp = e.lp(lp, klp);
      e.readTail(dapa, -kap); e.writeAllPass(dapa, 0, kap);
      e.readTail(dapb, kap); e.writeAllPass(dapb, 0, -kap);
      e.write(del, 0, 2);
      const wet = e.writeOut(0);
      io[i] = f(io[i] + f(amount * f(wet - io[i])));
    }
    this.lpDecay = lp;
  }
}
