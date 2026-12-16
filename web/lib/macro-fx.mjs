// Twin of src/Ample.Audio/Mutable/Plaits/FxEngine.cs (the delay-line FX helper of Mutable Instruments, MIT; ported for the macro block): the
// fixed-point or float delay memory, the LFOs, and the diffuser of the particle engine.
import { f, trunc, clip16, CosineOscillator, STM, interpolateCore } from './macro-stmlib.mjs';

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
    if (this.format === BITS12) this.memory[i] = clip16(((f(value * 4096)) | 0));
    else if (this.format === BITS16) this.memory[i] = clip16(((f(value * 32768)) | 0));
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
    const oi = ((offset) | 0), of = f(offset - oi);
    const a = this.get((this.writePtr + oi + d[0]) & this.mask), b = this.get((this.writePtr + oi + d[0] + 1) & this.mask);
    const x = f(a + f(f(b - a) * of));
    this.previousRead = x;
    this.accumulator = f(this.accumulator + f(x * scale));
  }
  interpolateLfo(d, offset, lfoIndex, amplitude, scale) { this.interpolate(d, f(offset + f(amplitude * this.lfoValue[lfoIndex])), scale); }
}

const DIFFUSER_LINES = layout(126, 180, 269, 444, 1653, 2010, 3411);
export class Diffuser {
  constructor() { this.engine = new FxEngine(8192, BITS12); this.lpDecay = 0; this.amountIn = 0; this.rtIn = 0; }
  init() { this.engine.setLfoFrequency(0, f(f(0.3) / 48000)); this.lpDecay = 0; }
  reset() { this.engine.clear(); }
  process(amount, rt, io) { this.amountIn = amount; this.rtIn = rt; this.run(io); }
  // process with amount and rt in fields; FxEngine's steps written out (#2744: a number into or out of a call that is not inlined is a box, and the
  // destructuring of the lines made an iterator a block), the same float steps in the same order
  run(io) {
    const amount = this.amountIn, rt = this.rtIn, kap = 0.625, klp = 0.75, e = this.engine, mem = e.memory, mask = e.mask;
    const lfo0 = e.lfo[0], lfo1 = e.lfo[1], L = DIFFUSER_LINES;
    const ap1 = L[0], ap2 = L[1], ap3 = L[2], ap4 = L[3], dapa = L[4], dapb = L[5], del = L[6];
    let lp = this.lpDecay, wp = e.writePtr, acc = e.accumulator, prev = e.previousRead, lv0 = e.lfoValue[0], lv1 = e.lfoValue[1];
    let idx = 0, q = 0, r = 0, t = 0, o = 0, n = 0, fr = 0, a = 0, b = 0;
    for (let i = 0; i < io.length; i++) {
      --wp;
      if (wp < 0) wp += mask + 1;
      acc = 0; prev = 0;
      if ((wp & 31) === 0) {
        t = lfo0.y0; lfo0.y0 = f(f(lfo0.iir * lfo0.y0) - lfo0.y1); lfo0.y1 = t; lv0 = f(t + 0.5);
        t = lfo1.y0; lfo1.y0 = f(f(lfo1.iir * lfo1.y0) - lfo1.y1); lfo1.y1 = t; lv1 = f(t + 0.5);
      } else { lv0 = f(lfo0.y1 + 0.5); lv1 = f(lfo1.y1 + 0.5); }
      acc = f(acc + io[i]);
      idx = (wp + ap1[0] + ap1[1] - 1) & mask; r = f(mem[idx] / 4096);
      prev = r;
      acc = f(acc + f(r * kap));
      idx = (wp + ap1[0] + 0) & mask;
      q = f(acc * 4096) | 0;
      mem[idx] = q < -32768 ? -32768 : q > 32767 ? 32767 : q;
      acc = f(acc * -kap);
      acc = f(acc + prev);
      idx = (wp + ap2[0] + ap2[1] - 1) & mask; r = f(mem[idx] / 4096);
      prev = r;
      acc = f(acc + f(r * kap));
      idx = (wp + ap2[0] + 0) & mask;
      q = f(acc * 4096) | 0;
      mem[idx] = q < -32768 ? -32768 : q > 32767 ? 32767 : q;
      acc = f(acc * -kap);
      acc = f(acc + prev);
      idx = (wp + ap3[0] + ap3[1] - 1) & mask; r = f(mem[idx] / 4096);
      prev = r;
      acc = f(acc + f(r * kap));
      idx = (wp + ap3[0] + 0) & mask;
      q = f(acc * 4096) | 0;
      mem[idx] = q < -32768 ? -32768 : q > 32767 ? 32767 : q;
      acc = f(acc * -kap);
      acc = f(acc + prev);
      o = f(400 + f(43 * lv0)); n = o | 0; fr = f(o - n);
      a = f(mem[(wp + n + ap4[0]) & mask] / 4096); b = f(mem[(wp + n + ap4[0] + 1) & mask] / 4096);
      r = f(a + f(f(b - a) * fr));
      prev = r;
      acc = f(acc + f(r * kap));
      idx = (wp + ap4[0] + 0) & mask;
      q = f(acc * 4096) | 0;
      mem[idx] = q < -32768 ? -32768 : q > 32767 ? 32767 : q;
      acc = f(acc * -kap);
      acc = f(acc + prev);
      o = f(3070 + f(340 * lv0)); n = o | 0; fr = f(o - n);
      a = f(mem[(wp + n + del[0]) & mask] / 4096); b = f(mem[(wp + n + del[0] + 1) & mask] / 4096);
      r = f(a + f(f(b - a) * fr));
      prev = r;
      acc = f(acc + f(r * rt));
      lp = f(lp + f(klp * f(acc - lp)));
      acc = lp;
      idx = (wp + dapa[0] + dapa[1] - 1) & mask; r = f(mem[idx] / 4096);
      prev = r;
      acc = f(acc + f(r * -kap));
      idx = (wp + dapa[0] + 0) & mask;
      q = f(acc * 4096) | 0;
      mem[idx] = q < -32768 ? -32768 : q > 32767 ? 32767 : q;
      acc = f(acc * kap);
      acc = f(acc + prev);
      idx = (wp + dapb[0] + dapb[1] - 1) & mask; r = f(mem[idx] / 4096);
      prev = r;
      acc = f(acc + f(r * kap));
      idx = (wp + dapb[0] + 0) & mask;
      q = f(acc * 4096) | 0;
      mem[idx] = q < -32768 ? -32768 : q > 32767 ? 32767 : q;
      acc = f(acc * -kap);
      acc = f(acc + prev);
      idx = (wp + del[0] + 0) & mask;
      q = f(acc * 4096) | 0;
      mem[idx] = q < -32768 ? -32768 : q > 32767 ? 32767 : q;
      acc = f(acc * 2);
      const wet = acc; acc = f(acc * 0);
      io[i] = f(io[i] + f(amount * f(wet - io[i])));
    }
    e.writePtr = wp; e.accumulator = acc; e.previousRead = prev; e.lfoValue[0] = lv0; e.lfoValue[1] = lv1;
    this.lpDecay = lp;
  }
}
