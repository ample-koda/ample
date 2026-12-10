// Twin of AirwindowsSaturation (src/Ample.Audio/Engine/AirwindowsSaturation.cs), sample for sample: the saturation models Density3, PurestDrive, Mackity and Tube2 of the
// Airwindows plugins of the same names (MIT licence, Chris Johnson, https://github.com/airwindows/airwindows), the double versions, no dither and no denormal noise.
// Every step is a double operation as in the C#; the knobs are rounded to float first, as the plugins hold them. @ample:saturation
import { asin, cos, sin, tan } from './engine-math.mjs';

export const MODELS = ['density3', 'purestdrive', 'mackity', 'tube2', 'peaksonly', 'desk4'];
const KNOB_NAMES = {
  density3: ['density', 'highpass', 'output', 'dry-wet'], purestdrive: ['drive'], mackity: ['in-trim', 'out-pad'], tube2: ['input', 'tube'], peaksonly: [],
  desk4: ['overdrive', 'hi-choke', 'power-sag', 'frequency', 'output-trim', 'dry-wet'],
};
const DEFAULTS = { density3: [0, 0, 1, 1], purestdrive: [0], mackity: [0.1, 1], tube2: [0.5, 0.5], peaksonly: [], desk4: [0.27, 0.18, 0.26, 0.54, 0.84, 1] };
const PI_OVER_2 = 1.5707963267948966;   // M_PI_2

export const knobNames = (model) => KNOB_NAMES[model] ?? [];
export const knobDefaults = (model) => DEFAULTS[model] ?? [];

function twoProduct(a, b) {
  const p = a * b;
  let c = 134217729 * a;
  const ah = c - (c - a), al = a - ah;
  c = 134217729 * b;
  const bh = c - (c - b), bl = b - bh;
  return [p, ((((ah * bh) - p) + (ah * bl)) + (al * bh)) + (al * bl)];
}

/** pow(x, n) of the C library for a whole n of 2 or more, correctly rounded (Dekker's exact product, as AirwindowsSaturation.ExactPow). */
export function exactPow(x, n) {
  let hi = x, lo = 0;
  for (let i = 1; i < n; i++) {
    const [ph, plain] = twoProduct(hi, x);
    const pl = plain + lo * x;
    const s = ph + pl;
    lo = pl - (s - ph);
    hi = s;
  }
  return hi + lo;
}

export class SaturationCore {
  /** model: density3, purestdrive, mackity or tube2; knobs: an array read again at every begin() (0..1, the plugin's own order). */
  constructor(model, sampleRate, knobs) {
    if (!MODELS.includes(model)) throw new Error(`not a saturation model: ${model}`);
    this.model = model;
    this.knob = knobs;
    let scale = 1;
    scale /= 44100;
    scale *= sampleRate;
    this.overallscale = scale;
    this.iir = new Float64Array(2); this.previous = new Float64Array(2);
    this.biquadA = new Float64Array(15); this.biquadB = new Float64Array(15);
    this.iirA = new Float64Array(2); this.iirB = new Float64Array(2);
    this.prev = new Float64Array(6);
    // PeaksOnly: four allpass delay lines per channel in one array (line a, b, c, d, each left then right), their write places and lengths
    // Desk4: two rings of the rectified input (left then right), their shared write place, the memories per channel
    this.deskRing = new Float64Array(20000); this.gcount = 0; this.offsetA = 1;
    this.deskGain = 0; this.gaintrim = 0; this.slewgain = 0; this.prevslew = 0; this.intensityD = 0; this.balanceA = 0; this.balanceB = 0; this.outputgain = 0; this.deskWet = 0;
    this.deskControl = new Float64Array(2); this.deskLast = new Float64Array(2); this.deskLastOut = new Float64Array(2); this.deskLastSlew = new Float64Array(2);
    this.peakBuffer = new Float64Array(8 * 1503); this.peakAt = [1, 1, 1, 1]; this.peakLength = [0, 0, 0, 0];
    this.density = 0; this.iirAmount = 0; this.output = 0; this.wet = 0; this.intensity = 0;
    this.iirAmountA = 0; this.iirAmountB = 0; this.inTrim = 0; this.outPad = 0;
    this.inputPad = 0; this.asymPad = 0; this.gainscaling = 0; this.outputscaling = 0; this.powerfactor = 0;
    if (model === 'mackity') this.mackityCoefficients(sampleRate);
    this.begin();
    this.out = [0, 0];
  }

