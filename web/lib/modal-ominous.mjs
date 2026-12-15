// Twin of src/Ample.Audio/Mutable/Elements/ElementsOminousVoice.cs (Elements by Emilie Gillet, MIT): the Ominous voice of the modal block (two FM
// oscillators, their filters and their place in the stereo field). Float32 steps as the C# code, so the same bits.
import { f, PI_F, FAST_A, FAST_B, Svf, NaiveSvf, clip16, EXACT } from './macro-stmlib.mjs';
import * as T from './modal-tables.mjs';
import { Envelope, RISING, FALLING, GATE } from './modal-exciter.mjs';
// the whole buffer when a block fills it (every block but a last short one): no new view per block on the audio thread
const fit = (buffer, size) => (size === buffer.length ? buffer : buffer.subarray(0, size));

const BLOCK = 16, UP = 8;

// scipy.signal.remez(101, [0, 0.3 / 8, 0.495 / 8, 0.5], [1, 0])
const COEFFICIENTS = new Float32Array([
  -0.001859272945, 0.001184937535, 0.001212413444, 0.001369688661, 0.001555406705, 0.001685761819, 0.001692922383,
  0.001526182555, 0.001157229282, 0.000582212588, -0.000172916131, -0.001054896973, -0.001981709311, -0.002852566234,
  -0.003555372122, -0.003977161477, -0.004020648315, -0.003616652394, -0.002735861951, -0.001399720214, 0.000314317050,
  0.002272758644, 0.004295073578, 0.006166173855, 0.007654982354, 0.008534833653, 0.008614353501, 0.007761247708,
  0.005919024408, 0.003133736224, -0.000445934810, -0.004563290490, -0.008867277113, -0.012932060625, -0.016287075604,
  -0.018456326393, -0.018994127671, -0.017542469537, -0.013838153737, -0.007789574712, 0.000541523640, 0.010920252821,
  0.022936167260, 0.036030557729, 0.049530599001, 0.062696232995, 0.074769247024, 0.085030908865, 0.092854033134,
  0.097753623479, 0.099422113893, 0.097753623479, 0.092854033134, 0.085030908865, 0.074769247024, 0.062696232995,
  0.049530599001, 0.036030557729, 0.022936167260, 0.010920252821, 0.000541523640, -0.007789574712, -0.013838153737,
  -0.017542469537, -0.018994127671, -0.018456326393, -0.016287075604, -0.012932060625, -0.008867277113, -0.004563290490,
  -0.000445934810, 0.003133736224, 0.005919024408, 0.007761247708, 0.008614353501, 0.008534833653, 0.007654982354,
  0.006166173855, 0.004295073578, 0.002272758644, 0.000314317050, -0.001399720214, -0.002735861951, -0.003616652394,
  -0.004020648315, -0.003977161477, -0.003555372122, -0.002852566234, -0.001981709311, -0.001054896973, -0.000172916131,
  0.000582212588, 0.001157229282, 0.001526182555, 0.001692922383, 0.001685761819, 0.001555406705, 0.001369688661,
  0.001212413444, 0.001184937535, -0.001859272945,
]);

class FirDownsampler {
  constructor() { this.buffer = new Float32Array(256); this.ptr = 0; }
  init() { this.buffer.fill(0); this.ptr = 0; }
  process(input, output) {
    let n = 0, o = 0;
    const buffer = this.buffer;
    while (n < input.length) {
      for (let i = 0; i < 8; i++) {
        buffer[this.ptr + 128] = buffer[this.ptr] = input[n++];
        this.ptr = (this.ptr + 127) & 127;
      }
      let s = 0;
      for (let i = 0; i < 101; i++) s = f(s + f(buffer[this.ptr + i + 1] * COEFFICIENTS[i]));
      output[o++] = s;
    }
  }
}

