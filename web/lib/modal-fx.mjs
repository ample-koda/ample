// Twin of src/Ample.Audio/Mutable/Elements/ElementsFx.cs (Elements by Emilie Gillet, MIT): the effects engine, the diffuser of the blow path and the
// reverb of the modal block. Float32 steps as the C# code, so the same bits.
import { f, CosineOscillator, clip16 } from './macro-stmlib.mjs';
import { toInt } from './modal-exciter.mjs';

/** Delay lines of these lengths one after the other in the buffer (FxEngine.Reserve): [{ base, length }]. */
function reserve(lengths) {
  let start = 0;
  return lengths.map((length) => { const line = { base: start, length }; start += length + 1; return line; });
}

class FxEngine {
  constructor(size, sixteenBit) {
    this.mask = size - 1;
    this.buffer = sixteenBit ? new Int16Array(size) : new Float32Array(size);
    this.sixteen = sixteenBit;
    this.lfo0 = new CosineOscillator(); this.lfo1 = new CosineOscillator();
    this.writePtr = 0; this.accumulator = 0; this.previousRead = 0; this.lfoValue0 = 0; this.lfoValue1 = 0;
  }
  init() { this.buffer.fill(0); this.writePtr = 0; }
  setLfoFrequency(index, frequency) {
    const lfo = index === 0 ? this.lfo0 : this.lfo1;
    lfo.initApproximate(f(frequency * 32));
    lfo.start();
  }
  start() {
    --this.writePtr;
    if (this.writePtr < 0) this.writePtr += this.mask + 1;
    this.accumulator = 0; this.previousRead = 0;
    if ((this.writePtr & 31) === 0) { this.lfoValue0 = this.lfo0.next(); this.lfoValue1 = this.lfo1.next(); }
    else { this.lfoValue0 = this.lfo0.value; this.lfoValue1 = this.lfo1.value; }
  }
  get(index) { return this.sixteen ? f(this.buffer[index] / 32768) : this.buffer[index]; }
  put(index, value) {
    if (this.sixteen) this.buffer[index] = clip16(toInt(f(value * 32768)));
    else this.buffer[index] = value;
  }
  load(value) { this.accumulator = value; }
  readValue(value, scale = null) { this.accumulator = f(this.accumulator + (scale === null ? value : f(value * scale))); }
  write() { return this.accumulator; }
  writeScaled(scale) { const value = this.accumulator; this.accumulator = f(this.accumulator * scale); return value; }
  writeLine(d, offset, scale) {
    const index = offset === -1 ? (this.writePtr + d.base + d.length - 1) & this.mask : (this.writePtr + d.base + offset) & this.mask;
    this.put(index, this.accumulator);
    this.accumulator = f(this.accumulator * scale);
  }
  writeAllPass(d, scale) { this.writeLine(d, 0, scale); this.accumulator = f(this.accumulator + this.previousRead); }
  readLine(d, offset, scale) {
    const index = offset === -1 ? (this.writePtr + d.base + d.length - 1) & this.mask : (this.writePtr + d.base + offset) & this.mask;
    const r = this.get(index);
    this.previousRead = r;
    this.accumulator = f(this.accumulator + f(r * scale));
  }
  readTail(d, scale) { this.readLine(d, -1, scale); }
  /** Lp(ref state, coefficient): returns the new state. */
  lp(state, coefficient) {
    state = f(state + f(coefficient * f(this.accumulator - state)));
    this.accumulator = state;
    return state;
  }
  interpolate(d, offset, lfo, amplitude, scale) {
    offset = f(offset + f(amplitude * (lfo === 0 ? this.lfoValue0 : this.lfoValue1)));
    const integral = toInt(offset), fractional = f(offset - integral);
    const a = this.get((this.writePtr + integral + d.base) & this.mask), b = this.get((this.writePtr + integral + d.base + 1) & this.mask);
    const x = f(a + f(f(b - a) * fractional));
    this.previousRead = x;
    this.accumulator = f(this.accumulator + f(x * scale));
  }
}