  k(index) { return Math.fround(index < this.knob.length ? this.knob[index] : DEFAULTS[this.model][index]); }

  /** The work the plugins do once per block before their sample loop. */
  begin() {
    switch (this.model) {
      case 'density3':
        this.density = this.k(0) * 5;
        this.iirAmount = exactPow(this.k(1), 3) / this.overallscale;
        if (this.iirAmount === 0) this.iir.fill(0);
        this.output = this.k(2);
        this.wet = this.k(3);
        break;
      case 'purestdrive':
        this.intensity = this.k(0);
        break;
      case 'mackity':
        this.inTrim = this.k(0) * 10;
        this.outPad = this.k(1);
        this.inTrim *= this.inTrim;
        this.iirAmountA = 0.001860867 / this.overallscale;
        this.iirAmountB = 0.000287496 / this.overallscale;
        break;
      case 'desk4': {
        this.deskGain = (exactPow(this.k(0), 2) * 10) + 0.0001;
        this.gaintrim = (exactPow(this.k(0), 2) * 2) + 1;
        this.slewgain = (exactPow(this.k(1), 3) * 40) + 0.0001;
        this.prevslew = 0.105;
        this.intensityD = (exactPow(this.k(2), 6) * 15) + 0.0001;
        const depthA = (exactPow(this.k(3), 4) * 940) + 0.00001;
        this.offsetA = Math.trunc(depthA * this.overallscale);
        if (this.offsetA < 1) this.offsetA = 1;
        if (this.offsetA > 4880) this.offsetA = 4880;
        this.balanceB = 0.0001;
        this.slewgain *= this.overallscale;
        this.prevslew *= this.overallscale;
        this.balanceB /= this.overallscale;
        this.outputgain = this.k(4);
        this.deskWet = this.k(5);
        this.balanceA = 1 - this.balanceB;
        break;
      }
      case 'peaksonly':
        // 'good' primes, spacing out the allpasses (the plugin's (int)149.0 * overallscale is a double that is cut to an int)
        [149, 179, 191, 223].forEach((n, i) => { this.peakLength[i] = Math.min(Math.trunc(n * this.overallscale), 1502); });
        break;
      default: {
        this.inputPad = this.k(0);
        const iterations = 1 - this.k(1);
        this.powerfactor = Math.trunc((9 * iterations) + 1);
        this.asymPad = this.powerfactor;
        this.gainscaling = 1 / (this.powerfactor + 1);
        this.outputscaling = 1 + (1 / this.powerfactor);
      }
    }
  }

  reset() {
    this.iir.fill(0); this.previous.fill(0); this.iirA.fill(0); this.iirB.fill(0); this.prev.fill(0);
    this.peakBuffer.fill(0); this.peakAt = [1, 1, 1, 1];
    this.deskRing.fill(0); this.deskControl.fill(0); this.deskLast.fill(0); this.deskLastOut.fill(0); this.deskLastSlew.fill(0); this.gcount = 0;
    for (let i = 7; i < 15; i++) this.biquadA[i] = this.biquadB[i] = 0;
  }

  /** One frame in (full scale 1.0); returns [left, right] (the same array every call). */
  next(left, right) {
    const o = this.out;
    switch (this.model) {
      case 'density3': o[0] = this.density3(left, 0); o[1] = this.density3(right, 1); break;
      case 'purestdrive': o[0] = this.purest(left, 0); o[1] = this.purest(right, 1); break;
      case 'mackity': this.mackity(left, right); break;
      case 'peaksonly': this.peaks(left, right); break;
      case 'desk4': this.desk(left, right); break;
      default: this.tube(left, right);
    }
    return o;
  }

