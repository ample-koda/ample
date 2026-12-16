// Translated from the double path of the Airwindows plugin kAlienSpaceship (MIT, Chris Johnson) by the same script as its C# twin: the names are the plugin's.
import { pow } from './engine-math.mjs';
import { powInt } from './airwindows-math.mjs';

const d3A = 2639;
const d3B = 4367;
const d3C = 4370;
const d3D = 2549;
const d3E = 2706;
const d3F = 3376;
const d3G = 2029;
const d3H = 2261;
const d3I = 2712;
const d6A = 1498;
const d6B = 82;
const d6C = 631;
const d6D = 762;
const d6E = 1241;
const d6F = 79;
const d6G = 821;
const d6H = 1315;
const d6I = 2261;
const d6J = 2029;
const d6K = 108;
const d6L = 2712;
const d6M = 305;
const d6N = 671;
const d6O = 13;
const d6P = 913;
const d6Q = 1999;
const d6R = 600;
const d6S = 826;
const d6T = 3376;
const d6U = 969;
const d6V = 2639;
const d6W = 915;
const d6X = 1173;
const d6Y = 1345;
const d6ZA = 4370;
const d6ZB = 4367;
const d6ZC = 2549;
const d6ZD = 227;
const d6ZE = 696;
const d6ZF = 1332;
const d6ZG = 1503;
const d6ZH = 627;
const d6ZI = 322;
const d6ZJ = 451;
const d6ZK = 2706;
const kNumPrograms = 0;
const kNumInputs = 2;
const kNumOutputs = 2;
const early = [13, 79, 82, 108, 227, 305, 322, 451, 600, 627, 631, 671, 696, 762, 821, 826, 913, 915, 969, 1173, 1241, 1315,
  1332, 1345, 1498, 1503, 1999, 2029, 2261, 2549, 2639, 2706, 2712, 3376, 4367, 4370];
const bez_AL = 0;
const bez_AR = 1;
const bez_BL = 2;
const bez_BR = 3;
const bez_CL = 4;
const bez_CR = 5;
const bez_InL = 6;
const bez_InR = 7;
const bez_UnInL = 8;
const bez_UnInR = 9;
const bez_SampL = 10;
const bez_SampR = 11;
const bez_AvgInSampL = 12;
const bez_AvgInSampR = 13;
const bez_AvgOutSampL = 14;
const bez_AvgOutSampR = 15;
const bez_cycle = 16;
const bez_total = 17;