class Spatializer {
  constructor() { this.behind = new Float32Array(BLOCK); this.filter = new NaiveSvf(); this.left = 0; this.right = 0; this.angle = 0; this.distance = 0; this.fixed = 0; }
  init(position) {
    this.angle = 0; this.fixed = position; this.left = 0; this.right = 0; this.distance = 0;
    this.filter.init();
    this.filter.setFQ(EXACT, f(0.05), 1);
  }
  // the NaiveSvf low pass and interpolateWrap written out (#2744): a number into or out of a call that is not inlined is a box; the same float steps
  process(source, center, sides) {
    const size = source.length, back = fit(this.behind, size), d = this.distance, svf = this.filter, sine = T.sine;
    for (let i = 0; i < size; i++) {   // filter.processBuffer(LP, source, back)
      const input = source[i], bpn = f(svf.bp * svf.damp), notch = f(input - bpn);
      svf.lp = f(svf.lp + f(svf.f * svf.bp));
      const hp = f(notch - svf.lp);
      svf.bp = f(svf.bp + f(svf.f * hp));
      svf.hp = hp; svf.bpn = bpn;
      back[i] = svf.lp;
    }
    let index = 0, integral = 0, fractional = 0;   // interpolateWrap(T.sine, .., 4096) four times
    index = this.angle; index = f(index - (index | 0)); index = f(index * 4096); integral = (index | 0); fractional = f(index - integral);
    let x = f(d * f(sine[integral] + f(f(sine[integral + 1] - sine[integral]) * fractional)));
    index = f(this.angle + 0.25); index = f(index - (index | 0)); index = f(index * 4096); integral = (index | 0); fractional = f(index - integral);
    const y = f(d * f(sine[integral] + f(f(sine[integral + 1] - sine[integral]) * fractional)));
    const backFront = f(f(f(1 + y) * 0.5) * d);
    x = f(x + f(this.fixed * f(1 - d)));
    index = f(f(1 + x) * 0.125); index = f(index - (index | 0)); index = f(index * 4096); integral = (index | 0); fractional = f(index - integral);
    const targetLeft = f(sine[integral] + f(f(sine[integral + 1] - sine[integral]) * fractional));
    index = f(f(3 + x) * 0.125); index = f(index - (index | 0)); index = f(index * 4096); integral = (index | 0); fractional = f(index - integral);
    const targetRight = f(sine[integral] + f(f(sine[integral + 1] - sine[integral]) * fractional));
    const step = f(1 / size);
    const leftIncrement = f(f(targetLeft - this.left) * step), rightIncrement = f(f(targetRight - this.right) * step);
    for (let i = 0; i < size; i++) {
      this.left = f(this.left + leftIncrement);
      this.right = f(this.right + rightIncrement);
      const s = f(source[i] + f(backFront * f(back[i] - source[i])));
      const l = f(this.left * s), r = f(this.right * s);
      center[i] = f(center[i] + f(f(l + r) * 0.5));
      sides[i] = f(sides[i] + f(f(f(l - r) * 0.5) / f(0.7)));
    }
  }
}

// (uint)(long)(fm * 2^31): the low 32 bits of the integer part (a negative modulation wraps backwards)
function phaseOffset(x) {
  if (Number.isNaN(x)) return 0;
  const t = Math.trunc(x);
  if (Math.abs(t) < 2 ** 53) return Number(((t % 4294967296) + 4294967296) % 4294967296) >>> 0;
  return Number(BigInt.asUintN(32, BigInt.asIntN(64, BigInt(Math.max(-(2 ** 63), Math.min(2 ** 63 - 1024, t))))));
}

// phaseOffset of R[0] into U[0] (the far path of the written-out sineFm in FmOscillator.run)
function phaseOffsetCore() { U[0] = phaseOffset(R[0]); }

// midiToIncrement of R[0], into R[0] (no number into or out of the call, #2744)
const R = new Float64Array(2);
function midiToIncrementCore() {
  const x = f(R[0] * 256);   // toInt(x), written so no number goes into a call (#2744)
  let pitch = (x !== x ? 0 : x >= 2147483647 ? 2147483647 : x <= -2147483648 ? -2147483648 : Math.trunc(x));
  pitch = 32768 + clip16((pitch - 20480) | 0);
  R[0] = f(T.midiToIncrementHigh[pitch >> 8] * T.midiToFLow[pitch & 0xff]);
}
// toUint of R[0] as a uint32 in U[0] (a uint32 above 2^30 given back from a call is a box)
const U = new Uint32Array(1);
function toUintCore() { const x = R[0]; U[0] = !(x > 0) ? 0 : x >= 4294967295 ? 4294967295 : Math.trunc(x) >>> 0; }

