// kCyberCity (Airwindows, MIT) as room { model kcybercity }: the JavaScript twin of ReverbKCyberCity.cs (src/Ample.Audio/Engine), statement for
// statement in doubles, the room-tone noise of the plugin included (its xorshift generator, started where the plugin starts). Same numbers as the C# model.

const d3A = 2114;
const d3B = 3309;
const d3C = 3425;
const d3D = 2083;
const d3E = 2178;
const d3F = 2990;
const d3G = 1880;
const d3H = 1903;
const d3I = 2801;
const d6A = 1903;
const d6B = 19;
const d6C = 23;
const d6D = 29;
const d6E = 830;
const d6F = 1449;
const d6G = 41;
const d6H = 43;
const d6I = 47;
const d6J = 1327;
const d6K = 2178;
const d6L = 1657;
const d6M = 2114;
const d6N = 384;
const d6O = 73;
const d6P = 79;
const d6Q = 3309;
const d6R = 2083;
const d6S = 632;
const d6T = 302;
const d6U = 239;
const d6V = 445;
const d6W = 635;
const d6X = 113;
const d6Y = 127;
const d6ZA = 131;
const d6ZB = 2990;
const d6ZC = 70;
const d6ZD = 1880;
const d6ZE = 151;
const d6ZF = 222;
const d6ZG = 24;
const d6ZH = 2801;
const d6ZI = 460;
const d6ZJ = 3425;
const d6ZK = 181;
const EARLY = [19, 23, 24, 29, 41, 43, 47, 70, 73, 79, 113, 127, 131, 151, 181, 222, 239, 302, 384, 445, 460, 632, 635, 830, 1327, 1449, 1657, 1880, 1903, 2083, 2114, 2178, 2801, 2990, 3309, 3425];
const bez_AL = 0;
const bez_AR = 1;
const bez_BL = 2;
const bez_BR = 3;
const bez_CL = 4;
const bez_CR = 5;
const bez_SampL = 6;
const bez_SampR = 7;
const bez_cycle = 8;
const early = EARLY;

function twoProduct(a, b) {
  const p = a * b;
  let c = 134217729 * a;
  const ah = c - (c - a), al = a - ah;
  c = 134217729 * b;
  const bh = c - (c - b), bl = b - bh;
  return [p, ((((ah * bh) - p) + (ah * bl)) + (al * bh)) + (al * bl)];
}

/** pow(x, 3.0) of the C library, correctly rounded (Dekker's exact product). */
export function cube(x) {
  const [h1, l1] = twoProduct(x, x);
  const [ph, plain] = twoProduct(h1, x);
  const pl = plain + l1 * x;
  const s = ph + pl;
  return s + (pl - (s - ph));
}

/** The plugin's own knob values: regen, positin, dry/wet. */
export const KCYBERCITY_DEFAULTS = [0.5, 1.0, 0.5];

export class KCyberCityModel {
  constructor() {
    // the frame in (inputs) and out (out), made once: the worklet's per-sample call passes and returns no number and makes no array (#2744)
    this.inputs = new Float64Array(2); this.out = new Float64Array(2);
    this.clear();
  }

  /** The values of a block: the knobs (0 to 1) and the rate. Safe to call again at any block (a turn keeps the tail). */
  set(regen, position, dryWet, rate) {
    const a = Math.fround(regen), b = Math.fround(position), c = Math.fround(dryWet);
    this.overallscale = 1.0;
    this.overallscale /= 44100.0;
    this.overallscale *= rate;
    this.slewsing = Math.floor(this.overallscale * 2.0);
    if (this.slewsing < 2) this.slewsing = 2;
    if (this.slewsing > 32) this.slewsing = 32;
    this.reg6n = (1.0 - cube(1.0 - a)) * 0.0013425;
    this.regenMax = 0.0013425;
    this.derez = 1.0;
    this.derez = Math.min(Math.max(this.derez / this.overallscale, 0.0005), 1.0);
    const bezFraction = Math.trunc(1.0 / this.derez);
    this.bezTrim = bezFraction / (bezFraction + 1.0);
    this.derez = 1.0 / bezFraction;
    this.bezTrim = 1.0 - (this.derez * this.bezTrim);
    this.start = Math.trunc(b * 27.0);
    this.wet = c;
  }

  /** One frame (the plugin's samples at full scale 1.0): [left, right]. */
  next(left, right) {
    return this.frame(left, right);
  }

  /** next() with the frame in this.inputs: the two outputs land in this.out (the same array each time). */
  run() { this.step(); return this.out; }

  reset() {
    this.clear();
  }