  desk(left, right) {
    if (this.gcount < 0 || this.gcount > 4900) this.gcount = 4900;
    this.out[0] = this.deskChannel(left, 0);
    this.out[1] = this.deskChannel(right, 1);
    this.gcount--;
  }

  deskChannel(input, c) {
    const dry = input, ring = c * 10000, g = this.gcount, ringBuffer = this.deskRing, offsetA = this.offsetA;
    ringBuffer[ring + g + 4900] = ringBuffer[ring + g] = Math.abs(input) * this.intensityD;
    this.deskControl[c] += ringBuffer[ring + g] / offsetA;
    this.deskControl[c] -= ringBuffer[ring + g + offsetA] / offsetA;
    this.deskControl[c] -= 0.000001;
    let clamp = 1;
    if (this.deskControl[c] < 0) this.deskControl[c] = 0;
    if (this.deskControl[c] > 1) { clamp -= this.deskControl[c] - 1; this.deskControl[c] = 1; }
    if (clamp < 0.5) clamp = 0.5;
    const thickness = ((1 - this.deskControl[c]) * 2) - 1;
    const out = Math.abs(thickness);
    let bridge = Math.abs(input);
    if (bridge > 1.57079633) bridge = 1.57079633;
    bridge = thickness > 0 ? sin(bridge) : 1 - cos(bridge);
    input = input > 0 ? (input * (1 - out)) + (bridge * out) : (input * (1 - out)) - (bridge * out);
    input *= clamp;
    let slew = input - this.deskLast[c];
    this.deskLast[c] = input;
    bridge = Math.abs(slew * this.slewgain);
    bridge = bridge > 1.57079633 ? 1 : sin(bridge);
    slew = slew > 0 ? bridge / this.slewgain : -(bridge / this.slewgain);
    input = (this.deskLastOut[c] * this.balanceA) + (this.deskLast[c] * this.balanceB) + slew;
    this.deskLastOut[c] = input;
    let comb = Math.abs(dry * this.deskLast[c]);
    if (comb > 1) comb = 1;
    input -= this.deskLastSlew[c] * comb * this.prevslew;
    this.deskLastSlew[c] = slew;
    input *= this.deskGain;
    bridge = Math.abs(input);
    bridge = bridge > 1.57079633 ? 1 : sin(bridge);
    input = input > 0 ? bridge : -bridge;
    input /= this.deskGain;
    input *= this.gaintrim;
    if (this.outputgain !== 1) input *= this.outputgain;
    if (this.deskWet !== 1) input = (input * this.deskWet) + (dry * (1 - this.deskWet));
    return input;
  }

  peaks(left, right) {
    const clipAsin = (x) => asin(Math.max(Math.min(x, 1), -1));
    let l = clipAsin(left), r = clipAsin(right);
    const buf = this.peakBuffer;
    for (let line = 0; line < 4; line++) {
      const m = this.peakLength[line], offL = line * 2 * 1503, offR = offL + 1503;
      let tmp = this.peakAt[line] - 1;
      if (tmp < 0 || tmp > m) tmp = m;
      l -= buf[offL + tmp] * 0.5;
      r -= buf[offR + tmp] * 0.5;
      buf[offL + this.peakAt[line]] = l;
      buf[offR + this.peakAt[line]] = r;
      l *= 0.5; r *= 0.5;
      let at = this.peakAt[line] - 1;
      if (at < 0 || at > m) at = m;
      this.peakAt[line] = at;
      l += buf[offL + at];
      r += buf[offR + at];
      l = clipAsin(l); r = clipAsin(r);
    }
    this.out[0] = l * 0.63679; this.out[1] = r * 0.63679;   // scale it to 0dB output at full blast
  }

