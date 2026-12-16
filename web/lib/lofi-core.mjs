// Twin of AirwindowsLofi (src/Ample.Audio/Engine/AirwindowsLofi.cs), sample for sample: the lo-fi models of the bitcrusher block, translations of Airwindows plugins
// (MIT licence, Chris Johnson, https://github.com/airwindows/airwindows), the double versions, no dither and no denormal noise. Every step is a double operation as in the
// C#; the knobs are rounded to float first, as the plugins hold them. @ample:lofi
import { log, pow, sin } from './engine-math.mjs';
import { exactPow } from './saturation-core.mjs';

// pow(x, y) of the C library for the exponents DeRez5 uses: a whole exponent is the correctly rounded product, another one is engine-math's
const cPow = (x, y) => (y >= 2 && y <= 12 && y === Math.floor(y) ? exactPow(x, y) : pow(x, y));

export const MODELS = ['bitglitter', 'derez5', 'pockey2'];
const KNOB_NAMES = {
  bitglitter: ['input', 'glitter', 'output', 'dry-wet'],
  derez5: ['derez', 'trim', 'square', 'bright', 'bassis', 'output'],
  pockey2: ['defreq', 'derez', 'dry-wet'],
};
const DEFAULTS = { bitglitter: [0.5, 0, 0.5, 1], derez5: [1, 1, 0, 1, 0, 1], pockey2: [0, 0.66, 1] };

export const knobNames = (model) => KNOB_NAMES[model] ?? [];
export const knobDefaults = (model) => DEFAULTS[model] ?? [];

// what the plugin does with the quantising of a held sample: subtract the step until it is past zero, then take the remainder
function quantise(outputSample, rez) {
  let offset;
  if (outputSample > 0) {
    offset = outputSample;
    while (offset > 0) offset -= rez;
    outputSample -= offset;
  }
  if (outputSample < 0) {
    offset = outputSample;
    while (offset < 0) offset += rez;
    outputSample -= offset;
  }
  outputSample *= 1 - rez;
  if (Math.abs(outputSample) < rez) outputSample = 0;
  return outputSample;
}

export class LofiCore {
  /** model: bitglitter; knobs: an array read again at every begin() (0..1, the plugin's own order). */
  constructor(model, sampleRate, knobs) {
    if (!MODELS.includes(model)) throw new Error(`not a lo-fi model: ${model}`);
    this.model = model;
    this.knob = knobs;
    let scale = 1;
    scale /= 44100;
    scale *= sampleRate;
    this.overallscale = scale;
    this.ataLast = new Float64Array(2); this.ataHalfway = new Float64Array(2); this.heldA = new Float64Array(2); this.heldB = new Float64Array(2);
    this.positionA = new Float64Array(2); this.positionB = new Float64Array(2); this.lastOutput = new Float64Array(2);
    this.ingain = 0; this.outgain = 0; this.wet = 0; this.rateA = 0; this.rezA = 0; this.rateB = 0; this.rezB = 0;
    // DeRez5 (see AirwindowsLofi.cs): the bezier filters per stage and channel (index stage * 2 + channel), the de-rez points, the direction memory
    this.applyDerez = 0; this.trimDerez = 0; this.square = 0; this.brightBez = 0; this.brightTrim = 0;
    this.bassisBez = 0; this.bassisTrim = 0; this.outputLevel = 0;
    this.hmA = new Float64Array(4); this.hmB = new Float64Array(4); this.hmC = new Float64Array(4); this.hmD = new Float64Array(4);
    this.lmA = new Float64Array(4); this.lmB = new Float64Array(4); this.lmC = new Float64Array(4); this.lmD = new Float64Array(4);
    this.hmCycle = new Float64Array(2); this.lmCycle = new Float64Array(2);
    this.pointCycle = new Float64Array(2); this.pointA = new Float64Array(2); this.pointB = new Float64Array(2); this.sDerez = new Float64Array(2);
    this.lastSampleOf = new Float64Array(2); this.directionCount = new Float64Array(2); this.goingUp = [false, false];
    // Pockey2: the hold counter is shared by both channels
    this.freq = 0; this.rezFactor = 1; this.logOf255 = 0; this.pockeyPosition = 0;
    this.pockeyLast = new Float64Array(2); this.pockeyHeld = new Float64Array(2); this.pockeyPrevious = new Float64Array(2);
    this.reset();
    this.begin();
    this.out = [0, 0];
  }