  clear() {
    this.a3AL = new Float64Array(d3A + 5);
    this.a3AR = new Float64Array(d3A + 5);
    this.a3BL = new Float64Array(d3B + 5);
    this.a3BR = new Float64Array(d3B + 5);
    this.a3CL = new Float64Array(d3C + 5);
    this.a3CR = new Float64Array(d3C + 5);
    this.a3DL = new Float64Array(d3D + 5);
    this.a3DR = new Float64Array(d3D + 5);
    this.a3EL = new Float64Array(d3E + 5);
    this.a3ER = new Float64Array(d3E + 5);
    this.a3FL = new Float64Array(d3F + 5);
    this.a3FR = new Float64Array(d3F + 5);
    this.a3GL = new Float64Array(d3G + 5);
    this.a3GR = new Float64Array(d3G + 5);
    this.a3HL = new Float64Array(d3H + 5);
    this.a3HR = new Float64Array(d3H + 5);
    this.a3IL = new Float64Array(d3I + 5);
    this.a3IR = new Float64Array(d3I + 5);
    this.a6AL = new Float64Array(d6A + 5);
    this.a6AR = new Float64Array(d6A + 5);
    this.a6BL = new Float64Array(d6B + 5);
    this.a6BR = new Float64Array(d6B + 5);
    this.a6CL = new Float64Array(d6C + 5);
    this.a6CR = new Float64Array(d6C + 5);
    this.a6DL = new Float64Array(d6D + 5);
    this.a6DR = new Float64Array(d6D + 5);
    this.a6EL = new Float64Array(d6E + 5);
    this.a6ER = new Float64Array(d6E + 5);
    this.a6FL = new Float64Array(d6F + 5);
    this.a6FR = new Float64Array(d6F + 5);
    this.a6GL = new Float64Array(d6G + 5);
    this.a6GR = new Float64Array(d6G + 5);
    this.a6HL = new Float64Array(d6H + 5);
    this.a6HR = new Float64Array(d6H + 5);
    this.a6IL = new Float64Array(d6I + 5);
    this.a6IR = new Float64Array(d6I + 5);
    this.a6JL = new Float64Array(d6J + 5);
    this.a6JR = new Float64Array(d6J + 5);
    this.a6KL = new Float64Array(d6K + 5);
    this.a6KR = new Float64Array(d6K + 5);
    this.a6LL = new Float64Array(d6L + 5);
    this.a6LR = new Float64Array(d6L + 5);
    this.a6ML = new Float64Array(d6M + 5);
    this.a6MR = new Float64Array(d6M + 5);
    this.a6NL = new Float64Array(d6N + 5);
    this.a6NR = new Float64Array(d6N + 5);
    this.a6OL = new Float64Array(d6O + 5);
    this.a6OR = new Float64Array(d6O + 5);
    this.a6PL = new Float64Array(d6P + 5);
    this.a6PR = new Float64Array(d6P + 5);
    this.a6QL = new Float64Array(d6Q + 5);
    this.a6QR = new Float64Array(d6Q + 5);
    this.a6RL = new Float64Array(d6R + 5);
    this.a6RR = new Float64Array(d6R + 5);
    this.a6SL = new Float64Array(d6S + 5);
    this.a6SR = new Float64Array(d6S + 5);
    this.a6TL = new Float64Array(d6T + 5);
    this.a6TR = new Float64Array(d6T + 5);
    this.a6UL = new Float64Array(d6U + 5);
    this.a6UR = new Float64Array(d6U + 5);
    this.a6VL = new Float64Array(d6V + 5);
    this.a6VR = new Float64Array(d6V + 5);
    this.a6WL = new Float64Array(d6W + 5);
    this.a6WR = new Float64Array(d6W + 5);
    this.a6XL = new Float64Array(d6X + 5);
    this.a6XR = new Float64Array(d6X + 5);
    this.a6YL = new Float64Array(d6Y + 5);
    this.a6YR = new Float64Array(d6Y + 5);
    this.a6ZAL = new Float64Array(d6ZA + 5);
    this.a6ZAR = new Float64Array(d6ZA + 5);
    this.a6ZBL = new Float64Array(d6ZB + 5);
    this.a6ZBR = new Float64Array(d6ZB + 5);
    this.a6ZCL = new Float64Array(d6ZC + 5);
    this.a6ZCR = new Float64Array(d6ZC + 5);
    this.a6ZDL = new Float64Array(d6ZD + 5);
    this.a6ZDR = new Float64Array(d6ZD + 5);
    this.a6ZEL = new Float64Array(d6ZE + 5);
    this.a6ZER = new Float64Array(d6ZE + 5);
    this.a6ZFL = new Float64Array(d6ZF + 5);
    this.a6ZFR = new Float64Array(d6ZF + 5);
    this.a6ZGL = new Float64Array(d6ZG + 5);
    this.a6ZGR = new Float64Array(d6ZG + 5);
    this.a6ZHL = new Float64Array(d6ZH + 5);
    this.a6ZHR = new Float64Array(d6ZH + 5);
    this.a6ZIL = new Float64Array(d6ZI + 5);
    this.a6ZIR = new Float64Array(d6ZI + 5);
    this.a6ZJL = new Float64Array(d6ZJ + 5);
    this.a6ZJR = new Float64Array(d6ZJ + 5);
    this.a6ZKL = new Float64Array(d6ZK + 5);
    this.a6ZKR = new Float64Array(d6ZK + 5);
    this.avg32L = new Float64Array(33);
    this.avg32R = new Float64Array(33);
    this.avg16L = new Float64Array(17);
    this.avg16R = new Float64Array(17);
    this.avg8L = new Float64Array(9);
    this.avg8R = new Float64Array(9);
    this.avg4L = new Float64Array(5);
    this.avg4R = new Float64Array(5);
    this.avg2L = new Float64Array(3);
    this.avg2R = new Float64Array(3);
    this.post32L = new Float64Array(33);
    this.post32R = new Float64Array(33);
    this.post16L = new Float64Array(17);
    this.post16R = new Float64Array(17);
    this.post8L = new Float64Array(9);
    this.post8R = new Float64Array(9);
    this.post4L = new Float64Array(5);
    this.post4R = new Float64Array(5);
    this.post2L = new Float64Array(3);
    this.post2R = new Float64Array(3);
    this.bez = new Float64Array(9);
    this.bez[bez_cycle] = 1.0;
    this.c3AL = 1;
    this.c3AR = 1;
    this.c3BL = 1;
    this.c3BR = 1;
    this.c3CL = 1;
    this.c3CR = 1;
    this.c3DL = 1;
    this.c3DR = 1;
    this.c3EL = 1;
    this.c3ER = 1;
    this.c3FL = 1;
    this.c3FR = 1;
    this.c3GL = 1;
    this.c3GR = 1;
    this.c3HL = 1;
    this.c3HR = 1;
    this.c3IL = 1;
    this.c3IR = 1;
    this.c6AL = 1;
    this.c6AR = 1;
    this.c6BL = 1;
    this.c6BR = 1;
    this.c6CL = 1;
    this.c6CR = 1;
    this.c6DL = 1;
    this.c6DR = 1;
    this.c6EL = 1;
    this.c6ER = 1;
    this.c6FL = 1;
    this.c6FR = 1;
    this.c6GL = 1;
    this.c6GR = 1;
    this.c6HL = 1;
    this.c6HR = 1;
    this.c6IL = 1;
    this.c6IR = 1;
    this.c6JL = 1;
    this.c6JR = 1;
    this.c6KL = 1;
    this.c6KR = 1;
    this.c6LL = 1;
    this.c6LR = 1;
    this.c6ML = 1;
    this.c6MR = 1;
    this.c6NL = 1;
    this.c6NR = 1;
    this.c6OL = 1;
    this.c6OR = 1;
    this.c6PL = 1;
    this.c6PR = 1;
    this.c6QL = 1;
    this.c6QR = 1;
    this.c6RL = 1;
    this.c6RR = 1;
    this.c6SL = 1;
    this.c6SR = 1;
    this.c6TL = 1;
    this.c6TR = 1;
    this.c6UL = 1;
    this.c6UR = 1;
    this.c6VL = 1;
    this.c6VR = 1;
    this.c6WL = 1;
    this.c6WR = 1;
    this.c6XL = 1;
    this.c6XR = 1;
    this.c6YL = 1;
    this.c6YR = 1;
    this.c6ZAL = 1;
    this.c6ZAR = 1;
    this.c6ZBL = 1;
    this.c6ZBR = 1;
    this.c6ZCL = 1;
    this.c6ZCR = 1;
    this.c6ZDL = 1;
    this.c6ZDR = 1;
    this.c6ZEL = 1;
    this.c6ZER = 1;
    this.c6ZFL = 1;
    this.c6ZFR = 1;
    this.c6ZGL = 1;
    this.c6ZGR = 1;
    this.c6ZHL = 1;
    this.c6ZHR = 1;
    this.c6ZIL = 1;
    this.c6ZIR = 1;
    this.c6ZJL = 1;
    this.c6ZJR = 1;
    this.c6ZKL = 1;
    this.c6ZKR = 1;
    this.ld3G = EARLY[27];
    this.ld3H = EARLY[28];
    this.ld3D = EARLY[29];
    this.ld3A = EARLY[30];
    this.ld3E = EARLY[31];
    this.ld3I = EARLY[32];
    this.ld3F = EARLY[33];
    this.ld3B = EARLY[34];
    this.ld3C = EARLY[35];
    this.earlyZero = 0; this.avgPos = 0; this.roomTimerL = 0; this.roomTimerR = 0;
    this.f6AL = 0.0;
    this.f6BL = 0.0;
    this.f6CL = 0.0;
    this.f6DL = 0.0;
    this.f6EL = 0.0;
    this.f6FL = 0.0;
    this.f6FR = 0.0;
    this.f6LR = 0.0;
    this.f6RR = 0.0;
    this.f6XR = 0.0;
    this.f6ZER = 0.0;
    this.f6ZKR = 0.0;
    this.avg6L = 0.0;
    this.avg6R = 0.0;
    this.lastDarkL = 0.0;
    this.lastDarkR = 0.0;
    this.roomNoiseL = 0.0;
    this.roomNoiseR = 0.0006;
    this.fpdL = 2490677913;
    this.fpdR = 3448036410;
  }