/** The plugin's state and its loop; knobs A, B, C, D, E, F as the plugin keeps them (float). */
export function makeAlienSpaceship(sampleRate) {
  const a3AL = new Float64Array(d3A+5);
  const a3BL = new Float64Array(d3B+5);
  const a3CL = new Float64Array(d3C+5);
  const a3DL = new Float64Array(d3D+5);
  const a3EL = new Float64Array(d3E+5);
  const a3FL = new Float64Array(d3F+5);
  const a3GL = new Float64Array(d3G+5);
  const a3HL = new Float64Array(d3H+5);
  const a3IL = new Float64Array(d3I+5);
  const a3AR = new Float64Array(d3A+5);
  const a3BR = new Float64Array(d3B+5);
  const a3CR = new Float64Array(d3C+5);
  const a3DR = new Float64Array(d3D+5);
  const a3ER = new Float64Array(d3E+5);
  const a3FR = new Float64Array(d3F+5);
  const a3GR = new Float64Array(d3G+5);
  const a3HR = new Float64Array(d3H+5);
  const a3IR = new Float64Array(d3I+5);
  const a6AL = new Float64Array(d6A+5);
  const a6BL = new Float64Array(d6B+5);
  const a6CL = new Float64Array(d6C+5);
  const a6DL = new Float64Array(d6D+5);
  const a6EL = new Float64Array(d6E+5);
  const a6FL = new Float64Array(d6F+5);
  const a6GL = new Float64Array(d6G+5);
  const a6HL = new Float64Array(d6H+5);
  const a6IL = new Float64Array(d6I+5);
  const a6JL = new Float64Array(d6J+5);
  const a6KL = new Float64Array(d6K+5);
  const a6LL = new Float64Array(d6L+5);
  const a6ML = new Float64Array(d6M+5);
  const a6NL = new Float64Array(d6N+5);
  const a6OL = new Float64Array(d6O+5);
  const a6PL = new Float64Array(d6P+5);
  const a6QL = new Float64Array(d6Q+5);
  const a6RL = new Float64Array(d6R+5);
  const a6SL = new Float64Array(d6S+5);
  const a6TL = new Float64Array(d6T+5);
  const a6UL = new Float64Array(d6U+5);
  const a6VL = new Float64Array(d6V+5);
  const a6WL = new Float64Array(d6W+5);
  const a6XL = new Float64Array(d6X+5);
  const a6YL = new Float64Array(d6Y+5);
  const a6ZAL = new Float64Array(d6ZA+5);
  const a6ZBL = new Float64Array(d6ZB+5);
  const a6ZCL = new Float64Array(d6ZC+5);
  const a6ZDL = new Float64Array(d6ZD+5);
  const a6ZEL = new Float64Array(d6ZE+5);
  const a6ZFL = new Float64Array(d6ZF+5);
  const a6ZGL = new Float64Array(d6ZG+5);
  const a6ZHL = new Float64Array(d6ZH+5);
  const a6ZIL = new Float64Array(d6ZI+5);
  const a6ZJL = new Float64Array(d6ZJ+5);
  const a6ZKL = new Float64Array(d6ZK+5);
  const a6AR = new Float64Array(d6A+5);
  const a6BR = new Float64Array(d6B+5);
  const a6CR = new Float64Array(d6C+5);
  const a6DR = new Float64Array(d6D+5);
  const a6ER = new Float64Array(d6E+5);
  const a6FR = new Float64Array(d6F+5);
  const a6GR = new Float64Array(d6G+5);
  const a6HR = new Float64Array(d6H+5);
  const a6IR = new Float64Array(d6I+5);
  const a6JR = new Float64Array(d6J+5);
  const a6KR = new Float64Array(d6K+5);
  const a6LR = new Float64Array(d6L+5);
  const a6MR = new Float64Array(d6M+5);
  const a6NR = new Float64Array(d6N+5);
  const a6OR = new Float64Array(d6O+5);
  const a6PR = new Float64Array(d6P+5);
  const a6QR = new Float64Array(d6Q+5);
  const a6RR = new Float64Array(d6R+5);
  const a6SR = new Float64Array(d6S+5);
  const a6TR = new Float64Array(d6T+5);
  const a6UR = new Float64Array(d6U+5);
  const a6VR = new Float64Array(d6V+5);
  const a6WR = new Float64Array(d6W+5);
  const a6XR = new Float64Array(d6X+5);
  const a6YR = new Float64Array(d6Y+5);
  const a6ZAR = new Float64Array(d6ZA+5);
  const a6ZBR = new Float64Array(d6ZB+5);
  const a6ZCR = new Float64Array(d6ZC+5);
  const a6ZDR = new Float64Array(d6ZD+5);
  const a6ZER = new Float64Array(d6ZE+5);
  const a6ZFR = new Float64Array(d6ZF+5);
  const a6ZGR = new Float64Array(d6ZG+5);
  const a6ZHR = new Float64Array(d6ZH+5);
  const a6ZIR = new Float64Array(d6ZI+5);
  const a6ZJR = new Float64Array(d6ZJ+5);
  const a6ZKR = new Float64Array(d6ZK+5);
  const bez = new Float64Array(bez_total), bezF = new Float64Array(bez_total);
  let c3AL = 0, c3AR = 0, c3BL = 0, c3BR = 0, c3CL = 0, c3CR = 0, c3DL = 0, c3DR = 0, c3EL = 0, c3ER = 0, c3FL = 0, c3FR = 0,
    c3GL = 0, c3GR = 0, c3HL = 0, c3HR = 0, c3IL = 0, c3IR = 0, c6AL = 0, c6BL = 0, c6CL = 0, c6DL = 0, c6EL = 0, c6FL = 0,
    c6GL = 0, c6HL = 0, c6IL = 0, c6JL = 0, c6KL = 0, c6LL = 0, c6ML = 0, c6NL = 0, c6OL = 0, c6PL = 0, c6QL = 0, c6RL = 0,
    c6SL = 0, c6TL = 0, c6UL = 0, c6VL = 0, c6WL = 0, c6XL = 0, c6YL = 0, c6ZAL = 0, c6ZBL = 0, c6ZCL = 0, c6ZDL = 0, c6ZEL = 0,
    c6ZFL = 0, c6ZGL = 0, c6ZHL = 0, c6ZIL = 0, c6ZJL = 0, c6ZKL = 0, c6AR = 0, c6BR = 0, c6CR = 0, c6DR = 0, c6ER = 0, c6FR = 0,
    c6GR = 0, c6HR = 0, c6IR = 0, c6JR = 0, c6KR = 0, c6LR = 0, c6MR = 0, c6NR = 0, c6OR = 0, c6PR = 0, c6QR = 0, c6RR = 0,
    c6SR = 0, c6TR = 0, c6UR = 0, c6VR = 0, c6WR = 0, c6XR = 0, c6YR = 0, c6ZAR = 0, c6ZBR = 0, c6ZCR = 0, c6ZDR = 0, c6ZER = 0,
    c6ZFR = 0, c6ZGR = 0, c6ZHR = 0, c6ZIR = 0, c6ZJR = 0, c6ZKR = 0;
  // the doubles of the state are fields of s (#2744): a closure variable that holds a double is boxed again on every write, a field is not
  const F = { f6AL: 0, f6BL: 0, f6CL: 0, f6DL: 0, f6EL: 0, f6FL: 0, f6FR: 0, f6LR: 0, f6RR: 0, f6XR: 0, f6ZER: 0, f6ZKR: 0, avg6L: 0, avg6R: 0 };
  const s = { overallscale: 0, fdb6ck: 0, reg6n: 0, derez: 0, stepped: 0, bezFraction: 0, bezTrim: 0, derezFreq: 0,
    steppedFreq: 0, bezFreqFraction: 0, bezFreqTrim: 0, earlyLoudness: 0, start: 0, ld3G: 0, ld3H: 0, ld3D: 0, ld3A: 0, ld3E: 0,
    ld3I: 0, ld3F: 0, ld3B: 0, ld3C: 0, wet: 0, A: 0, B: 0, C: 0, D: 0, E: 0, F: 0 };
  const out = [0, 0], inputs = new Float64Array(2);   // the frame in and out, made once: no number is passed or array made per frame
  function start() {
    a3AL.fill(0);
    a3BL.fill(0);
    a3CL.fill(0);
    a3DL.fill(0);
    a3EL.fill(0);
    a3FL.fill(0);
    a3GL.fill(0);
    a3HL.fill(0);
    a3IL.fill(0);
    a3AR.fill(0);
    a3BR.fill(0);
    a3CR.fill(0);
    a3DR.fill(0);
    a3ER.fill(0);
    a3FR.fill(0);
    a3GR.fill(0);
    a3HR.fill(0);
    a3IR.fill(0);
    a6AL.fill(0);
    a6BL.fill(0);
    a6CL.fill(0);
    a6DL.fill(0);
    a6EL.fill(0);
    a6FL.fill(0);
    a6GL.fill(0);
    a6HL.fill(0);
    a6IL.fill(0);
    a6JL.fill(0);
    a6KL.fill(0);
    a6LL.fill(0);
    a6ML.fill(0);
    a6NL.fill(0);
    a6OL.fill(0);
    a6PL.fill(0);
    a6QL.fill(0);
    a6RL.fill(0);
    a6SL.fill(0);
    a6TL.fill(0);
    a6UL.fill(0);
    a6VL.fill(0);
    a6WL.fill(0);
    a6XL.fill(0);
    a6YL.fill(0);
    a6ZAL.fill(0);
    a6ZBL.fill(0);
    a6ZCL.fill(0);
    a6ZDL.fill(0);
    a6ZEL.fill(0);
    a6ZFL.fill(0);
    a6ZGL.fill(0);
    a6ZHL.fill(0);
    a6ZIL.fill(0);
    a6ZJL.fill(0);
    a6ZKL.fill(0);
    a6AR.fill(0);
    a6BR.fill(0);
    a6CR.fill(0);
    a6DR.fill(0);
    a6ER.fill(0);
    a6FR.fill(0);
    a6GR.fill(0);
    a6HR.fill(0);
    a6IR.fill(0);
    a6JR.fill(0);
    a6KR.fill(0);
    a6LR.fill(0);
    a6MR.fill(0);
    a6NR.fill(0);
    a6OR.fill(0);
    a6PR.fill(0);
    a6QR.fill(0);
    a6RR.fill(0);
    a6SR.fill(0);
    a6TR.fill(0);
    a6UR.fill(0);
    a6VR.fill(0);
    a6WR.fill(0);
    a6XR.fill(0);
    a6YR.fill(0);
    a6ZAR.fill(0);
    a6ZBR.fill(0);
    a6ZCR.fill(0);
    a6ZDR.fill(0);
    a6ZER.fill(0);
    a6ZFR.fill(0);
    a6ZGR.fill(0);
    a6ZHR.fill(0);
    a6ZIR.fill(0);
    a6ZJR.fill(0);
    a6ZKR.fill(0);
    bez.fill(0); bezF.fill(0);
    c3AL = c3BL = c3CL = c3DL = c3EL = c3FL = c3GL = c3HL = c3IL = 1;
    c3AR = c3BR = c3CR = c3DR = c3ER = c3FR = c3GR = c3HR = c3IR = 1;
    c6AL = c6BL = c6CL = c6DL = c6EL = c6FL = c6GL = c6HL = c6IL = 1;
    c6JL = c6KL = c6LL = c6ML = c6NL = c6OL = c6PL = c6QL = c6RL = 1;
    c6SL = c6TL = c6UL = c6VL = c6WL = c6XL = c6YL = c6ZAL = c6ZBL = 1;
    c6ZCL = c6ZDL = c6ZEL = c6ZFL = c6ZGL = c6ZHL = c6ZIL = c6ZJL = c6ZKL = 1;
    c6AR = c6BR = c6CR = c6DR = c6ER = c6FR = c6GR = c6HR = c6IR = 1;
    c6JR = c6KR = c6LR = c6MR = c6NR = c6OR = c6PR = c6QR = c6RR = 1;
    c6SR = c6TR = c6UR = c6VR = c6WR = c6XR = c6YR = c6ZAR = c6ZBR = 1;
    c6ZCR = c6ZDR = c6ZER = c6ZFR = c6ZGR = c6ZHR = c6ZIR = c6ZJR = c6ZKR = 1;
    F.f6AL = F.f6BL = F.f6CL = F.f6DL = F.f6EL = F.f6FL = 0.0;
    F.f6FR = F.f6LR = F.f6RR = F.f6XR = F.f6ZER = F.f6ZKR = 0.0;
    F.avg6L = F.avg6R = 0.0;    
    for (let x = 0; x < bez_total; x++) {
        bez[x] = 0.0;
        bezF[x] = 0.0;
    }
    bez[bez_cycle] = 1.0;
    bezF[bez_cycle] = 1.0;
  }
  function setup() {
s.overallscale = 1.0;
    s.overallscale /= 44100.0;
    s.overallscale *= sampleRate;
    
    s.fdb6ck = (0.0009765625+0.0009765625+0.001953125)*0.3333333;
    s.reg6n = (1.0-powInt(1.0-s.A, 3))*s.fdb6ck;
    //s.start this but pad it in the loop by volume of output?
    
    s.derez = s.B*2.0;
    s.stepped = true; // Revised Bezier Undersampling
    if (s.derez > 1.0) {  // has full rez at center, s.stepped
        s.stepped = false; // to left, continuous to right
        s.derez = 1.0-(s.derez-1.0);
    } //if it's set up like that it's the revised algorithm
    s.derez = Math.min(Math.max(s.derez/s.overallscale,0.0005),1.0);
    s.bezFraction = Math.trunc(1.0/s.derez);
    s.bezTrim = s.bezFraction/(s.bezFraction+1.0);
    if (s.stepped) { //this hard-locks s.derez to exact subdivisions of 1.0
        s.derez = 1.0 / s.bezFraction;
        s.bezTrim = 1.0-(s.derez*s.bezTrim);
    } else { //this makes it match the 1.0 case using s.stepped
        s.derez /= (2.0/pow(s.overallscale,0.5-((s.overallscale-1.0)*0.0375)));
        s.bezTrim = 1.0-pow(s.derez*0.5,1.0/(s.derez*0.5));
    } //the revision more accurately connects the bezier curves
    
    s.derezFreq = s.C*2.0;
    s.steppedFreq = true; // Revised Bezier Undersampling
    if (s.derezFreq > 1.0) {  // has full rez at center, s.stepped
        s.steppedFreq = false; // to left, continuous to right
        s.derezFreq = 1.0-(s.derezFreq-1.0);
    } //if it's set up like that it's the revised algorithm
    s.derezFreq = Math.min(Math.max(s.derezFreq,0.0005),1.0); //note: no s.overallscale, already inside undersampling
    s.bezFreqFraction = Math.trunc(1.0/s.derezFreq);
    s.bezFreqTrim = s.bezFreqFraction/(s.bezFreqFraction+1.0);
    if (s.steppedFreq) { //this hard-locks s.derez to exact subdivisions of 1.0
        s.derezFreq = 1.0 / s.bezFreqFraction;
        s.bezFreqTrim = 1.0-(s.derezFreq*s.bezFreqTrim);
    } else { //this makes it match the 1.0 case using s.stepped
        s.bezFreqTrim = 1.0-pow(s.derezFreq*0.5,1.0/(s.derezFreq*0.5));
    } //the revision more accurately connects the bezier curves
    
    s.earlyLoudness = s.D;
    s.start = Math.trunc(s.E * 27.0);
    s.ld3G = early[s.start]; 
    s.ld3H = early[s.start+1]; 
    s.ld3D = early[s.start+2]; 
    s.ld3A = early[s.start+3]; 
    s.ld3E = early[s.start+4]; 
    s.ld3I = early[s.start+5];
    s.ld3F = early[s.start+6];
    s.ld3B = early[s.start+7]; 
    s.ld3C = early[s.start+8];
    s.wet = s.F;
    
    
  }
  function frame(left, right) { inputs[0] = left; inputs[1] = right; return step(); }
  function step() {
        let inputSampleL = inputs[0], inputSampleR = inputs[1];

        let drySampleL = inputSampleL;
        let drySampleR = inputSampleR;
        
        bez[bez_cycle] += s.derez;
        bez[bez_SampL] += ((inputSampleL+bez[bez_InL]) * s.derez);
        bez[bez_SampR] += ((inputSampleR+bez[bez_InR]) * s.derez);
        bez[bez_InL] = inputSampleL; bez[bez_InR] = inputSampleR;
        if (bez[bez_cycle] > 1.0) { //hit the end point and we do a reverb sample
            if (s.stepped) bez[bez_cycle] = 0.0;
            else bez[bez_cycle] -= 1.0;
                        
            inputSampleL = (bez[bez_SampL]+bez[bez_AvgInSampL])*0.5;
            bez[bez_AvgInSampL] = bez[bez_SampL];
            inputSampleR = (bez[bez_SampR]+bez[bez_AvgInSampR])*0.5;
            bez[bez_AvgInSampR] = bez[bez_SampR];
            
            a3AL[c3AL] = inputSampleL;// + (f3AL * reg3n);
            a3BL[c3BL] = inputSampleL;// + (f3BL * reg3n);
            a3CL[c3CL] = inputSampleL;// + (f3CL * reg3n);
            
            a3CR[c3CR] = inputSampleR;// + (f3CR * reg3n);
            a3FR[c3FR] = inputSampleR;// + (f3FR * reg3n);
            a3IR[c3IR] = inputSampleR;// + (f3IR * reg3n);
            
            c3AL++; if (c3AL < 0 || c3AL > s.ld3A) c3AL = 0;
            c3BL++; if (c3BL < 0 || c3BL > s.ld3B) c3BL = 0;
            c3CL++; if (c3CL < 0 || c3CL > s.ld3C) c3CL = 0;
            c3CR++; if (c3CR < 0 || c3CR > s.ld3C) c3CR = 0;
            c3FR++; if (c3FR < 0 || c3FR > s.ld3F) c3FR = 0;
            c3IR++; if (c3IR < 0 || c3IR > s.ld3I) c3IR = 0;
            
            let o3AL = a3AL[c3AL-((c3AL > s.ld3A)?c3AL+1:0)];
            let o3BL = a3BL[c3BL-((c3BL > s.ld3B)?c3BL+1:0)];
            let o3CL = a3CL[c3CL-((c3CL > s.ld3C)?c3CL+1:0)];
            let o3CR = a3CR[c3CR-((c3CR > s.ld3C)?c3CR+1:0)];
            let o3FR = a3FR[c3FR-((c3FR > s.ld3F)?c3FR+1:0)];
            let o3IR = a3IR[c3IR-((c3IR > s.ld3I)?c3IR+1:0)];
            
            a3DL[c3DL] = (((o3BL + o3CL) * -2.0) + o3AL);
            a3EL[c3EL] = (((o3AL + o3CL) * -2.0) + o3BL);
            a3FL[c3FL] = (((o3AL + o3BL) * -2.0) + o3CL);
            a3BR[c3BR] = (((o3FR + o3IR) * -2.0) + o3CR);
            a3ER[c3ER] = (((o3CR + o3IR) * -2.0) + o3FR);
            a3HR[c3HR] = (((o3CR + o3FR) * -2.0) + o3IR);
            
            c3DL++; if (c3DL < 0 || c3DL > s.ld3D) c3DL = 0;
            c3EL++; if (c3EL < 0 || c3EL > s.ld3E) c3EL = 0;
            c3FL++; if (c3FL < 0 || c3FL > s.ld3F) c3FL = 0;
            c3BR++; if (c3BR < 0 || c3BR > s.ld3B) c3BR = 0;
            c3ER++; if (c3ER < 0 || c3ER > s.ld3E) c3ER = 0;
            c3HR++; if (c3HR < 0 || c3HR > s.ld3H) c3HR = 0;
            
            let o3DL = a3DL[c3DL-((c3DL > s.ld3D)?c3DL+1:0)];
            let o3EL = a3EL[c3EL-((c3EL > s.ld3E)?c3EL+1:0)];
            let o3FL = a3FL[c3FL-((c3FL > s.ld3F)?c3FL+1:0)];
            let o3BR = a3BR[c3BR-((c3BR > s.ld3B)?c3BR+1:0)];
            let o3ER = a3ER[c3ER-((c3ER > s.ld3E)?c3ER+1:0)];
            let o3HR = a3HR[c3HR-((c3HR > s.ld3H)?c3HR+1:0)];
            
            a3GL[c3GL] = (((o3EL + o3FL) * -2.0) + o3DL);
            a3HL[c3HL] = (((o3DL + o3FL) * -2.0) + o3EL);
            a3IL[c3IL] = (((o3DL + o3EL) * -2.0) + o3FL);
            a3AR[c3AR] = (((o3ER + o3HR) * -2.0) + o3BR);
            a3DR[c3DR] = (((o3BR + o3HR) * -2.0) + o3ER);
            a3GR[c3GR] = (((o3BR + o3ER) * -2.0) + o3HR);
            
            c3GL++; if (c3GL < 0 || c3GL > s.ld3G) c3GL = 0;
            c3HL++; if (c3HL < 0 || c3HL > s.ld3H) c3HL = 0;
            c3IL++; if (c3IL < 0 || c3IL > s.ld3I) c3IL = 0;
            c3AR++; if (c3AR < 0 || c3AR > s.ld3A) c3AR = 0;
            c3DR++; if (c3DR < 0 || c3DR > s.ld3D) c3DR = 0;
            c3GR++; if (c3GR < 0 || c3GR > s.ld3G) c3GR = 0;
            
            let o3GL = a3GL[c3GL-((c3GL > s.ld3G)?c3GL+1:0)];
            let o3HL = a3HL[c3HL-((c3HL > s.ld3H)?c3HL+1:0)];
            let o3IL = a3IL[c3IL-((c3IL > s.ld3I)?c3IL+1:0)];
            let o3AR = a3AR[c3AR-((c3AR > s.ld3A)?c3AR+1:0)];
            let o3DR = a3DR[c3DR-((c3DR > s.ld3D)?c3DR+1:0)];
            let o3GR = a3GR[c3GR-((c3GR > s.ld3G)?c3GR+1:0)];
            
            let tankL = (o3GL + o3HL + o3IL)*0.03125;
            let tankR = (o3AR + o3DR + o3GR)*0.03125;
            
            bezF[bez_cycle] += s.derezFreq;
            bezF[bez_SampL] += ((tankL+bezF[bez_InL]) * s.derezFreq);
            bezF[bez_SampR] += ((tankL+bezF[bez_InR]) * s.derezFreq);
            bezF[bez_InL] = tankL; bezF[bez_InR] = tankR;
            if (bezF[bez_cycle] > 1.0) { //hit the end point and we do a filter sample
                if (s.steppedFreq) bezF[bez_cycle] = 0.0;
                else bezF[bez_cycle] -= 1.0;
                bezF[bez_CL] = bezF[bez_BL];
                bezF[bez_BL] = bezF[bez_AL];
                bezF[bez_AL] = (bezF[bez_SampL]+bezF[bez_AvgInSampL])*0.5;
                bezF[bez_AvgInSampL] = bezF[bez_SampL]; bezF[bez_SampL] = 0.0;
                bezF[bez_CR] = bezF[bez_BR];
                bezF[bez_BR] = bezF[bez_AR];
                bezF[bez_AR] = (bezF[bez_SampR]+bezF[bez_AvgInSampR])*0.5;
                bezF[bez_AvgInSampR] = bezF[bez_SampR]; bezF[bez_SampR] = 0.0;
            }
            let XF = bezF[bez_cycle]*s.bezFreqTrim;
            let CBLfreq = (bezF[bez_CL]*(1.0-XF))+(bezF[bez_BL]*XF);
            let BALfreq = (bezF[bez_BL]*(1.0-XF))+(bezF[bez_AL]*XF);
            let CBALfreq = (bezF[bez_BL]+(CBLfreq*(1.0-XF))+(BALfreq*XF))*0.0625;
            let CBRfreq = (bezF[bez_CR]*(1.0-XF))+(bezF[bez_BR]*XF);
            let BARfreq = (bezF[bez_BR]*(1.0-XF))+(bezF[bez_AR]*XF);
            let CBARfreq = (bezF[bez_BR]+(CBRfreq*(1.0-XF))+(BARfreq*XF))*0.0625;
            tankL = CBALfreq+bezF[bez_AvgOutSampL];
            bezF[bez_AvgOutSampL] = CBALfreq;
            tankR = CBARfreq+bezF[bez_AvgOutSampR];
            bezF[bez_AvgOutSampR] = CBARfreq;
            
            let earlyReflectionL = tankL;
            let earlyReflectionR = tankR; //for more alienness, early reflections are DeRezzed
            
            a6AL[c6AL] = tankL + (F.f6BL * s.reg6n);
            a6BL[c6BL] = tankL + (F.f6CL * s.reg6n);
            a6CL[c6CL] = tankL + (F.f6DL * s.reg6n);
            a6DL[c6DL] = tankL + (F.f6EL * s.reg6n);
            a6EL[c6EL] = tankL + (F.f6FL * s.reg6n);
            a6FL[c6FL] = tankL + (F.f6AL * s.reg6n);
            
            c6AL++; if (c6AL < 0 || c6AL > d6A) c6AL = 0;
            c6BL++; if (c6BL < 0 || c6BL > d6B) c6BL = 0;
            c6CL++; if (c6CL < 0 || c6CL > d6C) c6CL = 0;
            c6DL++; if (c6DL < 0 || c6DL > d6D) c6DL = 0;
            c6EL++; if (c6EL < 0 || c6EL > d6E) c6EL = 0;
            c6FL++; if (c6FL < 0 || c6FL > d6F) c6FL = 0;
            
            let o6AL = a6AL[c6AL-((c6AL > d6A)?d6A+1:0)];
            let o6BL = a6BL[c6BL-((c6BL > d6B)?d6B+1:0)];
            let o6CL = a6CL[c6CL-((c6CL > d6C)?d6C+1:0)];
            let o6DL = a6DL[c6DL-((c6DL > d6D)?d6D+1:0)];
            let o6EL = a6EL[c6EL-((c6EL > d6E)?d6E+1:0)];
            let o6FL = a6FL[c6FL-((c6FL > d6F)?d6F+1:0)];
            
            a6FR[c6FR] = tankR + (F.f6LR * s.reg6n);
            a6LR[c6LR] = tankR + (F.f6RR * s.reg6n);
            a6RR[c6RR] = tankR + (F.f6XR * s.reg6n);
            a6XR[c6XR] = tankR + (F.f6ZER * s.reg6n);
            a6ZER[c6ZER] = tankR + (F.f6ZKR * s.reg6n);
            a6ZKR[c6ZKR] = tankR + (F.f6FR * s.reg6n);
            
            c6FR++; if (c6FR < 0 || c6FR > d6F) c6FR = 0;
            c6LR++; if (c6LR < 0 || c6LR > d6L) c6LR = 0;
            c6RR++; if (c6RR < 0 || c6RR > d6R) c6RR = 0;
            c6XR++; if (c6XR < 0 || c6XR > d6X) c6XR = 0;
            c6ZER++; if (c6ZER < 0 || c6ZER > d6ZE) c6ZER = 0;
            c6ZKR++; if (c6ZKR < 0 || c6ZKR > d6ZK) c6ZKR = 0;
            
            let o6FR = a6FR[c6FR-((c6FR > d6F)?d6F+1:0)];
            let o6LR = a6LR[c6LR-((c6LR > d6L)?d6L+1:0)];
            let o6RR = a6RR[c6RR-((c6RR > d6R)?d6R+1:0)];
            let o6XR = a6XR[c6XR-((c6XR > d6X)?d6X+1:0)];
            let o6ZER = a6ZER[c6ZER-((c6ZER > d6ZE)?d6ZE+1:0)];
            let o6ZKR = a6ZKR[c6ZKR-((c6ZKR > d6ZK)?d6ZK+1:0)];
            
            //-------- one
            
            a6GL[c6GL] = ((o6AL*2.0) - (o6BL + o6CL + o6DL + o6EL + o6FL));
            a6HL[c6HL] = ((o6BL*2.0) - (o6AL + o6CL + o6DL + o6EL + o6FL));
            a6IL[c6IL] = ((o6CL*2.0) - (o6AL + o6BL + o6DL + o6EL + o6FL));
            a6JL[c6JL] = ((o6DL*2.0) - (o6AL + o6BL + o6CL + o6EL + o6FL));
            a6KL[c6KL] = ((o6EL*2.0) - (o6AL + o6BL + o6CL + o6DL + o6FL));
            a6LL[c6LL] = ((o6FL*2.0) - (o6AL + o6BL + o6CL + o6DL + o6EL));
            
            c6GL++; if (c6GL < 0 || c6GL > d6G) c6GL = 0;
            c6HL++; if (c6HL < 0 || c6HL > d6H) c6HL = 0;
            c6IL++; if (c6IL < 0 || c6IL > d6I) c6IL = 0;
            c6JL++; if (c6JL < 0 || c6JL > d6J) c6JL = 0;
            c6KL++; if (c6KL < 0 || c6KL > d6K) c6KL = 0;
            c6LL++; if (c6LL < 0 || c6LL > d6L) c6LL = 0;
            
            let o6GL = a6GL[c6GL-((c6GL > d6G)?d6G+1:0)];
            let o6HL = a6HL[c6HL-((c6HL > d6H)?d6H+1:0)];
            let o6IL = a6IL[c6IL-((c6IL > d6I)?d6I+1:0)];
            let o6JL = a6JL[c6JL-((c6JL > d6J)?d6J+1:0)];
            let o6KL = a6KL[c6KL-((c6KL > d6K)?d6K+1:0)];
            let o6LL = a6LL[c6LL-((c6LL > d6L)?d6L+1:0)];
            
            a6ER[c6ER] = ((o6FR*2.0) - (o6LR + o6RR + o6XR + o6ZER + o6ZKR));
            a6KR[c6KR] = ((o6LR*2.0) - (o6FR + o6RR + o6XR + o6ZER + o6ZKR));
            a6QR[c6QR] = ((o6RR*2.0) - (o6FR + o6LR + o6XR + o6ZER + o6ZKR));
            a6WR[c6WR] = ((o6XR*2.0) - (o6FR + o6LR + o6RR + o6ZER + o6ZKR));
            a6ZDR[c6ZDR] = ((o6ZER*2.0) - (o6FR + o6LR + o6RR + o6XR + o6ZKR));            
            a6ZJR[c6ZJR] = ((o6ZKR*2.0) - (o6FR + o6LR + o6RR + o6XR + o6ZER));            
            
            c6ER++; if (c6ER < 0 || c6ER > d6E) c6ER = 0;
            c6KR++; if (c6KR < 0 || c6KR > d6K) c6KR = 0;
            c6QR++; if (c6QR < 0 || c6QR > d6Q) c6QR = 0;
            c6WR++; if (c6WR < 0 || c6WR > d6W) c6WR = 0;
            c6ZDR++; if (c6ZDR < 0 || c6ZDR > d6ZD) c6ZDR = 0;
            c6ZJR++; if (c6ZJR < 0 || c6ZJR > d6ZJ) c6ZJR = 0;
            
            let o6ER = a6ER[c6ER-((c6ER > d6E)?d6E+1:0)];
            let o6KR = a6KR[c6KR-((c6KR > d6K)?d6K+1:0)];
            let o6QR = a6QR[c6QR-((c6QR > d6Q)?d6Q+1:0)];
            let o6WR = a6WR[c6WR-((c6WR > d6W)?d6W+1:0)];
            let o6ZDR = a6ZDR[c6ZDR-((c6ZDR > d6ZD)?d6ZD+1:0)];
            let o6ZJR = a6ZJR[c6ZJR-((c6ZJR > d6ZJ)?d6ZJ+1:0)];
            
            //-------- two
            
            a6ML[c6ML] = ((o6GL*2.0) - (o6HL + o6IL + o6JL + o6KL + o6LL));
            a6NL[c6NL] = ((o6HL*2.0) - (o6GL + o6IL + o6JL + o6KL + o6LL));
            a6OL[c6OL] = ((o6IL*2.0) - (o6GL + o6HL + o6JL + o6KL + o6LL));
            a6PL[c6PL] = ((o6JL*2.0) - (o6GL + o6HL + o6IL + o6KL + o6LL));
            a6QL[c6QL] = ((o6KL*2.0) - (o6GL + o6HL + o6IL + o6JL + o6LL));
            a6RL[c6RL] = ((o6LL*2.0) - (o6GL + o6HL + o6IL + o6JL + o6KL));
            
            c6ML++; if (c6ML < 0 || c6ML > d6M) c6ML = 0;
            c6NL++; if (c6NL < 0 || c6NL > d6N) c6NL = 0;
            c6OL++; if (c6OL < 0 || c6OL > d6O) c6OL = 0;
            c6PL++; if (c6PL < 0 || c6PL > d6P) c6PL = 0;
            c6QL++; if (c6QL < 0 || c6QL > d6Q) c6QL = 0;
            c6RL++; if (c6RL < 0 || c6RL > d6R) c6RL = 0;
            
            let o6ML = a6ML[c6ML-((c6ML > d6M)?d6M+1:0)];
            let o6NL = a6NL[c6NL-((c6NL > d6N)?d6N+1:0)];
            let o6OL = a6OL[c6OL-((c6OL > d6O)?d6O+1:0)];
            let o6PL = a6PL[c6PL-((c6PL > d6P)?d6P+1:0)];
            let o6QL = a6QL[c6QL-((c6QL > d6Q)?d6Q+1:0)];
            let o6RL = a6RL[c6RL-((c6RL > d6R)?d6R+1:0)];
            
            a6DR[c6DR] = ((o6ER*2.0) - (o6KR + o6QR + o6WR + o6ZDR + o6ZJR));
            a6JR[c6JR] = ((o6KR*2.0) - (o6ER + o6QR + o6WR + o6ZDR + o6ZJR));
            a6PR[c6PR] = ((o6QR*2.0) - (o6ER + o6KR + o6WR + o6ZDR + o6ZJR));
            a6VR[c6VR] = ((o6WR*2.0) - (o6ER + o6KR + o6QR + o6ZDR + o6ZJR));
            a6ZCR[c6ZCR] = ((o6ZDR*2.0) - (o6ER + o6KR + o6QR + o6WR + o6ZJR));
            a6ZIR[c6ZIR] = ((o6ZJR*2.0) - (o6ER + o6KR + o6QR + o6WR + o6ZDR));
            
            c6DR++; if (c6DR < 0 || c6DR > d6D) c6DR = 0;
            c6JR++; if (c6JR < 0 || c6JR > d6J) c6JR = 0;
            c6PR++; if (c6PR < 0 || c6PR > d6P) c6PR = 0;
            c6VR++; if (c6VR < 0 || c6VR > d6V) c6VR = 0;
            c6ZCR++; if (c6ZCR < 0 || c6ZCR > d6ZC) c6ZCR = 0;
            c6ZIR++; if (c6ZIR < 0 || c6ZIR > d6ZI) c6ZIR = 0;
            
            let o6DR = a6DR[c6DR-((c6DR > d6D)?d6D+1:0)];
            let o6JR = a6JR[c6JR-((c6JR > d6J)?d6J+1:0)];
            let o6PR = a6PR[c6PR-((c6PR > d6P)?d6P+1:0)];
            let o6VR = a6VR[c6VR-((c6VR > d6V)?d6V+1:0)];
            let o6ZCR = a6ZCR[c6ZCR-((c6ZCR > d6ZC)?d6ZC+1:0)];
            let o6ZIR = a6ZIR[c6ZIR-((c6ZIR > d6ZI)?d6ZI+1:0)];
            
            //-------- three
            
            a6SL[c6SL] = ((o6ML*2.0) - (o6NL + o6OL + o6PL + o6QL + o6RL));
            a6TL[c6TL] = ((o6NL*2.0) - (o6ML + o6OL + o6PL + o6QL + o6RL));
            a6UL[c6UL] = ((o6OL*2.0) - (o6ML + o6NL + o6PL + o6QL + o6RL));
            a6VL[c6VL] = ((o6PL*2.0) - (o6ML + o6NL + o6OL + o6QL + o6RL));
            a6WL[c6WL] = ((o6QL*2.0) - (o6ML + o6NL + o6OL + o6PL + o6RL));
            a6XL[c6XL] = ((o6RL*2.0) - (o6ML + o6NL + o6OL + o6PL + o6QL));
            
            c6SL++; if (c6SL < 0 || c6SL > d6S) c6SL = 0;
            c6TL++; if (c6TL < 0 || c6TL > d6T) c6TL = 0;
            c6UL++; if (c6UL < 0 || c6UL > d6U) c6UL = 0;
            c6VL++; if (c6VL < 0 || c6VL > d6V) c6VL = 0;
            c6WL++; if (c6WL < 0 || c6WL > d6W) c6WL = 0;
            c6XL++; if (c6XL < 0 || c6XL > d6X) c6XL = 0;
            
            let o6SL = a6SL[c6SL-((c6SL > d6S)?d6S+1:0)];
            let o6TL = a6TL[c6TL-((c6TL > d6T)?d6T+1:0)];
            let o6UL = a6UL[c6UL-((c6UL > d6U)?d6U+1:0)];
            let o6VL = a6VL[c6VL-((c6VL > d6V)?d6V+1:0)];
            let o6WL = a6WL[c6WL-((c6WL > d6W)?d6W+1:0)];
            let o6XL = a6XL[c6XL-((c6XL > d6X)?d6X+1:0)];
            
            a6CR[c6CR] = ((o6DR*2.0) - (o6JR + o6PR + o6VR + o6ZCR + o6ZIR));
            a6IR[c6IR] = ((o6JR*2.0) - (o6DR + o6PR + o6VR + o6ZCR + o6ZIR));
            a6OR[c6OR] = ((o6PR*2.0) - (o6DR + o6JR + o6VR + o6ZCR + o6ZIR));
            a6UR[c6UR] = ((o6VR*2.0) - (o6DR + o6JR + o6PR + o6ZCR + o6ZIR));
            a6ZBR[c6ZBR] = ((o6ZCR*2.0) - (o6DR + o6JR + o6PR + o6VR + o6ZIR));
            a6ZHR[c6ZHR] = ((o6ZIR*2.0) - (o6DR + o6JR + o6PR + o6VR + o6ZCR));
            
            c6CR++; if (c6CR < 0 || c6CR > d6C) c6CR = 0;
            c6IR++; if (c6IR < 0 || c6IR > d6I) c6IR = 0;
            c6OR++; if (c6OR < 0 || c6OR > d6O) c6OR = 0;
            c6UR++; if (c6UR < 0 || c6UR > d6U) c6UR = 0;
            c6ZBR++; if (c6ZBR < 0 || c6ZBR > d6ZB) c6ZBR = 0;
            c6ZHR++; if (c6ZHR < 0 || c6ZHR > d6ZH) c6ZHR = 0;
            
            let o6CR = a6CR[c6CR-((c6CR > d6C)?d6C+1:0)];
            let o6IR = a6IR[c6IR-((c6IR > d6I)?d6I+1:0)];
            let o6OR = a6OR[c6OR-((c6OR > d6O)?d6O+1:0)];
            let o6UR = a6UR[c6UR-((c6UR > d6U)?d6U+1:0)];
            let o6ZBR = a6ZBR[c6ZBR-((c6ZBR > d6ZB)?d6ZB+1:0)];
            let o6ZHR = a6ZHR[c6ZHR-((c6ZHR > d6ZH)?d6ZH+1:0)];
            
            //-------- four
            
            a6YL[c6YL] = ((o6SL*2.0) - (o6TL + o6UL + o6VL + o6WL + o6XL));
            a6ZAL[c6ZAL] = ((o6TL*2.0) - (o6SL + o6UL + o6VL + o6WL + o6XL));
            a6ZBL[c6ZBL] = ((o6UL*2.0) - (o6SL + o6TL + o6VL + o6WL + o6XL));
            a6ZCL[c6ZCL] = ((o6VL*2.0) - (o6SL + o6TL + o6UL + o6WL + o6XL));
            a6ZDL[c6ZDL] = ((o6WL*2.0) - (o6SL + o6TL + o6UL + o6VL + o6XL));
            a6ZEL[c6ZEL] = ((o6XL*2.0) - (o6SL + o6TL + o6UL + o6VL + o6WL));
            
            c6YL++; if (c6YL < 0 || c6YL > d6Y) c6YL = 0;
            c6ZAL++; if (c6ZAL < 0 || c6ZAL > d6ZA) c6ZAL = 0;
            c6ZBL++; if (c6ZBL < 0 || c6ZBL > d6ZB) c6ZBL = 0;
            c6ZCL++; if (c6ZCL < 0 || c6ZCL > d6ZC) c6ZCL = 0;
            c6ZDL++; if (c6ZDL < 0 || c6ZDL > d6ZD) c6ZDL = 0;
            c6ZEL++; if (c6ZEL < 0 || c6ZEL > d6ZE) c6ZEL = 0;
            
            let o6YL = a6YL[c6YL-((c6YL > d6Y)?d6Y+1:0)];
            let o6ZAL = a6ZAL[c6ZAL-((c6ZAL > d6ZA)?d6ZA+1:0)];
            let o6ZBL = a6ZBL[c6ZBL-((c6ZBL > d6ZB)?d6ZB+1:0)];
            let o6ZCL = a6ZCL[c6ZCL-((c6ZCL > d6ZC)?d6ZC+1:0)];
            let o6ZDL = a6ZDL[c6ZDL-((c6ZDL > d6ZD)?d6ZD+1:0)];
            let o6ZEL = a6ZEL[c6ZEL-((c6ZEL > d6ZE)?d6ZE+1:0)];
            
            a6BR[c6BR] = ((o6CR*2.0) - (o6IR + o6OR + o6UR + o6ZBR + o6ZHR));
            a6HR[c6HR] = ((o6IR*2.0) - (o6CR + o6OR + o6UR + o6ZBR + o6ZHR));
            a6NR[c6NR] = ((o6OR*2.0) - (o6CR + o6IR + o6UR + o6ZBR + o6ZHR));
            a6TR[c6TR] = ((o6UR*2.0) - (o6CR + o6IR + o6OR + o6ZBR + o6ZHR));
            a6ZAR[c6ZAR] = ((o6ZBR*2.0) - (o6CR + o6IR + o6OR + o6UR + o6ZHR));
            a6ZGR[c6ZGR] = ((o6ZHR*2.0) - (o6CR + o6IR + o6OR + o6UR + o6ZBR));
            
            c6BR++; if (c6BR < 0 || c6BR > d6B) c6BR = 0;
            c6HR++; if (c6HR < 0 || c6HR > d6H) c6HR = 0;
            c6NR++; if (c6NR < 0 || c6NR > d6N) c6NR = 0;
            c6TR++; if (c6TR < 0 || c6TR > d6T) c6TR = 0;
            c6ZBR++; if (c6ZBR < 0 || c6ZBR > d6ZB) c6ZBR = 0;
            c6ZGR++; if (c6ZGR < 0 || c6ZGR > d6ZG) c6ZGR = 0;
            
            let o6BR = a6BR[c6BR-((c6BR > d6B)?d6B+1:0)];
            let o6HR = a6HR[c6HR-((c6HR > d6H)?d6H+1:0)];
            let o6NR = a6NR[c6NR-((c6NR > d6N)?d6N+1:0)];
            let o6TR = a6TR[c6TR-((c6TR > d6T)?d6T+1:0)];
            let o6ZAR = a6ZAR[c6ZAR-((c6ZAR > d6ZA)?d6ZA+1:0)];
            let o6ZGR = a6ZGR[c6ZGR-((c6ZGR > d6ZG)?d6ZG+1:0)];
            
            //-------- five
            
            a6ZFL[c6ZFL] = ((o6YL*2.0) - (o6ZAL + o6ZBL + o6ZCL + o6ZDL + o6ZEL));
            a6ZGL[c6ZGL] = ((o6ZAL*2.0) - (o6YL + o6ZBL + o6ZCL + o6ZDL + o6ZEL));
            a6ZHL[c6ZHL] = ((o6ZBL*2.0) - (o6YL + o6ZAL + o6ZCL + o6ZDL + o6ZEL));
            a6ZIL[c6ZIL] = ((o6ZCL*2.0) - (o6YL + o6ZAL + o6ZBL + o6ZDL + o6ZEL));
            a6ZJL[c6ZJL] = ((o6ZDL*2.0) - (o6YL + o6ZAL + o6ZBL + o6ZCL + o6ZEL));
            a6ZKL[c6ZKL] = ((o6ZEL*2.0) - (o6YL + o6ZAL + o6ZBL + o6ZCL + o6ZDL));
            
            c6ZFL++; if (c6ZFL < 0 || c6ZFL > d6ZF) c6ZFL = 0;
            c6ZGL++; if (c6ZGL < 0 || c6ZGL > d6ZG) c6ZGL = 0;
            c6ZHL++; if (c6ZHL < 0 || c6ZHL > d6ZH) c6ZHL = 0;
            c6ZIL++; if (c6ZIL < 0 || c6ZIL > d6ZI) c6ZIL = 0;
            c6ZJL++; if (c6ZJL < 0 || c6ZJL > d6ZJ) c6ZJL = 0;
            c6ZKL++; if (c6ZKL < 0 || c6ZKL > d6ZK) c6ZKL = 0;
            
            let o6ZFL = a6ZFL[c6ZFL-((c6ZFL > d6ZF)?d6ZF+1:0)];
            let o6ZGL = a6ZGL[c6ZGL-((c6ZGL > d6ZG)?d6ZG+1:0)];
            let o6ZHL = a6ZHL[c6ZHL-((c6ZHL > d6ZH)?d6ZH+1:0)];
            let o6ZIL = a6ZIL[c6ZIL-((c6ZIL > d6ZI)?d6ZI+1:0)];
            let o6ZJL = a6ZJL[c6ZJL-((c6ZJL > d6ZJ)?d6ZJ+1:0)];
            let o6ZKL = a6ZKL[c6ZKL-((c6ZKL > d6ZK)?d6ZK+1:0)];
            
            a6AR[c6AR] = ((o6BR*2.0) - (o6HR + o6NR + o6TR + o6ZAR + o6ZGR));
            a6GR[c6GR] = ((o6HR*2.0) - (o6BR + o6NR + o6TR + o6ZAR + o6ZGR));
            a6MR[c6MR] = ((o6NR*2.0) - (o6BR + o6HR + o6TR + o6ZAR + o6ZGR));
            a6SR[c6SR] = ((o6TR*2.0) - (o6BR + o6HR + o6NR + o6ZAR + o6ZGR));
            a6YR[c6YR] = ((o6ZAR*2.0) - (o6BR + o6HR + o6NR + o6TR + o6ZGR));
            a6ZFR[c6ZFR] = ((o6ZGR*2.0) - (o6BR + o6HR + o6NR + o6TR + o6ZAR));
            
            c6AR++; if (c6AR < 0 || c6AR > d6A) c6AR = 0;
            c6GR++; if (c6GR < 0 || c6GR > d6G) c6GR = 0;
            c6MR++; if (c6MR < 0 || c6MR > d6M) c6MR = 0;
            c6SR++; if (c6SR < 0 || c6SR > d6S) c6SR = 0;
            c6YR++; if (c6YR < 0 || c6YR > d6Y) c6YR = 0;
            c6ZFR++; if (c6ZFR < 0 || c6ZFR > d6ZF) c6ZFR = 0;
            
            let o6AR = a6AR[c6AR-((c6AR > d6A)?d6A+1:0)];
            let o6GR = a6GR[c6GR-((c6GR > d6G)?d6G+1:0)];
            let o6MR = a6MR[c6MR-((c6MR > d6M)?d6M+1:0)];
            let o6SR = a6SR[c6SR-((c6SR > d6S)?d6S+1:0)];
            let o6YR = a6YR[c6YR-((c6YR > d6Y)?d6Y+1:0)];
            let o6ZFR = a6ZFR[c6ZFR-((c6ZFR > d6ZF)?d6ZF+1:0)];
            
            //-------- six
            
            F.f6AL = ((o6AR*2.0) - (o6GR + o6MR + o6SR + o6YR + o6ZFR));
            F.f6BL = ((o6GR*2.0) - (o6AR + o6MR + o6SR + o6YR + o6ZFR));
            F.f6CL = ((o6MR*2.0) - (o6AR + o6GR + o6SR + o6YR + o6ZFR));
            F.f6DL = ((o6SR*2.0) - (o6AR + o6GR + o6MR + o6YR + o6ZFR));
            F.f6EL = ((o6YR*2.0) - (o6AR + o6GR + o6MR + o6SR + o6ZFR));
            F.f6FL = ((o6ZFR*2.0) - (o6AR + o6GR + o6MR + o6SR + o6YR));
            
            F.f6FR = ((o6ZFL*2.0) - (o6ZGL + o6ZHL + o6ZIL + o6ZJL + o6ZKL));
            F.f6LR = ((o6ZGL*2.0) - (o6ZFL + o6ZHL + o6ZIL + o6ZJL + o6ZKL));
            F.f6RR = ((o6ZHL*2.0) - (o6ZFL + o6ZGL + o6ZIL + o6ZJL + o6ZKL));
            F.f6XR = ((o6ZIL*2.0) - (o6ZFL + o6ZGL + o6ZHL + o6ZJL + o6ZKL));
            F.f6ZER = ((o6ZJL*2.0) - (o6ZFL + o6ZGL + o6ZHL + o6ZIL + o6ZKL));
            F.f6ZKR = ((o6ZKL*2.0) - (o6ZFL + o6ZGL + o6ZHL + o6ZIL + o6ZJL));
            
            tankL = (o6ZFL + o6ZGL + o6ZHL + o6ZIL + o6ZJL + o6ZKL)*0.001953125;
            tankR = (o6AR + o6GR + o6MR + o6SR + o6YR + o6ZFR)*0.001953125;
            
            F.f6AL = (F.f6AL+F.f6AL+F.f6AL+Math.abs(F.avg6L))*0.25; F.avg6L = F.f6AL;
            F.f6FR = (F.f6FR+F.f6FR+F.f6FR+Math.abs(F.avg6R))*0.25; F.avg6R = F.f6FR;
            //manipulating deep reverb tail for realism
            
            tankL += (earlyReflectionL * s.earlyLoudness);
            tankR += (earlyReflectionR * s.earlyLoudness);
            
            bez[bez_CL] = bez[bez_BL];
            bez[bez_BL] = bez[bez_AL];
            bez[bez_AL] = tankL;
            bez[bez_SampL] = 0.0;
            
            bez[bez_CR] = bez[bez_BR];
            bez[bez_BR] = bez[bez_AR];
            bez[bez_AR] = tankR;
            bez[bez_SampR] = 0.0;
        }
        let X = bez[bez_cycle]*s.bezTrim;
        let CBL = (bez[bez_CL]*(1.0-X))+(bez[bez_BL]*X);
        let CBR = (bez[bez_CR]*(1.0-X))+(bez[bez_BR]*X);
        let BAL = (bez[bez_BL]*(1.0-X))+(bez[bez_AL]*X);
        let BAR = (bez[bez_BR]*(1.0-X))+(bez[bez_AR]*X);
        let CBAL = (bez[bez_BL]+(CBL*(1.0-X))+(BAL*X))*-0.0625;
        let CBAR = (bez[bez_BR]+(CBR*(1.0-X))+(BAR*X))*-0.0625;
        inputSampleL = CBAL+bez[bez_AvgOutSampL]; bez[bez_AvgOutSampL] = CBAL;
        inputSampleR = CBAR+bez[bez_AvgOutSampR]; bez[bez_AvgOutSampR] = CBAR;
        
        inputSampleL = (inputSampleL * s.wet)+(drySampleL * (1.0-s.wet));
        inputSampleR = (inputSampleR * s.wet)+(drySampleR * (1.0-s.wet));
        
        
    out[0] = inputSampleL; out[1] = inputSampleR;
    return out;
  }
  start();
  return { s, start, setup, frame, step, inputs };
}