class FmOscillator {
  init() { this.fmAmount = 0; this.previousSample = 0; this.phaseCarrier = 0; this.phaseMod = 0; this.inputs = new Float64Array(4); }
  process(frequency, ratio, feedbackAmount, targetFmAmount, externalFm, destination) {
    const i = this.inputs;
    i[0] = frequency; i[1] = ratio; i[2] = feedbackAmount; i[3] = targetFmAmount;
    this.run(externalFm, destination);
  }
  // process with [frequency, ratio, feedbackAmount, targetFmAmount] in this.inputs; interpolate, midiToIncrement and sineFm written so no number goes
  // into or out of a call in a box (#2744), the same steps
  run(externalFm, destination) {
    const inputs = this.inputs, frequency = inputs[0], feedbackAmount = inputs[2], targetFmAmount = inputs[3];
    const size = destination.length, quantizer = T.fmFrequencyQuantizer, sine = T.sine;
    const index = f(inputs[1] * 128), integral = (index | 0), fractional = f(index - integral);   // interpolate(T.fmFrequencyQuantizer, ratio, 128)
    const ratio = f(quantizer[integral] + f(f(quantizer[integral + 1] - quantizer[integral]) * fractional));
    R[0] = frequency; midiToIncrementCore(); toUintCore();
    const incCarrier = U[0];
    R[0] = f(frequency + ratio); midiToIncrementCore(); toUintCore();
    const incMod = U[0];
    let carrier = this.phaseCarrier, mod = this.phaseMod;
    const step = f(1 / size);
    let amount = this.fmAmount;
    const amountIncrement = f(f(targetFmAmount - amount) * step);
    let previous = this.previousSample;
    const brightness = f(f(f(frequency + f(ratio * 0.75)) - 60) + f(feedbackAmount * 24));
    let attenuation = brightness <= 0 ? 1 : f(1 - f(f(brightness * brightness) * f(0.0015)));
    if (attenuation < 0) attenuation = 0;
    for (let i = 0; i < size; i++) {
      amount = f(amount + amountIncrement);
      carrier = (carrier + incCarrier) >>> 0;
      mod = (mod + incMod) >>> 0;
      let x = f(f(feedbackAmount * previous) * 2147483648), t = 0, phase = 0, a = 0, b = 0;   // sineFm(mod, feedbackAmount * previous)
      if (x !== x) phase = mod;
      else if (Math.abs(t = Math.trunc(x)) < 2 ** 53) phase = (mod + ((((t % 4294967296) + 4294967296) % 4294967296) >>> 0)) >>> 0;
      else { R[0] = x; phaseOffsetCore(); phase = (mod + U[0]) >>> 0; }
      let at = phase >>> 20, fraction = f(((phase << 12) >>> 0) / 4294967296);
      a = sine[at]; b = sine[at + 1];
      const m = f(a + f(f(b - a) * fraction));
      x = f(f(attenuation * f(f(m * amount) + externalFm[i])) * 2147483648);   // sineFm(carrier, ..)
      if (x !== x) phase = carrier;
      else if (Math.abs(t = Math.trunc(x)) < 2 ** 53) phase = (carrier + ((((t % 4294967296) + 4294967296) % 4294967296) >>> 0)) >>> 0;
      else { R[0] = x; phaseOffsetCore(); phase = (carrier + U[0]) >>> 0; }
      at = phase >>> 20; fraction = f(((phase << 12) >>> 0) / 4294967296);
      a = sine[at]; b = sine[at + 1];
      destination[i] = previous = f(a + f(f(b - a) * fraction));
    }
    this.phaseCarrier = carrier; this.phaseMod = mod; this.fmAmount = amount; this.previousSample = previous;
  }
}

const ROTATION_SPEED = [1, f(1.123456)];

// midiToFrequency of R[0], into R[0]; Svf.setFQ(FAST, frequency, resonance) with the numbers in place (#2744)
function midiToFrequencyCore() {
  let midiPitch = R[0];
  if (midiPitch < -12) midiPitch = -12;
  const x = f(midiPitch * 256);   // toInt(x), written out
  let pitch = (x !== x ? 0 : x >= 2147483647 ? 2147483647 : x <= -2147483648 ? -2147483648 : Math.trunc(x));
  pitch = 32768 + clip16((pitch - 20480) | 0);
  R[0] = f(T.midiToFHigh[pitch >> 8] * T.midiToFLow[pitch & 0xff]);
}
function fastFQ(sv) {   // the frequency in R[0], the resonance in R[1]
  const fr = R[0], resonance = R[1], f2 = f(fr * fr), g = f(fr * f(PI_F + f(f2 * f(FAST_A + f(FAST_B * f2)))));
  sv.g = g; sv.r = f(1 / resonance); sv.h = f(1 / f(f(1 + f(sv.r * g)) + f(g * g)));
}