  frame(left, right) { this.inputs[0] = left; this.inputs[1] = right; this.step(); return [this.out[0], this.out[1]]; }

  step() {
      let inputSampleL = this.inputs[0], inputSampleR = this.inputs[1];
      if (Math.abs(inputSampleL)<1.18e-23) inputSampleL = this.fpdL * 1.18e-17;
      if (Math.abs(inputSampleR)<1.18e-23) inputSampleR = this.fpdR * 1.18e-17;
      let drySampleL = inputSampleL;
      let drySampleR = inputSampleR;
      this.bez[bez_cycle] += this.derez;
      this.bez[bez_SampL] += (inputSampleL * this.derez);
      this.bez[bez_SampR] += (inputSampleR * this.derez);
      if (this.bez[bez_cycle] > 1.0) {
        this.bez[bez_cycle] = 0.0;
        let earlyFloor = Math.abs(inputSampleL) + Math.abs(inputSampleR);
        switch(this.earlyZero){
          case 0:
            earlyFloor = earlyFloor + Math.abs(this.a3AL[this.c3AL]) + Math.abs(this.a3AR[this.c3AR]);
            if (this.ld3A != early[this.start+3] && earlyFloor < 0.06125)
            {
              for(let x = 0; x < d3A+2; x++) {this.a3AL[x] = 0.0; this.a3AR[x] = 0.0;}
              this.ld3A = early[this.start+3];
            } break;
          case 1:
            earlyFloor = earlyFloor + Math.abs(this.a3BL[this.c3BL]) + Math.abs(this.a3BR[this.c3BR]);
            if (this.ld3B != early[this.start+7] && earlyFloor < 0.06125)
            {
              for(let x = 0; x < d3B+2; x++) {this.a3BL[x] = 0.0; this.a3BR[x] = 0.0;}
              this.ld3B = early[this.start+7];
            } break;
          case 2:
            earlyFloor = earlyFloor + Math.abs(this.a3CL[this.c3CL]) + Math.abs(this.a3CR[this.c3CR]);
            if (this.ld3C != early[this.start+8] && earlyFloor < 0.06125)
            {
              for(let x = 0; x < d3C+2; x++) {this.a3CL[x] = 0.0; this.a3CR[x] = 0.0;}
              this.ld3C = early[this.start+8];
            } break;
          case 3:
            earlyFloor = earlyFloor + Math.abs(this.a3DL[this.c3DL]) + Math.abs(this.a3DR[this.c3DR]);
            if (this.ld3D != early[this.start+2] && earlyFloor < 0.06125)
            {
              for(let x = 0; x < d3D+2; x++) {this.a3DL[x] = 0.0; this.a3DR[x] = 0.0;}
              this.ld3D = early[this.start+2];
            } break;
          case 4:
            earlyFloor = earlyFloor + Math.abs(this.a3EL[this.c3EL]) + Math.abs(this.a3ER[this.c3ER]);
            if (this.ld3E != early[this.start+4] && earlyFloor < 0.06125)
            {
              for(let x = 0; x < d3E+2; x++) {this.a3EL[x] = 0.0; this.a3ER[x] = 0.0;}
              this.ld3E = early[this.start+4];
            } break;
          case 5:
            earlyFloor = earlyFloor + Math.abs(this.a3FL[this.c3FL]) + Math.abs(this.a3FR[this.c3FR]);
            if (this.ld3F != early[this.start+6] && earlyFloor < 0.06125)
            {
              for(let x = 0; x < d3F+2; x++) {this.a3FL[x] = 0.0; this.a3FR[x] = 0.0;}
              this.ld3F = early[this.start+6];
            } break;
          case 6:
            earlyFloor = earlyFloor + Math.abs(this.a3GL[this.c3GL]) + Math.abs(this.a3GR[this.c3GR]);
            if (this.ld3G != early[this.start] && earlyFloor < 0.06125)
            {
              for(let x = 0; x < d3G+2; x++) {this.a3GL[x] = 0.0; this.a3GR[x] = 0.0;}
              this.ld3G = early[this.start];
            } break;
          case 7:
            earlyFloor = earlyFloor + Math.abs(this.a3HL[this.c3HL]) + Math.abs(this.a3HR[this.c3HR]);
            if (this.ld3H != early[this.start+1] && earlyFloor < 0.06125)
            {
              for(let x = 0; x < d3H+2; x++) {this.a3HL[x] = 0.0; this.a3HR[x] = 0.0;}
              this.ld3H = early[this.start+1];
            } break;
          case 8:
            earlyFloor = earlyFloor + Math.abs(this.a3IL[this.c3IL]) + Math.abs(this.a3IR[this.c3IR]);
            if (this.ld3I != early[this.start+5] && earlyFloor < 0.06125)
            {
              for(let x = 0; x < d3I+2; x++) {this.a3IL[x] = 0.0; this.a3IR[x] = 0.0;}
              this.ld3I = early[this.start+5];
            } break;
        }
        this.earlyZero++; if (this.earlyZero > 8) this.earlyZero = 0;
        inputSampleL = (this.bez[bez_SampL]);
        inputSampleR = (this.bez[bez_SampR]);
        this.a3AL[this.c3AL] = inputSampleL;
        this.a3BL[this.c3BL] = inputSampleL;
        this.a3CL[this.c3CL] = inputSampleL;
        this.a3CR[this.c3CR] = inputSampleR;
        this.a3FR[this.c3FR] = inputSampleR;
        this.a3IR[this.c3IR] = inputSampleR;
        this.c3AL++; if (this.c3AL > this.ld3A) this.c3AL = 0;
        this.c3BL++; if (this.c3BL > this.ld3B) this.c3BL = 0;
        this.c3CL++; if (this.c3CL > this.ld3C) this.c3CL = 0;
        this.c3CR++; if (this.c3CR > this.ld3C) this.c3CR = 0;
        this.c3FR++; if (this.c3FR > this.ld3F) this.c3FR = 0;
        this.c3IR++; if (this.c3IR > this.ld3I) this.c3IR = 0;
        let hA = this.a3AL[this.c3AL-((this.c3AL > this.ld3A)?this.c3AL+1:0)];
        let hB = this.a3BL[this.c3BL-((this.c3BL > this.ld3B)?this.c3BL+1:0)];
        let hC = this.a3CL[this.c3CL-((this.c3CL > this.ld3C)?this.c3CL+1:0)];
        let hD = this.a3CR[this.c3CR-((this.c3CR > this.ld3C)?this.c3CR+1:0)];
        let hE = this.a3FR[this.c3FR-((this.c3FR > this.ld3F)?this.c3FR+1:0)];
        let hF = this.a3IR[this.c3IR-((this.c3IR > this.ld3I)?this.c3IR+1:0)];
        this.a3DL[this.c3DL] = (((hB + hC) * -2.0) + hA);
        this.a3EL[this.c3EL] = (((hA + hC) * -2.0) + hB);
        this.a3FL[this.c3FL] = (((hA + hB) * -2.0) + hC);
        this.a3BR[this.c3BR] = (((hE + hF) * -2.0) + hD);
        this.a3ER[this.c3ER] = (((hD + hF) * -2.0) + hE);
        this.a3HR[this.c3HR] = (((hD + hE) * -2.0) + hF);
        this.c3DL++; if (this.c3DL > this.ld3D) this.c3DL = 0;
        this.c3EL++; if (this.c3EL > this.ld3E) this.c3EL = 0;
        this.c3FL++; if (this.c3FL > this.ld3F) this.c3FL = 0;
        this.c3BR++; if (this.c3BR > this.ld3B) this.c3BR = 0;
        this.c3ER++; if (this.c3ER > this.ld3E) this.c3ER = 0;
        this.c3HR++; if (this.c3HR > this.ld3H) this.c3HR = 0;
        hA = this.a3DL[this.c3DL-((this.c3DL > this.ld3D)?this.c3DL+1:0)];
        hB = this.a3EL[this.c3EL-((this.c3EL > this.ld3E)?this.c3EL+1:0)];
        hC = this.a3FL[this.c3FL-((this.c3FL > this.ld3F)?this.c3FL+1:0)];
        hD = this.a3BR[this.c3BR-((this.c3BR > this.ld3B)?this.c3BR+1:0)];
        hE = this.a3ER[this.c3ER-((this.c3ER > this.ld3E)?this.c3ER+1:0)];
        hF = this.a3HR[this.c3HR-((this.c3HR > this.ld3H)?this.c3HR+1:0)];
        this.a3GL[this.c3GL] = (((hB + hC) * -2.0) + hA);
        this.a3HL[this.c3HL] = (((hA + hC) * -2.0) + hB);
        this.a3IL[this.c3IL] = (((hA + hB) * -2.0) + hC);
        this.a3AR[this.c3AR] = (((hE + hF) * -2.0) + hD);
        this.a3DR[this.c3DR] = (((hD + hF) * -2.0) + hE);
        this.a3GR[this.c3GR] = (((hD + hE) * -2.0) + hF);
        this.c3GL++; if (this.c3GL > this.ld3G) this.c3GL = 0;
        this.c3HL++; if (this.c3HL > this.ld3H) this.c3HL = 0;
        this.c3IL++; if (this.c3IL > this.ld3I) this.c3IL = 0;
        this.c3AR++; if (this.c3AR > this.ld3A) this.c3AR = 0;
        this.c3DR++; if (this.c3DR > this.ld3D) this.c3DR = 0;
        this.c3GR++; if (this.c3GR > this.ld3G) this.c3GR = 0;
        hA = this.a3GL[this.c3GL-((this.c3GL > this.ld3G)?this.c3GL+1:0)];
        hB = this.a3HL[this.c3HL-((this.c3HL > this.ld3H)?this.c3HL+1:0)];
        hC = this.a3IL[this.c3IL-((this.c3IL > this.ld3I)?this.c3IL+1:0)];
        hD = this.a3AR[this.c3AR-((this.c3AR > this.ld3A)?this.c3AR+1:0)];
        hE = this.a3DR[this.c3DR-((this.c3DR > this.ld3D)?this.c3DR+1:0)];
        hF = this.a3GR[this.c3GR-((this.c3GR > this.ld3G)?this.c3GR+1:0)];
        let earlyReflectionL = (((hB + hC) * -2.0) + hA)*-0.0625;
        let earlyReflectionR = (((hE + hF) * -2.0) + hD)*-0.0625;
        let applyNonlin = 1.0-Math.min(Math.max(Math.abs(inputSampleL),Math.abs(inputSampleR)),1.0);
        applyNonlin = 1.0-(applyNonlin*applyNonlin*applyNonlin);
        inputSampleL -= earlyReflectionL;
        inputSampleR -= earlyReflectionR;
        this.roomTimerL++;
        if (this.roomTimerL > 19) {
          this.roomTimerL = 0;
          if (this.roomNoiseL > 0.0) this.roomNoiseL -= Math.abs((this.fpdL / 4294967295.0)-0.5)*0.08625;
          else this.roomNoiseL += Math.abs((this.fpdL / 4294967295.0)-0.5)*0.08625;
        } else this.roomNoiseL += ((this.fpdL / 4294967295.0)-0.5)*0.08625;
        this.roomTimerR++;
        if (this.roomTimerR > 7) {
          this.roomTimerR = 0;
          if (this.roomNoiseR > Math.min(this.reg6n+(applyNonlin*0.00058),this.regenMax)) this.roomNoiseR -= Math.abs((this.fpdR / 4294967295.0)-0.5)*0.000021;
          else this.roomNoiseR += Math.abs((this.fpdR / 4294967295.0)-0.5)*0.000021;
        } else this.roomNoiseR += ((this.fpdR / 4294967295.0)-0.5)*0.000021;
        this.a6AL[this.c6AL] = inputSampleL + ((this.f6BL+this.roomNoiseL) * this.roomNoiseR);
        this.a6BL[this.c6BL] = inputSampleL + (this.f6CL * this.roomNoiseR);
        this.a6CL[this.c6CL] = inputSampleL + (this.f6DL * this.roomNoiseR);
        this.a6DL[this.c6DL] = inputSampleL + (this.f6EL * this.roomNoiseR);
        this.a6EL[this.c6EL] = inputSampleL + (this.f6FL * this.roomNoiseR);
        this.a6FL[this.c6FL] = inputSampleL + (this.f6AL * this.roomNoiseR);
        this.a6FR[this.c6FR] = inputSampleR + ((this.f6LR+this.roomNoiseL) * this.roomNoiseR);
        this.a6LR[this.c6LR] = inputSampleR + (this.f6RR * this.roomNoiseR);
        this.a6RR[this.c6RR] = inputSampleR + (this.f6XR * this.roomNoiseR);
        this.a6XR[this.c6XR] = inputSampleR + (this.f6ZER * this.roomNoiseR);
        this.a6ZER[this.c6ZER] = inputSampleR + (this.f6ZKR * this.roomNoiseR);
        this.a6ZKR[this.c6ZKR] = inputSampleR + (this.f6FR * this.roomNoiseR);
        this.c6AL++; if (this.c6AL > d6A) this.c6AL = 0;
        this.c6BL++; if (this.c6BL > d6B) this.c6BL = 0;
        this.c6CL++; if (this.c6CL > d6C) this.c6CL = 0;
        this.c6DL++; if (this.c6DL > d6D) this.c6DL = 0;
        this.c6EL++; if (this.c6EL > d6E) this.c6EL = 0;
        this.c6FL++; if (this.c6FL > d6F) this.c6FL = 0;
        hA = this.a6AL[this.c6AL-((this.c6AL > d6A)?d6A+1:0)];
        hB = this.a6BL[this.c6BL-((this.c6BL > d6B)?d6B+1:0)];
        hC = this.a6CL[this.c6CL-((this.c6CL > d6C)?d6C+1:0)];
        hD = this.a6DL[this.c6DL-((this.c6DL > d6D)?d6D+1:0)];
        hE = this.a6EL[this.c6EL-((this.c6EL > d6E)?d6E+1:0)];
        hF = this.a6FL[this.c6FL-((this.c6FL > d6F)?d6F+1:0)];
        this.a6GL[this.c6GL] = ((hA*2.0) - (hB + hC + hD + hE + hF));
        this.a6HL[this.c6HL] = ((hB*2.0) - (hA + hC + hD + hE + hF));
        this.a6IL[this.c6IL] = ((hC*2.0) - (hA + hB + hD + hE + hF));
        this.a6JL[this.c6JL] = ((hD*2.0) - (hA + hB + hC + hE + hF));
        this.a6KL[this.c6KL] = ((hE*2.0) - (hA + hB + hC + hD + hF));
        this.a6LL[this.c6LL] = ((hF*2.0) - (hA + hB + hC + hD + hE));
        this.c6GL++; if (this.c6GL > d6G) this.c6GL = 0;
        this.c6HL++; if (this.c6HL > d6H) this.c6HL = 0;
        this.c6IL++; if (this.c6IL > d6I) this.c6IL = 0;
        this.c6JL++; if (this.c6JL > d6J) this.c6JL = 0;
        this.c6KL++; if (this.c6KL > d6K) this.c6KL = 0;
        this.c6LL++; if (this.c6LL > d6L) this.c6LL = 0;
        hA = this.a6GL[this.c6GL-((this.c6GL > d6G)?d6G+1:0)];
        hB = this.a6HL[this.c6HL-((this.c6HL > d6H)?d6H+1:0)];
        hC = this.a6IL[this.c6IL-((this.c6IL > d6I)?d6I+1:0)];
        hD = this.a6JL[this.c6JL-((this.c6JL > d6J)?d6J+1:0)];
        hE = this.a6KL[this.c6KL-((this.c6KL > d6K)?d6K+1:0)];
        hF = this.a6LL[this.c6LL-((this.c6LL > d6L)?d6L+1:0)];
        this.a6ML[this.c6ML] = ((hA*2.0) - (hB + hC + hD + hE + hF));
        this.a6NL[this.c6NL] = ((hB*2.0) - (hA + hC + hD + hE + hF));
        this.a6OL[this.c6OL] = ((hC*2.0) - (hA + hB + hD + hE + hF));
        this.a6PL[this.c6PL] = ((hD*2.0) - (hA + hB + hC + hE + hF));
        this.a6QL[this.c6QL] = ((hE*2.0) - (hA + hB + hC + hD + hF));
        this.a6RL[this.c6RL] = ((hF*2.0) - (hA + hB + hC + hD + hE));
        this.c6ML++; if (this.c6ML > d6M) this.c6ML = 0;
        this.c6NL++; if (this.c6NL > d6N) this.c6NL = 0;
        this.c6OL++; if (this.c6OL > d6O) this.c6OL = 0;
        this.c6PL++; if (this.c6PL > d6P) this.c6PL = 0;
        this.c6QL++; if (this.c6QL > d6Q) this.c6QL = 0;
        this.c6RL++; if (this.c6RL > d6R) this.c6RL = 0;
        hA = this.a6ML[this.c6ML-((this.c6ML > d6M)?d6M+1:0)];
        hB = this.a6NL[this.c6NL-((this.c6NL > d6N)?d6N+1:0)];
        hC = this.a6OL[this.c6OL-((this.c6OL > d6O)?d6O+1:0)];
        hD = this.a6PL[this.c6PL-((this.c6PL > d6P)?d6P+1:0)];
        hE = this.a6QL[this.c6QL-((this.c6QL > d6Q)?d6Q+1:0)];
        hF = this.a6RL[this.c6RL-((this.c6RL > d6R)?d6R+1:0)];
        this.a6SL[this.c6SL] = ((hA*2.0) - (hB + hC + hD + hE + hF));
        this.a6TL[this.c6TL] = ((hB*2.0) - (hA + hC + hD + hE + hF));
        this.a6UL[this.c6UL] = ((hC*2.0) - (hA + hB + hD + hE + hF));
        this.a6VL[this.c6VL] = ((hD*2.0) - (hA + hB + hC + hE + hF));
        this.a6WL[this.c6WL] = ((hE*2.0) - (hA + hB + hC + hD + hF));
        this.a6XL[this.c6XL] = ((hF*2.0) - (hA + hB + hC + hD + hE));
        this.c6SL++; if (this.c6SL > d6S) this.c6SL = 0;
        this.c6TL++; if (this.c6TL > d6T) this.c6TL = 0;
        this.c6UL++; if (this.c6UL > d6U) this.c6UL = 0;
        this.c6VL++; if (this.c6VL > d6V) this.c6VL = 0;
        this.c6WL++; if (this.c6WL > d6W) this.c6WL = 0;
        this.c6XL++; if (this.c6XL > d6X) this.c6XL = 0;
        hA = this.a6SL[this.c6SL-((this.c6SL > d6S)?d6S+1:0)];
        hB = this.a6TL[this.c6TL-((this.c6TL > d6T)?d6T+1:0)];
        hC = this.a6UL[this.c6UL-((this.c6UL > d6U)?d6U+1:0)];
        hD = this.a6VL[this.c6VL-((this.c6VL > d6V)?d6V+1:0)];
        hE = this.a6WL[this.c6WL-((this.c6WL > d6W)?d6W+1:0)];
        hF = this.a6XL[this.c6XL-((this.c6XL > d6X)?d6X+1:0)];
        this.a6YL[this.c6YL] = ((hA*2.0) - (hB + hC + hD + hE + hF));
        this.a6ZAL[this.c6ZAL] = ((hB*2.0) - (hA + hC + hD + hE + hF));
        this.a6ZBL[this.c6ZBL] = ((hC*2.0) - (hA + hB + hD + hE + hF));
        this.a6ZCL[this.c6ZCL] = ((hD*2.0) - (hA + hB + hC + hE + hF));
        this.a6ZDL[this.c6ZDL] = ((hE*2.0) - (hA + hB + hC + hD + hF));
        this.a6ZEL[this.c6ZEL] = ((hF*2.0) - (hA + hB + hC + hD + hE));
        this.c6YL++; if (this.c6YL > d6Y) this.c6YL = 0;
        this.c6ZAL++; if (this.c6ZAL > d6ZA) this.c6ZAL = 0;
        this.c6ZBL++; if (this.c6ZBL > d6ZB) this.c6ZBL = 0;
        this.c6ZCL++; if (this.c6ZCL > d6ZC) this.c6ZCL = 0;
        this.c6ZDL++; if (this.c6ZDL > d6ZD) this.c6ZDL = 0;
        this.c6ZEL++; if (this.c6ZEL > d6ZE) this.c6ZEL = 0;
        hA = this.a6YL[this.c6YL-((this.c6YL > d6Y)?d6Y+1:0)];
        hB = this.a6ZAL[this.c6ZAL-((this.c6ZAL > d6ZA)?d6ZA+1:0)];
        hC = this.a6ZBL[this.c6ZBL-((this.c6ZBL > d6ZB)?d6ZB+1:0)];
        hD = this.a6ZCL[this.c6ZCL-((this.c6ZCL > d6ZC)?d6ZC+1:0)];
        hE = this.a6ZDL[this.c6ZDL-((this.c6ZDL > d6ZD)?d6ZD+1:0)];
        hF = this.a6ZEL[this.c6ZEL-((this.c6ZEL > d6ZE)?d6ZE+1:0)];
        this.a6ZFL[this.c6ZFL] = ((hA*2.0) - (hB + hC + hD + hE + hF));
        this.a6ZGL[this.c6ZGL] = ((hB*2.0) - (hA + hC + hD + hE + hF));
        this.a6ZHL[this.c6ZHL] = ((hC*2.0) - (hA + hB + hD + hE + hF));
        this.a6ZIL[this.c6ZIL] = ((hD*2.0) - (hA + hB + hC + hE + hF));
        this.a6ZJL[this.c6ZJL] = ((hE*2.0) - (hA + hB + hC + hD + hF));
        this.a6ZKL[this.c6ZKL] = ((hF*2.0) - (hA + hB + hC + hD + hE));
        this.c6ZFL++; if (this.c6ZFL > d6ZF) this.c6ZFL = 0;
        this.c6ZGL++; if (this.c6ZGL > d6ZG) this.c6ZGL = 0;
        this.c6ZHL++; if (this.c6ZHL > d6ZH) this.c6ZHL = 0;
        this.c6ZIL++; if (this.c6ZIL > d6ZI) this.c6ZIL = 0;
        this.c6ZJL++; if (this.c6ZJL > d6ZJ) this.c6ZJL = 0;
        this.c6ZKL++; if (this.c6ZKL > d6ZK) this.c6ZKL = 0;
        hA = this.a6ZFL[this.c6ZFL-((this.c6ZFL > d6ZF)?d6ZF+1:0)];
        hB = this.a6ZGL[this.c6ZGL-((this.c6ZGL > d6ZG)?d6ZG+1:0)];
        hC = this.a6ZHL[this.c6ZHL-((this.c6ZHL > d6ZH)?d6ZH+1:0)];
        hD = this.a6ZIL[this.c6ZIL-((this.c6ZIL > d6ZI)?d6ZI+1:0)];
        hE = this.a6ZJL[this.c6ZJL-((this.c6ZJL > d6ZJ)?d6ZJ+1:0)];
        hF = this.a6ZKL[this.c6ZKL-((this.c6ZKL > d6ZK)?d6ZK+1:0)];
        this.f6FR = (((hA*2.0) - (hB + hC + hD + hE + hF))+this.avg6R)*0.5;
        this.avg6R = ((hA*2.0) - (hB + hC + hD + hE + hF));
        this.f6LR = ((hB*2.0) - (hA + hC + hD + hE + hF));
        this.f6RR = ((hC*2.0) - (hA + hB + hD + hE + hF));
        this.f6XR = ((hD*2.0) - (hA + hB + hC + hE + hF));
        this.f6ZER = ((hE*2.0) - (hA + hB + hC + hD + hF));
        this.f6ZKR = ((hF*2.0) - (hA + hB + hC + hD + hE));
        inputSampleL = ((hA*2.0) - (hB + hC + hD + hE + hF))*0.001953125;
        this.c6FR++; if (this.c6FR > d6F) this.c6FR = 0;
        this.c6LR++; if (this.c6LR > d6L) this.c6LR = 0;
        this.c6RR++; if (this.c6RR > d6R) this.c6RR = 0;
        this.c6XR++; if (this.c6XR > d6X) this.c6XR = 0;
        this.c6ZER++; if (this.c6ZER > d6ZE) this.c6ZER = 0;
        this.c6ZKR++; if (this.c6ZKR > d6ZK) this.c6ZKR = 0;
        hA = this.a6FR[this.c6FR-((this.c6FR > d6F)?d6F+1:0)];
        hB = this.a6LR[this.c6LR-((this.c6LR > d6L)?d6L+1:0)];
        hC = this.a6RR[this.c6RR-((this.c6RR > d6R)?d6R+1:0)];
        hD = this.a6XR[this.c6XR-((this.c6XR > d6X)?d6X+1:0)];
        hE = this.a6ZER[this.c6ZER-((this.c6ZER > d6ZE)?d6ZE+1:0)];
        hF = this.a6ZKR[this.c6ZKR-((this.c6ZKR > d6ZK)?d6ZK+1:0)];
        this.a6ER[this.c6ER] = ((hA*2.0) - (hB + hC + hD + hE + hF));
        this.a6KR[this.c6KR] = ((hB*2.0) - (hA + hC + hD + hE + hF));
        this.a6QR[this.c6QR] = ((hC*2.0) - (hA + hB + hD + hE + hF));
        this.a6WR[this.c6WR] = ((hD*2.0) - (hA + hB + hC + hE + hF));
        this.a6ZDR[this.c6ZDR] = ((hE*2.0) - (hA + hB + hC + hD + hF));
        this.a6ZJR[this.c6ZJR] = ((hF*2.0) - (hA + hB + hC + hD + hE));
        this.c6ER++; if (this.c6ER > d6E) this.c6ER = 0;
        this.c6KR++; if (this.c6KR > d6K) this.c6KR = 0;
        this.c6QR++; if (this.c6QR > d6Q) this.c6QR = 0;
        this.c6WR++; if (this.c6WR > d6W) this.c6WR = 0;
        this.c6ZDR++; if (this.c6ZDR > d6ZD) this.c6ZDR = 0;
        this.c6ZJR++; if (this.c6ZJR > d6ZJ) this.c6ZJR = 0;
        hA = this.a6ER[this.c6ER-((this.c6ER > d6E)?d6E+1:0)];
        hB = this.a6KR[this.c6KR-((this.c6KR > d6K)?d6K+1:0)];
        hC = this.a6QR[this.c6QR-((this.c6QR > d6Q)?d6Q+1:0)];
        hD = this.a6WR[this.c6WR-((this.c6WR > d6W)?d6W+1:0)];
        hE = this.a6ZDR[this.c6ZDR-((this.c6ZDR > d6ZD)?d6ZD+1:0)];
        hF = this.a6ZJR[this.c6ZJR-((this.c6ZJR > d6ZJ)?d6ZJ+1:0)];
        this.a6DR[this.c6DR] = ((hA*2.0) - (hB + hC + hD + hE + hF));
        this.a6JR[this.c6JR] = ((hB*2.0) - (hA + hC + hD + hE + hF));
        this.a6PR[this.c6PR] = ((hC*2.0) - (hA + hB + hD + hE + hF));
        this.a6VR[this.c6VR] = ((hD*2.0) - (hA + hB + hC + hE + hF));
        this.a6ZCR[this.c6ZCR] = ((hE*2.0) - (hA + hB + hC + hD + hF));
        this.a6ZIR[this.c6ZIR] = ((hF*2.0) - (hA + hB + hC + hD + hE));
        this.c6DR++; if (this.c6DR > d6D) this.c6DR = 0;
        this.c6JR++; if (this.c6JR > d6J) this.c6JR = 0;
        this.c6PR++; if (this.c6PR > d6P) this.c6PR = 0;
        this.c6VR++; if (this.c6VR > d6V) this.c6VR = 0;
        this.c6ZCR++; if (this.c6ZCR > d6ZC) this.c6ZCR = 0;
        this.c6ZIR++; if (this.c6ZIR > d6ZI) this.c6ZIR = 0;
        hA = this.a6DR[this.c6DR-((this.c6DR > d6D)?d6D+1:0)];
        hB = this.a6JR[this.c6JR-((this.c6JR > d6J)?d6J+1:0)];
        hC = this.a6PR[this.c6PR-((this.c6PR > d6P)?d6P+1:0)];
        hD = this.a6VR[this.c6VR-((this.c6VR > d6V)?d6V+1:0)];
        hE = this.a6ZCR[this.c6ZCR-((this.c6ZCR > d6ZC)?d6ZC+1:0)];
        hF = this.a6ZIR[this.c6ZIR-((this.c6ZIR > d6ZI)?d6ZI+1:0)];
        this.a6CR[this.c6CR] = ((hA*2.0) - (hB + hC + hD + hE + hF));
        this.a6IR[this.c6IR] = ((hB*2.0) - (hA + hC + hD + hE + hF));
        this.a6OR[this.c6OR] = ((hC*2.0) - (hA + hB + hD + hE + hF));
        this.a6UR[this.c6UR] = ((hD*2.0) - (hA + hB + hC + hE + hF));
        this.a6ZBR[this.c6ZBR] = ((hE*2.0) - (hA + hB + hC + hD + hF));
        this.a6ZHR[this.c6ZHR] = ((hF*2.0) - (hA + hB + hC + hD + hE));
        this.c6CR++; if (this.c6CR > d6C) this.c6CR = 0;
        this.c6IR++; if (this.c6IR > d6I) this.c6IR = 0;
        this.c6OR++; if (this.c6OR > d6O) this.c6OR = 0;
        this.c6UR++; if (this.c6UR > d6U) this.c6UR = 0;
        this.c6ZBR++; if (this.c6ZBR > d6ZB) this.c6ZBR = 0;
        this.c6ZHR++; if (this.c6ZHR > d6ZH) this.c6ZHR = 0;
        hA = this.a6CR[this.c6CR-((this.c6CR > d6C)?d6C+1:0)];
        hB = this.a6IR[this.c6IR-((this.c6IR > d6I)?d6I+1:0)];
        hC = this.a6OR[this.c6OR-((this.c6OR > d6O)?d6O+1:0)];
        hD = this.a6UR[this.c6UR-((this.c6UR > d6U)?d6U+1:0)];
        hE = this.a6ZBR[this.c6ZBR-((this.c6ZBR > d6ZB)?d6ZB+1:0)];
        hF = this.a6ZHR[this.c6ZHR-((this.c6ZHR > d6ZH)?d6ZH+1:0)];
        this.a6BR[this.c6BR] = ((hA*2.0) - (hB + hC + hD + hE + hF));
        this.a6HR[this.c6HR] = ((hB*2.0) - (hA + hC + hD + hE + hF));
        this.a6NR[this.c6NR] = ((hC*2.0) - (hA + hB + hD + hE + hF));
        this.a6TR[this.c6TR] = ((hD*2.0) - (hA + hB + hC + hE + hF));
        this.a6ZAR[this.c6ZAR] = ((hE*2.0) - (hA + hB + hC + hD + hF));
        this.a6ZGR[this.c6ZGR] = ((hF*2.0) - (hA + hB + hC + hD + hE));
        this.c6BR++; if (this.c6BR > d6B) this.c6BR = 0;
        this.c6HR++; if (this.c6HR > d6H) this.c6HR = 0;
        this.c6NR++; if (this.c6NR > d6N) this.c6NR = 0;
        this.c6TR++; if (this.c6TR > d6T) this.c6TR = 0;
        this.c6ZBR++; if (this.c6ZBR > d6ZB) this.c6ZBR = 0;
        this.c6ZGR++; if (this.c6ZGR > d6ZG) this.c6ZGR = 0;
        hA = this.a6BR[this.c6BR-((this.c6BR > d6B)?d6B+1:0)];
        hB = this.a6HR[this.c6HR-((this.c6HR > d6H)?d6H+1:0)];
        hC = this.a6NR[this.c6NR-((this.c6NR > d6N)?d6N+1:0)];
        hD = this.a6TR[this.c6TR-((this.c6TR > d6T)?d6T+1:0)];
        hE = this.a6ZAR[this.c6ZAR-((this.c6ZAR > d6ZA)?d6ZA+1:0)];
        hF = this.a6ZGR[this.c6ZGR-((this.c6ZGR > d6ZG)?d6ZG+1:0)];
        this.a6AR[this.c6AR] = ((hA*2.0) - (hB + hC + hD + hE + hF));
        this.a6GR[this.c6GR] = ((hB*2.0) - (hA + hC + hD + hE + hF));
        this.a6MR[this.c6MR] = ((hC*2.0) - (hA + hB + hD + hE + hF));
        this.a6SR[this.c6SR] = ((hD*2.0) - (hA + hB + hC + hE + hF));
        this.a6YR[this.c6YR] = ((hE*2.0) - (hA + hB + hC + hD + hF));
        this.a6ZFR[this.c6ZFR] = ((hF*2.0) - (hA + hB + hC + hD + hE));
        this.c6AR++; if (this.c6AR > d6A) this.c6AR = 0;
        this.c6GR++; if (this.c6GR > d6G) this.c6GR = 0;
        this.c6MR++; if (this.c6MR > d6M) this.c6MR = 0;
        this.c6SR++; if (this.c6SR > d6S) this.c6SR = 0;
        this.c6YR++; if (this.c6YR > d6Y) this.c6YR = 0;
        this.c6ZFR++; if (this.c6ZFR > d6ZF) this.c6ZFR = 0;
        hA = this.a6AR[this.c6AR-((this.c6AR > d6A)?d6A+1:0)];
        hB = this.a6GR[this.c6GR-((this.c6GR > d6G)?d6G+1:0)];
        hC = this.a6MR[this.c6MR-((this.c6MR > d6M)?d6M+1:0)];
        hD = this.a6SR[this.c6SR-((this.c6SR > d6S)?d6S+1:0)];
        hE = this.a6YR[this.c6YR-((this.c6YR > d6Y)?d6Y+1:0)];
        hF = this.a6ZFR[this.c6ZFR-((this.c6ZFR > d6ZF)?d6ZF+1:0)];
        this.f6AL = (((hA*2.0) - (hB + hC + hD + hE + hF))+this.avg6L)*0.5;
        this.avg6L = ((hA*2.0) - (hB + hC + hD + hE + hF));
        this.f6BL = ((hB*2.0) - (hA + hC + hD + hE + hF));
        this.f6CL = ((hC*2.0) - (hA + hB + hD + hE + hF));
        this.f6DL = ((hD*2.0) - (hA + hB + hC + hE + hF));
        this.f6EL = ((hE*2.0) - (hA + hB + hC + hD + hF));
        this.f6FL = ((hF*2.0) - (hA + hB + hC + hD + hE));
        inputSampleR = ((hA*2.0) - (hB + hC + hD + hE + hF))*0.001953125;
        inputSampleL += earlyReflectionL;
        inputSampleR += earlyReflectionR;
        this.bez[bez_CL] = this.bez[bez_BL];
        this.bez[bez_BL] = this.bez[bez_AL];
        this.bez[bez_AL] = inputSampleL;
        this.bez[bez_SampL] = 0.0;
        this.bez[bez_CR] = this.bez[bez_BR];
        this.bez[bez_BR] = this.bez[bez_AR];
        this.bez[bez_AR] = inputSampleR;
        this.bez[bez_SampR] = 0.0;
      }
      let X = this.bez[bez_cycle]*this.bezTrim;
      inputSampleL = (this.bez[bez_BL]+(this.bez[bez_CL]*(1.0-X)*(1.0-X))+(this.bez[bez_BL]*2.0*(1.0-X)*X)+(this.bez[bez_AL]*X*X))*-0.0625;
      inputSampleR = (this.bez[bez_BR]+(this.bez[bez_CR]*(1.0-X)*(1.0-X))+(this.bez[bez_BR]*2.0*(1.0-X)*X)+(this.bez[bez_AR]*X*X))*-0.0625;
      let darkSampleL = inputSampleL;
      let darkSampleR = inputSampleR;
      if (this.avgPos > 31) this.avgPos = 0;
      if (this.slewsing > 31) {
        this.avg32L[this.avgPos] = darkSampleL; this.avg32R[this.avgPos] = darkSampleR;
        darkSampleL = 0.0; darkSampleR = 0.0;
        for (let x = 0; x < 32; x++) {darkSampleL += this.avg32L[x]; darkSampleR += this.avg32R[x];}
        darkSampleL /= 32.0; darkSampleR /= 32.0;
      } if (this.slewsing > 15) {
        this.avg16L[this.avgPos%16] = darkSampleL; this.avg16R[this.avgPos%16] = darkSampleR;
        darkSampleL = 0.0; darkSampleR = 0.0;
        for (let x = 0; x < 16; x++) {darkSampleL += this.avg16L[x]; darkSampleR += this.avg16R[x];}
        darkSampleL /= 16.0; darkSampleR /= 16.0;
      } if (this.slewsing > 7) {
        this.avg8L[this.avgPos%8] = darkSampleL; this.avg8R[this.avgPos%8] = darkSampleR;
        darkSampleL = 0.0; darkSampleR = 0.0;
        for (let x = 0; x < 8; x++) {darkSampleL += this.avg8L[x]; darkSampleR += this.avg8R[x];}
        darkSampleL /= 8.0; darkSampleR /= 8.0;
      } if (this.slewsing > 3) {
        this.avg4L[this.avgPos%4] = darkSampleL; this.avg4R[this.avgPos%4] = darkSampleR;
        darkSampleL = 0.0; darkSampleR = 0.0;
        for (let x = 0; x < 4; x++) {darkSampleL += this.avg4L[x]; darkSampleR += this.avg4R[x];}
        darkSampleL /= 4.0; darkSampleR /= 4.0;
      } if (this.slewsing > 1) {
        this.avg2L[this.avgPos%2] = darkSampleL; this.avg2R[this.avgPos%2] = darkSampleR;
        darkSampleL = 0.0; darkSampleR = 0.0;
        for (let x = 0; x < 2; x++) {darkSampleL += this.avg2L[x]; darkSampleR += this.avg2R[x];}
        darkSampleL /= 2.0; darkSampleR /= 2.0;
      }
      let avgSlewL = Math.min(Math.abs(this.lastDarkL-inputSampleL)*0.09384*this.overallscale,1.0);
      avgSlewL = 1.0-(1.0-avgSlewL*1.0-avgSlewL);
      inputSampleL = (inputSampleL*(1.0-avgSlewL)) + (darkSampleL*avgSlewL);
      this.lastDarkL = darkSampleL;
      let avgSlewR = Math.min(Math.abs(this.lastDarkR-inputSampleR)*0.09384*this.overallscale,1.0);
      avgSlewR = 1.0-(1.0-avgSlewR*1.0-avgSlewR);
      inputSampleR = (inputSampleR*(1.0-avgSlewR)) + (darkSampleR*avgSlewR);
      this.lastDarkR = darkSampleR;
      inputSampleL = (inputSampleL * this.wet)+(drySampleL * (1.0-this.wet));
      inputSampleR = (inputSampleR * this.wet)+(drySampleR * (1.0-this.wet));
      this.fpdL = (this.fpdL ^ (this.fpdL << 13)) >>> 0; this.fpdL = (this.fpdL ^ (this.fpdL >>> 17)) >>> 0; this.fpdL = (this.fpdL ^ (this.fpdL << 5)) >>> 0;
      this.fpdR = (this.fpdR ^ (this.fpdR << 13)) >>> 0; this.fpdR = (this.fpdR ^ (this.fpdR >>> 17)) >>> 0; this.fpdR = (this.fpdR ^ (this.fpdR << 5)) >>> 0;
      if (((this.fpdL - this.fpdR) >>> 0) < 1073741824 || ((this.fpdR - this.fpdL) >>> 0) < 1073741824) {
        this.fpdR = (this.fpdR ^ (this.fpdR << 13)) >>> 0; this.fpdR = (this.fpdR ^ (this.fpdR >>> 17)) >>> 0; this.fpdR = (this.fpdR ^ (this.fpdR << 5)) >>> 0;}
    this.out[0] = inputSampleL; this.out[1] = inputSampleR;
  }}