const DIFFUSER_LINES = reserve([126, 180, 269, 444]);
export class Diffuser {
  constructor() { this.engine = new FxEngine(1024, false); }
  init() { this.engine.init(); }
  process(io) {
    // FxEngine's steps written out here (genfx of #2744): a call that is not inlined takes and gives its numbers in boxes, and this loop made most of the
    // live modal block's garbage; the same float steps in the same order
    const kap = 0.625, c = this.engine, ap1 = DIFFUSER_LINES[0], ap2 = DIFFUSER_LINES[1], ap3 = DIFFUSER_LINES[2], ap4 = DIFFUSER_LINES[3];
    const buf = c.buffer, mask = c.mask, lfo0 = c.lfo0, lfo1 = c.lfo1;
    let wp = c.writePtr, acc = c.accumulator, prev = c.previousRead, lv0 = c.lfoValue0, lv1 = c.lfoValue1, idx = 0, q = 0, r = 0, t = 0, o = 0, n = 0, fr = 0, a = 0, b = 0;
    for (let i = 0; i < io.length; i++) {
      --wp;
      if (wp < 0) wp += mask + 1;
      acc = 0; prev = 0;
      if ((wp & 31) === 0) {
        t = lfo0.y0; lfo0.y0 = f(f(lfo0.iir * lfo0.y0) - lfo0.y1); lfo0.y1 = t; lv0 = f(t + 0.5);
        t = lfo1.y0; lfo1.y0 = f(f(lfo1.iir * lfo1.y0) - lfo1.y1); lfo1.y1 = t; lv1 = f(t + 0.5);
      } else { lv0 = f(lfo0.y1 + 0.5); lv1 = f(lfo1.y1 + 0.5); }
      acc = f(acc + io[i]);
      idx = (wp + ap1.base + ap1.length - 1) & mask; r = buf[idx];
      prev = r;
      acc = f(acc + f(r * kap));
      idx = (wp + ap1.base + 0) & mask;
      buf[idx] = acc;
      acc = f(acc * -kap);
      acc = f(acc + prev);
      idx = (wp + ap2.base + ap2.length - 1) & mask; r = buf[idx];
      prev = r;
      acc = f(acc + f(r * kap));
      idx = (wp + ap2.base + 0) & mask;
      buf[idx] = acc;
      acc = f(acc * -kap);
      acc = f(acc + prev);
      idx = (wp + ap3.base + ap3.length - 1) & mask; r = buf[idx];
      prev = r;
      acc = f(acc + f(r * kap));
      idx = (wp + ap3.base + 0) & mask;
      buf[idx] = acc;
      acc = f(acc * -kap);
      acc = f(acc + prev);
      idx = (wp + ap4.base + ap4.length - 1) & mask; r = buf[idx];
      prev = r;
      acc = f(acc + f(r * kap));
      idx = (wp + ap4.base + 0) & mask;
      buf[idx] = acc;
      acc = f(acc * -kap);
      acc = f(acc + prev);
      io[i] = acc; acc = f(acc * 0);
    }
    c.writePtr = wp; c.accumulator = acc; c.previousRead = prev; c.lfoValue0 = lv0; c.lfoValue1 = lv1;
  }
}