  k(index) { return Math.fround(index < this.knob.length ? this.knob[index] : DEFAULTS[this.model][index]); }

  /** The work the plugins do once per block before their sample loop. */
  begin() {
    if (this.model === 'derez5') { this.beginDeRez(); return; }
    if (this.model === 'pockey2') { this.beginPockey(); return; }
    let factor = this.k(1) + 1;
    factor = exactPow(factor, 7) + 2;
    const divvy = Math.trunc(factor * this.overallscale);
    this.rateA = 1 / divvy;
    this.rezA = 0.0016666666666667;
    this.rateB = 1.61803398875 / divvy;
    this.rezB = 0.0026666666666667;
    this.ingain = pow(10, ((this.k(0) * 36) - 18) / 14);
    this.outgain = pow(10, ((this.k(2) * 36) - 18) / 14);
    this.wet = this.k(3);
  }

  reset() {
    this.ataLast.fill(0); this.ataHalfway.fill(0); this.heldA.fill(0); this.heldB.fill(0);
    this.positionA.fill(0); this.positionB.fill(0); this.lastOutput.fill(0);
    this.pockeyPosition = 0;
    for (const a of [this.pockeyLast, this.pockeyHeld, this.pockeyPrevious]) a.fill(0);
    const arrays = [this.hmA, this.hmB, this.hmC, this.hmD, this.lmA, this.lmB, this.lmC, this.lmD, this.hmCycle, this.lmCycle];
    for (const a of [...arrays, this.pointCycle, this.pointA, this.pointB, this.lastSampleOf]) a.fill(0);
    this.sDerez.fill(1); this.directionCount.fill(1); this.goingUp = [false, false];
  }

  /** One frame in (full scale 1.0); returns [left, right] (the same array every call). */
  next(left, right) {
    if (this.model === 'derez5') return this.deRez(left, right);
    if (this.model === 'pockey2') return this.pockey(left, right);
    this.out[0] = this.bitGlitter(left, 0);
    this.out[1] = this.bitGlitter(right, 1);
    return this.out;
  }

  bitGlitter(inputSample, c) {
    const drySample = inputSample;
    inputSample *= this.ingain;
    if (inputSample > 1) inputSample = 1;
    if (inputSample < -1) inputSample = -1;
    inputSample *= 1.2533141373155;
    inputSample = sin(inputSample * Math.abs(inputSample)) / (Math.abs(inputSample) === 0 ? 1 : Math.abs(inputSample));
    this.ataHalfway[c] = (inputSample + this.ataLast[c]) / 2;
    this.ataLast[c] = inputSample;

    // the raw sample (the plugin never writes its lastSample: it stays 0)
    this.positionA[c] += this.rateA;
    let outputSample = this.heldA[c];
    if (this.positionA[c] > 1) {
      this.positionA[c] -= 1;
      this.heldA[c] = (0 * this.positionA[c]) + (inputSample * (1 - this.positionA[c]));
      outputSample = (outputSample * 0.5) + (this.heldA[c] * 0.5);
    }
    inputSample = quantise(outputSample, this.rezA);

    // the interpolated sample
    this.positionB[c] += this.rateB;
    outputSample = this.heldB[c];
    if (this.positionB[c] > 1) {
      this.positionB[c] -= 1;
      this.heldB[c] = (0 * this.positionB[c]) + (this.ataHalfway[c] * (1 - this.positionB[c]));
      outputSample = (outputSample * 0.5) + (this.heldB[c] * 0.5);
    }
    this.ataHalfway[c] = quantise(outputSample, this.rezB);
    inputSample += this.ataHalfway[c];
    inputSample /= 2;
    outputSample = (inputSample * (1 - (this.wet / 2))) + (this.lastOutput[c] * (this.wet / 2));
    this.lastOutput[c] = inputSample;
    outputSample *= this.outgain;
    if (this.wet < 1) outputSample = (drySample * (1 - this.wet)) + (outputSample * this.wet);
    return outputSample;
  }

