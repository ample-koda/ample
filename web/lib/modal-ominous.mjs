// Twin of src/Ample.Audio/Mutable/Elements/ElementsOminousVoice.cs (Elements by Emilie Gillet, MIT): the Ominous voice of the modal block (two FM
// oscillators, their filters and their place in the stereo field). Float32 steps as the C# code, so the same bits.
import { f, Svf, NaiveSvf, interpolate, interpolateWrap, clip16, LP, EXACT, FAST } from './macro-stmlib.mjs';
import * as T from './modal-tables.mjs';
import { Envelope, RISING, FALLING, GATE, toInt, toUint } from './modal-exciter.mjs';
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
  rotate(speed) {
    this.angle = f(this.angle + speed);
    if (this.angle >= 1) this.angle = f(this.angle - 1);
    if (this.angle < 0) this.angle = f(this.angle + 1);
  }
  process(source, center, sides) {
    const size = source.length, back = fit(this.behind, size), d = this.distance;
    this.filter.processBuffer(LP, source, back);
    let x = f(d * interpolateWrap(T.sine, this.angle, 4096));
    const y = f(d * interpolateWrap(T.sine, f(this.angle + 0.25), 4096));
    const backFront = f(f(f(1 + y) * 0.5) * d);
    x = f(x + f(this.fixed * f(1 - d)));
    const targetLeft = interpolateWrap(T.sine, f(f(1 + x) * 0.125), 4096);
    const targetRight = interpolateWrap(T.sine, f(f(3 + x) * 0.125), 4096);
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

function midiToIncrement(midiPitch) {
  let pitch = toInt(f(midiPitch * 256));
  pitch = 32768 + clip16((pitch - 20480) | 0);
  return f(T.midiToIncrementHigh[pitch >> 8] * T.midiToFLow[pitch & 0xff]);
}

// (uint)(long)(fm * 2^31): the low 32 bits of the integer part (a negative modulation wraps backwards)
function phaseOffset(x) {
  if (Number.isNaN(x)) return 0;
  const t = Math.trunc(x);
  if (Math.abs(t) < 2 ** 53) return Number(((t % 4294967296) + 4294967296) % 4294967296) >>> 0;
  return Number(BigInt.asUintN(32, BigInt.asIntN(64, BigInt(Math.max(-(2 ** 63), Math.min(2 ** 63 - 1024, t))))));
}

function sineFm(phase, fm) {
  phase = (phase + phaseOffset(f(fm * 2147483648))) >>> 0;
  const integral = phase >>> 20, fractional = f(((phase << 12) >>> 0) / 4294967296);
  const a = T.sine[integral], b = T.sine[integral + 1];
  return f(a + f(f(b - a) * fractional));
}

class FmOscillator {
  init() { this.fmAmount = 0; this.previousSample = 0; this.phaseCarrier = 0; this.phaseMod = 0; }
  process(frequency, ratio, feedbackAmount, targetFmAmount, externalFm, destination) {
    const size = destination.length;
    ratio = interpolate(T.fmFrequencyQuantizer, ratio, 128);
    const incCarrier = toUint(midiToIncrement(frequency)), incMod = toUint(midiToIncrement(f(frequency + ratio)));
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
      const m = sineFm(mod, f(feedbackAmount * previous));
      destination[i] = previous = sineFm(carrier, f(attenuation * f(f(m * amount) + externalFm[i])));
    }
    this.phaseCarrier = carrier; this.phaseMod = mod; this.fmAmount = amount; this.previousSample = previous;
  }
}

const ROTATION_SPEED = [1, f(1.123456)];

function midiToFrequency(midiPitch) {
  if (midiPitch < -12) midiPitch = -12;
  let pitch = toInt(f(midiPitch * 256));
  pitch = 32768 + clip16((pitch - 20480) | 0);
  return f(T.midiToFHigh[pitch >> 8] * T.midiToFLow[pitch & 0xff]);
}