  density3(input, c) {
    const dry = input;
    this.iir[c] = (this.iir[c] * (1 - this.iirAmount)) + (input * this.iirAmount);
    input -= this.iir[c];
    const density = this.density;
    let altered = input;
    if (density > 1) {
      altered = Math.max(Math.min(input * density * PI_OVER_2, PI_OVER_2), -PI_OVER_2);
      const x = altered * altered;
      let temp = altered * x;
      altered -= temp / 6; temp *= x;
      altered += temp / 120; temp *= x;
      altered -= temp / 5040; temp *= x;
      altered += temp / 362880; temp *= x;
      altered -= temp / 39916800;
    }
    if (density < 1) {
      altered = Math.max(Math.min(input, 1), -1);
      const polarity = altered;
      const x = input * altered;
      let temp = x;
      altered = temp / 2; temp *= x;
      altered -= temp / 24; temp *= x;
      altered += temp / 720; temp *= x;
      altered -= temp / 40320; temp *= x;
      altered += temp / 3628800;
      altered *= polarity < 0 ? -1 : 1;
    }
    if (density > 2) input = altered;
    else input = (input * (1 - Math.abs(density - 1))) + (altered * Math.abs(density - 1));
    return (dry * (1 - this.wet)) + (input * this.output * this.wet);
  }

  purest(input, c) {
    const dry = input;
    input = sin(input);
    const apply = Math.abs(this.previous[c] + input) / 2 * this.intensity;
    input = (dry * (1 - apply)) + (input * apply);
    this.previous[c] = sin(dry);
    return input;
  }

  mackityCoefficients(sampleRate) {
    const a = this.biquadA, b = this.biquadB;
    b[0] = a[0] = 19160 / sampleRate;
    a[1] = 0.431684981684982;
    b[1] = 1.1582298;
    let k = tan(Math.PI * a[0]);
    let norm = 1 / (1 + (k / a[1]) + (k * k));
    a[2] = k * k * norm; a[3] = 2 * a[2]; a[4] = a[2];
    a[5] = 2 * ((k * k) - 1) * norm;
    a[6] = (1 - (k / a[1]) + (k * k)) * norm;
    k = tan(Math.PI * b[0]);
    norm = 1 / (1 + (k / b[1]) + (k * k));
    b[2] = k * k * norm; b[3] = 2 * b[2]; b[4] = b[2];
    b[5] = 2 * ((k * k) - 1) * norm;
    b[6] = (1 - (k / b[1]) + (k * k)) * norm;
  }

  mackity(left, right) {
    let l = left, r = right;
    const iA = this.iirA, iB = this.iirB, a = this.biquadA, b = this.biquadB;
    if (Math.abs(iA[0]) < 1.18e-37) iA[0] = 0;
    iA[0] = (iA[0] * (1 - this.iirAmountA)) + (l * this.iirAmountA);
    l -= iA[0];
    if (Math.abs(iA[1]) < 1.18e-37) iA[1] = 0;
    iA[1] = (iA[1] * (1 - this.iirAmountA)) + (r * this.iirAmountA);
    r -= iA[1];
    if (this.inTrim !== 1) { l *= this.inTrim; r *= this.inTrim; }
    let outL = (a[2] * l) + (a[3] * a[7]) + (a[4] * a[8]) - (a[5] * a[9]) - (a[6] * a[10]);
    a[8] = a[7]; a[7] = l; l = outL; a[10] = a[9]; a[9] = l;
    let outR = (a[2] * r) + (a[3] * a[11]) + (a[4] * a[12]) - (a[5] * a[13]) - (a[6] * a[14]);
    a[12] = a[11]; a[11] = r; r = outR; a[14] = a[13]; a[13] = r;
    if (l > 1) l = 1;
    if (l < -1) l = -1;
    l -= exactPow(l, 5) * 0.1768;
    if (r > 1) r = 1;
    if (r < -1) r = -1;
    r -= exactPow(r, 5) * 0.1768;
    outL = (b[2] * l) + (b[3] * b[7]) + (b[4] * b[8]) - (b[5] * b[9]) - (b[6] * b[10]);
    b[8] = b[7]; b[7] = l; l = outL; b[10] = b[9]; b[9] = l;
    outR = (b[2] * r) + (b[3] * b[11]) + (b[4] * b[12]) - (b[5] * b[13]) - (b[6] * b[14]);
    b[12] = b[11]; b[11] = r; r = outR; b[14] = b[13]; b[13] = r;
    if (Math.abs(iB[0]) < 1.18e-37) iB[0] = 0;
    iB[0] = (iB[0] * (1 - this.iirAmountB)) + (l * this.iirAmountB);
    l -= iB[0];
    if (Math.abs(iB[1]) < 1.18e-37) iB[1] = 0;
    iB[1] = (iB[1] * (1 - this.iirAmountB)) + (r * this.iirAmountB);
    r -= iB[1];
    if (this.outPad !== 1) { l *= this.outPad; r *= this.outPad; }
    this.out[0] = l; this.out[1] = r;
  }