  beginDeRez() {
    this.applyDerez = 1 - cPow(this.k(0), 2 + this.overallscale);
    this.trimDerez = (1 - this.k(1)) * 16 * this.overallscale;
    this.square = 1 - cPow(this.k(2), 3);
    this.brightBez = (1 - cPow(this.k(3), 2)) * 4 * this.overallscale;
    let stepped = 999999;
    if (this.brightBez > 1) {
      stepped = Math.trunc(this.brightBez);
      this.brightBez = 0.99999999 / stepped;
    } else {
      this.brightBez = 1.1;
    }
    this.brightTrim = 1 - (this.brightBez * (stepped / (stepped + 1)));
    const bassRef = cPow(this.k(4), 4);
    this.bassisBez = (bassRef * 0.25) / this.overallscale;
    stepped = 999999;
    if (this.bassisBez > 0.000001) stepped = Math.trunc(1 / this.bassisBez);
    if (this.bassisBez > 0) this.bassisBez = 0.99999999 / stepped;
    this.bassisTrim = 1 - (this.bassisBez * (stepped / (stepped + 1)));
    this.outputLevel = this.k(5);
  }

  // the bezier brightness filter of the plugin at one stage: the first stage feeds half of the sample, the second all of it; returns [left, right]
  bright(stage, feed, inL, inR) {
    const l = stage * 2, r = l + 1, { hmA, hmB, hmC, hmD, brightBez, brightTrim } = this;
    this.hmCycle[stage] += brightBez;
    hmA[l] += inL * feed * brightBez;
    hmA[r] += inR * feed * brightBez;
    if (this.hmCycle[stage] > brightTrim) {
      hmD[l] = hmC[l]; hmC[l] = hmB[l]; hmB[l] = hmA[l] * (0.5 - (brightBez * 0.082)); hmA[l] = 0;
      hmD[r] = hmC[r]; hmC[r] = hmB[r]; hmB[r] = hmA[r] * (0.5 - (brightBez * 0.082)); hmA[r] = 0;
      this.hmCycle[stage] = 0;
    }
    const x = this.hmCycle[stage];
    inL = hmC[l] + (hmD[l] * (1 - x) * (1 - x));
    inL += (hmC[l] * 2 * (1 - x) * x) + (hmB[l] * x * x);
    inL /= brightTrim;
    inR = hmC[r] + (hmD[r] * (1 - x) * (1 - x));
    inR += (hmC[r] * 2 * (1 - x) * x) + (hmB[r] * x * x);
    inR /= brightTrim;
    return [inL, inR];
  }

  // the bezier bass filter of the plugin at one stage: what it keeps is taken from the sample
  bass(stage, inL, inR) {
    const l = stage * 2, r = l + 1, { lmA, lmB, lmC, lmD, bassisBez, bassisTrim } = this;
    this.lmCycle[stage] += bassisBez;
    lmA[l] += inL * bassisBez;
    lmA[r] += inR * bassisBez;
    if (this.lmCycle[stage] > bassisTrim) {
      lmD[l] = lmC[l]; lmC[l] = lmB[l]; lmB[l] = lmA[l] * (0.5 - (bassisBez * 0.082)); lmA[l] = 0;
      lmD[r] = lmC[r]; lmC[r] = lmB[r]; lmB[r] = lmA[r] * (0.5 - (bassisBez * 0.082)); lmA[r] = 0;
      this.lmCycle[stage] = 0;
    }
    const x = this.lmCycle[stage];
    inL -= (lmC[l] + (lmD[l] * (1 - x) * (1 - x))) * 0.5;
    inL -= ((lmC[l] * 2 * (1 - x) * x) + (lmB[l] * x * x)) * 0.5;
    inL /= bassisTrim;
    inR -= (lmC[r] + (lmD[r] * (1 - x) * (1 - x))) * 0.5;
    inR -= ((lmC[r] * 2 * (1 - x) * x) + (lmB[r] * x * x)) * 0.5;
    inR /= bassisTrim;
    return [inL, inR];
  }

