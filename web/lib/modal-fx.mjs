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
    const kap = 0.625, c = this.engine, [ap1, ap2, ap3, ap4] = DIFFUSER_LINES;
    for (let i = 0; i < io.length; i++) {
      c.start();
      c.readValue(io[i]);
      c.readTail(ap1, kap); c.writeAllPass(ap1, -kap);
      c.readTail(ap2, kap); c.writeAllPass(ap2, -kap);
      c.readTail(ap3, kap); c.writeAllPass(ap3, -kap);
      c.readTail(ap4, kap); c.writeAllPass(ap4, -kap);
      io[i] = c.writeScaled(0);
    }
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
    let lp1 = this.lpDecay1, lp2 = this.lpDecay2;
    for (let i = 0; i < left.length; i++) {
      c.start();
      c.interpolate(ap1, 10, 0, 80, 1);
      c.writeLine(ap1, 100, 0);
      c.readValue(f(left[i] + right[i]), this.inputGain);
      c.readTail(ap1, kap); c.writeAllPass(ap1, -kap);
      c.readTail(ap2, kap); c.writeAllPass(ap2, -kap);
      c.readTail(ap3, kap); c.writeAllPass(ap3, -kap);
      c.readTail(ap4, kap); c.writeAllPass(ap4, -kap);
      const apout = c.write();
      c.load(apout);
      c.interpolate(del2, 6211, 1, 100, krt);
      lp1 = c.lp(lp1, klp);
      c.readTail(dap1a, -kap); c.writeAllPass(dap1a, kap);
      c.readTail(dap1b, kap); c.writeAllPass(dap1b, -kap);
      c.writeLine(del1, 0, 2);
      let wet = c.writeScaled(0);
      left[i] = f(left[i] + f(f(wet - left[i]) * this.amount));
      c.load(apout);
      c.readTail(del1, krt);
      lp2 = c.lp(lp2, klp);
      c.readTail(dap2a, kap); c.writeAllPass(dap2a, -kap);
      c.readTail(dap2b, -kap); c.writeAllPass(dap2b, kap);
      c.writeLine(del2, 0, 2);
      wet = c.writeScaled(0);
      right[i] = f(right[i] + f(f(wet - right[i]) * this.amount));
    }
    this.lpDecay1 = lp1;
    this.lpDecay2 = lp2;
  }
}