export class OminousVoice {
  constructor() {
    this.externalFm = new Float32Array(UP * BLOCK); this.over = new Float32Array(UP * BLOCK); this.osc = new Float32Array(BLOCK);
    this.envelope = new Envelope();
    this.oscLevel = new Float32Array(2); this.externalFmState = [0, 0];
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
  configureEnvelope(patch) {
    const shape = patch.exciterEnvelopeShape;
    if (shape < f(0.4)) {
      const dr = f(f(f(shape * f(0.625)) + f(0.2)) * f(1.8));
      this.envelope.setAdsr(0, dr, 0, dr);
    } else if (shape < f(0.6)) {
      this.envelope.setAdsr(0, f(0.8), f(f(shape - f(0.4)) * 5), f(0.8));
    } else {
      const dr = f(f(f(f(1 - shape) * f(0.75)) + f(0.15)) * f(1.8));
      this.envelope.setAdsr(0, dr, 1, dr);
    }
  }
  upsample(i, source, destination) {
    let s = this.externalFmState[i], d = 0;
    for (let k = 0; k < source.length; k++) {
      const increment = f(f(source[k] - s) * f(1 / UP));
      for (let j = 0; j < UP; j++) { destination[d++] = s; s = f(s + increment); }
    }
    this.externalFmState[i] = s;
  }
  /** One block: `frequency` is the MIDI pitch here (not a frequency, as in the module). */
  process(patch, frequency, strength, gateIn, retrigger, blowIn, strikeIn, raw, center, sides) {
    const size = raw.length;
    const flags = this.gateFlags(gateIn, retrigger);
    this.configureEnvelope(patch);
    let level = this.envelope.process(flags);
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
    const cutoff = midiToFrequency(cutoffMidi);
    const qBump = f(patch.resonatorGeometry - f(0.6));
    const q = f(f(1.72) - f(f(qBump * qBump) * 2));
    const cutoff2 = f(cutoff * f(1 + patch.resonatorModulationOffset));
    this.filter[0].setFQ(FAST, cutoff, q);
    this.filter[1].setFQ(FAST, cutoff2, f(q * 1.25));
    center.fill(0); sides.fill(0); raw.fill(0);
    this.feedback = f(this.feedback + f(f(0.01) * f(patch.exciterBowTimbre - this.feedback)));
    frequency = f(frequency - 36);
    const fm = fit(this.externalFm, size * UP), over = fit(this.over, size * UP), o = fit(this.osc, size);
    for (let i = 0; i < 2; i++) {
      this.upsample(i, i === 0 ? blowIn : strikeIn, fm);
      let detune, ratio, amount, oscillatorLevel;
      if (i === 0) {
        detune = 0; ratio = patch.exciterBlowMeta; amount = patch.exciterBlowTimbre; oscillatorLevel = patch.exciterBlowLevel;
      } else {
        detune = interpolate(T.detuneQuantizer, patch.exciterBowLevel, 64);
        ratio = patch.exciterStrikeMeta; amount = patch.exciterStrikeTimbre; oscillatorLevel = patch.exciterStrikeLevel;
      }
      this.oscillator[i].process(f(frequency + detune), ratio, f(this.feedback * f(0.25 + f(f(0.15) * patch.exciterSignature))),
        f(f(2 - f(patch.exciterSignature * this.feedback)) * amount), fm, over);
      this.iir[i].processBuffer(LP, over, over);
      this.fir[i].process(over, o);
      let state = this.oscLevel[i];
      for (let j = 0; j < size; j++) {
        state = f(state + f(f(0.01) * f(oscillatorLevel - state)));
        o[j] = f(o[j] * state);
        raw[j] = f(raw[j] + o[j]);
      }
      this.oscLevel[i] = state;
      this.filter[i].processMultimode(o, o, patch.resonatorGeometry);
      let l = this.levelState;
      for (let j = 0; j < size; j++) {
        let gain = f(l * vcaEnvAmount);
        if (gain >= 1) gain = 1;
        o[j] = f(o[j] * gain);
        l = f(l + levelIncrement);
      }
      const rot = f(f(patch.resonatorPosition * patch.resonatorPosition) * f(0.001));
      const distance = patch.resonatorPosition;
      this.spatializer[i].rotate(f(rot * ROTATION_SPEED[i]));
      this.spatializer[i].distance = f(distance * f(2 - distance));
      this.spatializer[i].process(o, center, sides);
    }
    this.levelState = level;
  }
}