  // the de-rez of one channel: hold a point for a number of samples that the run of the signal in one direction limits, and draw a line from the last point to the next
  deRezPoint(inputSample, c) {
    this.pointCycle[c] += this.sDerez[c];
    if (this.pointCycle[c] > 0.9999999) {
      this.pointA[c] = this.pointB[c];
      this.pointB[c] = inputSample;
      this.pointCycle[c] = 0;
      let stepped = 999999;
      if (this.applyDerez < 0.999999) stepped = Math.trunc(1 / (1 - this.applyDerez));
      if (stepped > this.directionCount[c]) stepped = Math.trunc(this.directionCount[c]);
      if (stepped < 1) stepped = 1;
      this.sDerez[c] = 0.99999999 / stepped;
    }
    const x = this.pointCycle[c] * this.square;
    return this.sDerez[c] > 0 ? this.pointA[c] + ((this.pointB[c] - this.pointA[c]) * x) : 0;
  }

  deRez(inL, inR) {
    const dc = this.directionCount, last = this.lastSampleOf, up = this.goingUp, step = this.applyDerez + this.trimDerez;
    if ((inL > last[0]) === up[0]) dc[0] += step; else dc[0] = this.trimDerez + 1;
    up[0] = inL > last[0]; last[0] = inL;
    if ((inR > last[1]) === up[1]) dc[1] += step; else dc[1] = this.trimDerez + 1;
    up[1] = inR > last[1]; last[1] = inR;
    if (this.brightBez < 1) [inL, inR] = this.bright(0, 0.5, inL, inR);
    if (this.bassisBez > 0) [inL, inR] = this.bass(0, inL, inR);
    if (step > 0) { inL = this.deRezPoint(inL, 0); inR = this.deRezPoint(inR, 1); }
    if (this.brightBez < 1) [inL, inR] = this.bright(1, 1, inL, inR);
    if (this.bassisBez > 0) [inL, inR] = this.bass(1, inL, inR);
    if (this.outputLevel < 1) { inL *= this.outputLevel; inR *= this.outputLevel; }
    this.out[0] = inL; this.out[1] = inR;
    return this.out;
  }

  beginPockey() {
    this.freq = Math.floor(cPow(this.k(0), 3) * 32 * this.overallscale);
    const rez = 4 + (this.k(1) * 12);
    // 2 to the whole power is exact, any other power is engine-math's (the plugin truncates it)
    this.rezFactor = rez === Math.floor(rez) ? 2 ** rez : Math.trunc(pow(2, rez));   // sample-math-ok: a whole power of two is exact
    this.wet = this.k(2);
    this.logOf255 = log(255);
  }

  pockeyEncode(x) {
    if (x > 1) x = 1;
    if (x < -1) x = -1;
    if (x > 0) x = log(1 + (255 * Math.abs(x))) / this.logOf255;
    if (x < 0) x = -log(1 + (255 * Math.abs(x))) / this.logOf255;
    return x;
  }

  pockeyDecode(x) {
    x *= this.rezFactor;
    if (x > 0) x = Math.floor(x);
    if (x < 0) x = -Math.floor(-x);
    x /= this.rezFactor;
    if (x > 1) x = 1;
    if (x < -1) x = -1;
    if (x > 0) x = (pow(256, Math.abs(x)) - 1) / 255;
    if (x < 0) x = -(pow(256, Math.abs(x)) - 1) / 255;
    return x;
  }

  pockey(dryL, dryR) {
    let inL = this.pockeyDecode(this.pockeyEncode(dryL)), inR = this.pockeyDecode(this.pockeyEncode(dryR));
    const last = this.pockeyLast, held = this.pockeyHeld, previous = this.pockeyPrevious, wet = this.wet;
    let blurL = 0.618033988749894848204586 - (Math.abs(inL - last[0]) * this.overallscale);
    if (blurL < 0) blurL = 0;
    let blurR = 0.618033988749894848204586 - (Math.abs(inR - last[1]) * this.overallscale);
    if (blurR < 0) blurR = 0;
    if (this.pockeyPosition < 1) {
      this.pockeyPosition = this.freq;
      held[0] = inL;
      held[1] = inR;
    }
    inL = held[0]; inR = held[1];
    last[0] = dryL; last[1] = dryR;
    this.pockeyPosition--;
    inL = (inL * blurL) + (previous[0] * (1 - blurL));
    inR = (inR * blurR) + (previous[1] * (1 - blurR));
    previous[0] = held[0]; previous[1] = held[1];
    if (wet !== 1) {
      inL = (inL * wet) + (dryL * (1 - wet));
      inR = (inR * wet) + (dryR * (1 - wet));
    }
    this.out[0] = inL; this.out[1] = inR;
    return this.out;
  }
}