  tube(left, right) {
    let l = left, r = right;
    const p = this.prev, high = this.overallscale > 1.9, asym = this.asymPad, power = this.powerfactor, gain = this.gainscaling;
    if (this.inputPad < 1) { l *= this.inputPad; r *= this.inputPad; }
    if (high) {
      let stored = l; l += p[0]; p[0] = stored; l *= 0.5;
      stored = r; r += p[1]; p[1] = stored; r *= 0.5;
    }
    if (l > 1) l = 1;
    if (l < -1) l = -1;
    if (r > 1) r = 1;
    if (r < -1) r = -1;
    l /= asym;
    let sharpen = -l;
    if (sharpen > 0) sharpen = 1 + Math.sqrt(sharpen); else sharpen = 1 - Math.sqrt(-sharpen);
    l -= l * Math.abs(l) * sharpen * 0.25;
    l *= asym;
    r /= asym;
    sharpen = -r;
    if (sharpen > 0) sharpen = 1 + Math.sqrt(sharpen); else sharpen = 1 - Math.sqrt(-sharpen);
    r -= r * Math.abs(r) * sharpen * 0.25;
    r *= asym;
    let factor = l;
    for (let x = 0; x < power; x++) factor *= l;
    if ((power % 2 === 1) && (l !== 0)) factor = factor / l * Math.abs(l);
    factor *= gain;
    l -= factor;
    l *= this.outputscaling;
    factor = r;
    for (let x = 0; x < power; x++) factor *= r;
    if ((power % 2 === 1) && (r !== 0)) factor = factor / r * Math.abs(r);
    factor *= gain;
    r -= factor;
    r *= this.outputscaling;
    if (high) {
      let stored = l; l += p[2]; p[2] = stored; l *= 0.5;
      stored = r; r += p[3]; p[3] = stored; r *= 0.5;
    }
    let slew = p[4] - l;
    if (high) { const stored = l; l += p[4]; p[4] = stored; l *= 0.5; } else p[4] = l;
    if (slew > 0) slew = 1 + (Math.sqrt(slew) * 0.5); else slew = 1 - (Math.sqrt(-slew) * 0.5);
    l -= l * Math.abs(l) * slew * gain;
    if (l > 0.52) l = 0.52;
    if (l < -0.52) l = -0.52;
    l *= 1.923076923076923;
    slew = p[5] - r;
    if (high) { const stored = r; r += p[5]; p[5] = stored; r *= 0.5; } else p[5] = r;
    if (slew > 0) slew = 1 + (Math.sqrt(slew) * 0.5); else slew = 1 - (Math.sqrt(-slew) * 0.5);
    r -= r * Math.abs(r) * slew * gain;
    if (r > 0.52) r = 0.52;
    if (r < -0.52) r = -0.52;
    r *= 1.923076923076923;
    this.out[0] = l; this.out[1] = r;
  }
}