export class OminousVoice {
  constructor() {
    this.externalFm = new Float32Array(UP * BLOCK); this.over = new Float32Array(UP * BLOCK); this.osc = new Float32Array(BLOCK);
    this.envelope = new Envelope(); this.inputs = new Float64Array(2);
    this.oscLevel = new Float32Array(2); this.externalFmState = new Float32Array(2);   // floats (a plain array of small integers took each 0.0 stored as a box, #2744)
    this.oscillator = [new FmOscillator(), new FmOscillator()];
    this.iir = [new NaiveSvf(), new NaiveSvf()];
    this.fir = [new FirDownsampler(), new FirDownsampler()];
    this.filter = [new Svf(), new Svf()];
    this.spatializer = [new Spatializer(), new Spatializer()];
  }
  init() {
    this.envelope.init();
    this.envelope.setAdsr(0.5, 0.5, 0.5, 0.5);
    this.previousGate = false; this.levelState = 0; this.damping = 0; this.feedback = 0;
    for (let i = 0; i < 2; i++) {
      this.externalFmState[i] = 0;
      this.oscillator[i].init();
      this.fir[i].init();
      this.iir[i].init();
      this.iir[i].setFQ(EXACT, f(f(1 / UP) * f(0.8)), 0.5);
      this.oscLevel[i] = 0;
      this.filter[i].init();
      this.spatializer[i].init(i === 0 ? f(-0.7) : f(0.7));
    }
  }
  gateFlags(gateIn, retrigger) {
    let flags = 0;
    if (gateIn) {
      if (!this.previousGate || retrigger) flags |= RISING;
      flags |= GATE;
    } else if (this.previousGate) flags = FALLING;
    this.previousGate = gateIn;
    return flags;
  }
  // setAdsr with its times and sustain written in place (a number into a call that is not inlined is a box, #2744)
  configureEnvelope(patch) {
    const shape = patch.exciterEnvelopeShape, envelope = this.envelope, time = envelope.time;
    envelope.setAdsr(0, 0, 0, 0);
    if (shape < f(0.4)) {
      const dr = f(f(f(shape * f(0.625)) + f(0.2)) * f(1.8));
      time[1] = dr; envelope.level[2] = 0; time[2] = dr;
    } else if (shape < f(0.6)) {
      time[1] = f(0.8); envelope.level[2] = f(f(shape - f(0.4)) * 5); time[2] = f(0.8);
    } else {
      const dr = f(f(f(f(1 - shape) * f(0.75)) + f(0.15)) * f(1.8));
      time[1] = dr; envelope.level[2] = 1; time[2] = dr;
    }
  }
  /** One block: `frequency` is the MIDI pitch here (not a frequency, as in the module). */
  process(patch, frequency, strength, gateIn, retrigger, blowIn, strikeIn, raw, center, sides) {
    this.inputs[0] = frequency; this.inputs[1] = strength;
    this.run(patch, gateIn, retrigger, blowIn, strikeIn, raw, center, sides);
  }
  // process with the pitch and the strength in this.inputs (numbers into a call that is not inlined go in boxes, #2744)
  run(patch, gateIn, retrigger, blowIn, strikeIn, raw, center, sides) {
    let frequency = this.inputs[0];
    const strength = this.inputs[1];
    const size = raw.length;
    const flags = this.gateFlags(gateIn, retrigger);
    this.configureEnvelope(patch);
    this.envelope.step(flags);
    let level = this.envelope.value;
    level = f(level + (strength >= 0.5 ? f(f(2 * strength) - 1) : 0));
    const levelIncrement = f(f(level - this.levelState) / size);
    this.damping = f(this.damping + f(f(0.1) * f(patch.resonatorDamping - this.damping)));
    const damping = this.damping;
    const filterEnvAmount = damping <= f(0.9) ? f(f(1.1) * damping) : f(0.99);
    const vcaEnvAmount = f(1 + f(f(f(f(damping * damping) * damping) * damping) * 0.5));
    let cutoffMidi = 12;
    cutoffMidi = f(cutoffMidi + f(patch.resonatorBrightness * 140));
    cutoffMidi = f(cutoffMidi + f(f(filterEnvAmount * level) * 120));
    cutoffMidi = f(cutoffMidi + f(0.5 * f(frequency - 64)));
    R[0] = cutoffMidi; midiToFrequencyCore();
    const cutoff = R[0];
    const qBump = f(patch.resonatorGeometry - f(0.6));
    const q = f(f(1.72) - f(f(qBump * qBump) * 2));
    const cutoff2 = f(cutoff * f(1 + patch.resonatorModulationOffset));
    R[0] = cutoff; R[1] = q; fastFQ(this.filter[0]);
    R[0] = cutoff2; R[1] = f(q * 1.25); fastFQ(this.filter[1]);
    center.fill(0); sides.fill(0); raw.fill(0);
    this.feedback = f(this.feedback + f(f(0.01) * f(patch.exciterBowTimbre - this.feedback)));
    frequency = f(frequency - 36);
    const fm = fit(this.externalFm, size * UP), over = fit(this.over, size * UP), o = fit(this.osc, size);
    for (let i = 0; i < 2; i++) {
      {   // the external FM upsampled (upsample, written here: as a call it left garbage in the gate, #2744)
        const source = i === 0 ? blowIn : strikeIn, state = this.externalFmState;
        let s = state[i], d = 0;
        for (let k = 0; k < source.length; k++) {
          const increment = f(f(source[k] - s) * f(1 / UP));
          for (let j = 0; j < UP; j++) { fm[d++] = s; s = f(s + increment); }
        }
        state[i] = s;
      }
      let detune, ratio, amount, oscillatorLevel;
      if (i === 0) {
        detune = 0; ratio = patch.exciterBlowMeta; amount = patch.exciterBlowTimbre; oscillatorLevel = patch.exciterBlowLevel;
      } else {
        const table = T.detuneQuantizer, index = f(patch.exciterBowLevel * 64), integral = (index | 0), fractional = f(index - integral);
        detune = f(table[integral] + f(f(table[integral + 1] - table[integral]) * fractional));   // interpolate(T.detuneQuantizer, .., 64)
        ratio = patch.exciterStrikeMeta; amount = patch.exciterStrikeTimbre; oscillatorLevel = patch.exciterStrikeLevel;
      }
      const oscillator = this.oscillator[i], inputs = oscillator.inputs;
      inputs[0] = f(frequency + detune); inputs[1] = ratio; inputs[2] = f(this.feedback * f(0.25 + f(f(0.15) * patch.exciterSignature)));
      inputs[3] = f(f(2 - f(patch.exciterSignature * this.feedback)) * amount);
      oscillator.run(fm, over);
      const iir = this.iir[i];   // iir.processBuffer(LP, over, over)
      for (let j = 0; j < over.length; j++) {
        const input = over[j], bpn = f(iir.bp * iir.damp), notch = f(input - bpn);
        iir.lp = f(iir.lp + f(iir.f * iir.bp));
        const hp = f(notch - iir.lp);
        iir.bp = f(iir.bp + f(iir.f * hp));
        iir.hp = hp; iir.bpn = bpn;
        over[j] = iir.lp;
      }
      this.fir[i].process(over, o);
      let state = this.oscLevel[i];
      for (let j = 0; j < size; j++) {
        state = f(state + f(f(0.01) * f(oscillatorLevel - state)));
        o[j] = f(o[j] * state);
        raw[j] = f(raw[j] + o[j]);
      }
      this.oscLevel[i] = state;
      {   // filter[i].processMultimode(o, o, patch.resonatorGeometry)
        const sv = this.filter[i], mode = patch.resonatorGeometry;
        const hpGain = mode < 0.5 ? f(-mode * 2) : f(-2 + f(mode * 2));
        const lpGain = mode < 0.5 ? f(1 - f(mode * 2)) : 0;
        const bpGain = mode < 0.5 ? 0 : f(f(mode * 2) - 1);
        for (let j = 0; j < size; j++) {
          const input = o[j], g = sv.g;
          const hp = f(f(f(f(input - f(sv.r * sv.s1)) - f(g * sv.s1)) - sv.s2) * sv.h);
          const bp = f(f(g * hp) + sv.s1);
          sv.s1 = f(f(g * hp) + bp);
          const lp = f(f(g * bp) + sv.s2);
          sv.s2 = f(f(g * bp) + lp);
          sv.hp = hp; sv.bp = bp; sv.lp = lp;
          o[j] = f(f(f(hpGain * hp) + f(bpGain * bp)) + f(lpGain * lp));
        }
      }
      let l = this.levelState;
      for (let j = 0; j < size; j++) {
        let gain = f(l * vcaEnvAmount);
        if (gain >= 1) gain = 1;
        o[j] = f(o[j] * gain);
        l = f(l + levelIncrement);
      }
      const rot = f(f(patch.resonatorPosition * patch.resonatorPosition) * f(0.001));
      const distance = patch.resonatorPosition;
      const spatializer = this.spatializer[i], speed = f(rot * ROTATION_SPEED[i]);   // spatializer.rotate(speed)
      spatializer.angle = f(spatializer.angle + speed);
      if (spatializer.angle >= 1) spatializer.angle = f(spatializer.angle - 1);
      if (spatializer.angle < 0) spatializer.angle = f(spatializer.angle + 1);
      spatializer.distance = f(distance * f(2 - distance));
      spatializer.process(o, center, sides);
    }
    this.levelState = level;
  }
}