const REVERB_LINES = reserve([150, 214, 319, 527, 2182, 2690, 4501, 2525, 2197, 6312]);
export class Reverb {
  constructor() {
    this.engine = new FxEngine(32768, true);
    this.amount = 0; this.inputGain = 0; this.reverbTime = 0; this.diffusion = 0; this.lpValue = 0; this.lpDecay1 = 0; this.lpDecay2 = 0;
  }
  init() {
    this.engine.init();
    this.engine.setLfoFrequency(0, f(0.5 / 32000));
    this.engine.setLfoFrequency(1, f(f(0.3) / 32000));
    this.lpValue = f(0.7); this.diffusion = 0.625; this.lpDecay1 = 0; this.lpDecay2 = 0;
  }
  process(left, right) {
    const L = REVERB_LINES, ap1 = L[0], ap2 = L[1], ap3 = L[2], ap4 = L[3], dap1a = L[4], dap1b = L[5], del1 = L[6], dap2a = L[7], dap2b = L[8], del2 = L[9];
    const kap = this.diffusion, klp = this.lpValue, krt = this.reverbTime, c = this.engine;
    // FxEngine's steps written out here (genfx of #2744): a call that is not inlined takes and gives its numbers in boxes, and this loop made most of the
    // live modal block's garbage; the same float steps in the same order
    const gain = this.inputGain, amount = this.amount;
    let lp1 = this.lpDecay1, lp2 = this.lpDecay2;
    const buf = c.buffer, mask = c.mask, lfo0 = c.lfo0, lfo1 = c.lfo1;
    let wp = c.writePtr, acc = c.accumulator, prev = c.previousRead, lv0 = c.lfoValue0, lv1 = c.lfoValue1, idx = 0, q = 0, r = 0, t = 0, o = 0, n = 0, fr = 0, a = 0, b = 0;
    for (let i = 0; i < left.length; i++) {
      --wp;
      if (wp < 0) wp += mask + 1;
      acc = 0; prev = 0;
      if ((wp & 31) === 0) {
        t = lfo0.y0; lfo0.y0 = f(f(lfo0.iir * lfo0.y0) - lfo0.y1); lfo0.y1 = t; lv0 = f(t + 0.5);
        t = lfo1.y0; lfo1.y0 = f(f(lfo1.iir * lfo1.y0) - lfo1.y1); lfo1.y1 = t; lv1 = f(t + 0.5);
      } else { lv0 = f(lfo0.y1 + 0.5); lv1 = f(lfo1.y1 + 0.5); }
      o = f(10 + f(80 * lv0));
      n = o !== o ? 0 : o >= 2147483647 ? 2147483647 : o <= -2147483648 ? -2147483648 : Math.trunc(o); fr = f(o - n);
      a = f(buf[(wp + n + ap1.base) & mask] / 32768); b = f(buf[(wp + n + ap1.base + 1) & mask] / 32768);
      r = f(a + f(f(b - a) * fr));
      prev = r;
      acc = f(acc + f(r * 1));
      idx = (wp + ap1.base + 100) & mask;
      q = f(acc * 32768); q = q !== q ? 0 : q >= 2147483647 ? 2147483647 : q <= -2147483648 ? -2147483648 : Math.trunc(q);
      buf[idx] = q < -32768 ? -32768 : q > 32767 ? 32767 : q;
      acc = f(acc * 0);
      acc = f(acc + f(f(left[i] + right[i]) * gain));
      idx = (wp + ap1.base + ap1.length - 1) & mask; r = f(buf[idx] / 32768);
      prev = r;
      acc = f(acc + f(r * kap));
      idx = (wp + ap1.base + 0) & mask;
      q = f(acc * 32768); q = q !== q ? 0 : q >= 2147483647 ? 2147483647 : q <= -2147483648 ? -2147483648 : Math.trunc(q);
      buf[idx] = q < -32768 ? -32768 : q > 32767 ? 32767 : q;
      acc = f(acc * -kap);
      acc = f(acc + prev);
      idx = (wp + ap2.base + ap2.length - 1) & mask; r = f(buf[idx] / 32768);
      prev = r;
      acc = f(acc + f(r * kap));
      idx = (wp + ap2.base + 0) & mask;
      q = f(acc * 32768); q = q !== q ? 0 : q >= 2147483647 ? 2147483647 : q <= -2147483648 ? -2147483648 : Math.trunc(q);
      buf[idx] = q < -32768 ? -32768 : q > 32767 ? 32767 : q;
      acc = f(acc * -kap);
      acc = f(acc + prev);
      idx = (wp + ap3.base + ap3.length - 1) & mask; r = f(buf[idx] / 32768);
      prev = r;
      acc = f(acc + f(r * kap));
      idx = (wp + ap3.base + 0) & mask;
      q = f(acc * 32768); q = q !== q ? 0 : q >= 2147483647 ? 2147483647 : q <= -2147483648 ? -2147483648 : Math.trunc(q);
      buf[idx] = q < -32768 ? -32768 : q > 32767 ? 32767 : q;
      acc = f(acc * -kap);
      acc = f(acc + prev);
      idx = (wp + ap4.base + ap4.length - 1) & mask; r = f(buf[idx] / 32768);
      prev = r;
      acc = f(acc + f(r * kap));
      idx = (wp + ap4.base + 0) & mask;
      q = f(acc * 32768); q = q !== q ? 0 : q >= 2147483647 ? 2147483647 : q <= -2147483648 ? -2147483648 : Math.trunc(q);
      buf[idx] = q < -32768 ? -32768 : q > 32767 ? 32767 : q;
      acc = f(acc * -kap);
      acc = f(acc + prev);
      const apout = acc;
      acc = apout;
      o = f(6211 + f(100 * lv1));
      n = o !== o ? 0 : o >= 2147483647 ? 2147483647 : o <= -2147483648 ? -2147483648 : Math.trunc(o); fr = f(o - n);
      a = f(buf[(wp + n + del2.base) & mask] / 32768); b = f(buf[(wp + n + del2.base + 1) & mask] / 32768);
      r = f(a + f(f(b - a) * fr));
      prev = r;
      acc = f(acc + f(r * krt));
      lp1 = f(lp1 + f(klp * f(acc - lp1)));
      acc = lp1;
      idx = (wp + dap1a.base + dap1a.length - 1) & mask; r = f(buf[idx] / 32768);
      prev = r;
      acc = f(acc + f(r * -kap));
      idx = (wp + dap1a.base + 0) & mask;
      q = f(acc * 32768); q = q !== q ? 0 : q >= 2147483647 ? 2147483647 : q <= -2147483648 ? -2147483648 : Math.trunc(q);
      buf[idx] = q < -32768 ? -32768 : q > 32767 ? 32767 : q;
      acc = f(acc * kap);
      acc = f(acc + prev);
      idx = (wp + dap1b.base + dap1b.length - 1) & mask; r = f(buf[idx] / 32768);
      prev = r;
      acc = f(acc + f(r * kap));
      idx = (wp + dap1b.base + 0) & mask;
      q = f(acc * 32768); q = q !== q ? 0 : q >= 2147483647 ? 2147483647 : q <= -2147483648 ? -2147483648 : Math.trunc(q);
      buf[idx] = q < -32768 ? -32768 : q > 32767 ? 32767 : q;
      acc = f(acc * -kap);
      acc = f(acc + prev);
      idx = (wp + del1.base + 0) & mask;
      q = f(acc * 32768); q = q !== q ? 0 : q >= 2147483647 ? 2147483647 : q <= -2147483648 ? -2147483648 : Math.trunc(q);
      buf[idx] = q < -32768 ? -32768 : q > 32767 ? 32767 : q;
      acc = f(acc * 2);
      let wet = acc; acc = f(acc * 0);
      left[i] = f(left[i] + f(f(wet - left[i]) * amount));
      acc = apout;
      idx = (wp + del1.base + del1.length - 1) & mask; r = f(buf[idx] / 32768);
      prev = r;
      acc = f(acc + f(r * krt));
      lp2 = f(lp2 + f(klp * f(acc - lp2)));
      acc = lp2;
      idx = (wp + dap2a.base + dap2a.length - 1) & mask; r = f(buf[idx] / 32768);
      prev = r;
      acc = f(acc + f(r * kap));
      idx = (wp + dap2a.base + 0) & mask;
      q = f(acc * 32768); q = q !== q ? 0 : q >= 2147483647 ? 2147483647 : q <= -2147483648 ? -2147483648 : Math.trunc(q);
      buf[idx] = q < -32768 ? -32768 : q > 32767 ? 32767 : q;
      acc = f(acc * -kap);
      acc = f(acc + prev);
      idx = (wp + dap2b.base + dap2b.length - 1) & mask; r = f(buf[idx] / 32768);
      prev = r;
      acc = f(acc + f(r * -kap));
      idx = (wp + dap2b.base + 0) & mask;
      q = f(acc * 32768); q = q !== q ? 0 : q >= 2147483647 ? 2147483647 : q <= -2147483648 ? -2147483648 : Math.trunc(q);
      buf[idx] = q < -32768 ? -32768 : q > 32767 ? 32767 : q;
      acc = f(acc * kap);
      acc = f(acc + prev);
      idx = (wp + del2.base + 0) & mask;
      q = f(acc * 32768); q = q !== q ? 0 : q >= 2147483647 ? 2147483647 : q <= -2147483648 ? -2147483648 : Math.trunc(q);
      buf[idx] = q < -32768 ? -32768 : q > 32767 ? 32767 : q;
      acc = f(acc * 2);
      wet = acc; acc = f(acc * 0);
      right[i] = f(right[i] + f(f(wet - right[i]) * amount));
    }
    c.writePtr = wp; c.accumulator = acc; c.previousRead = prev; c.lfoValue0 = lv0; c.lfoValue1 = lv1;
    this.lpDecay1 = lp1;
    this.lpDecay2 = lp2;
  }
}
