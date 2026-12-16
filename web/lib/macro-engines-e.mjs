// Twin of the Plaits engines 5 (WaveTerrainEngine.cs) and 6 (StringMachineEngine.cs) (Plaits by Emilie Gillet, MIT; ported for the macro block).
import { f, trunc, constrain, semitonesToRatio, Interp, NaiveSvf, DIRTY, LP, onePole, STM, semitonesToRatioCore, Views } from './macro-stmlib.mjs';
import { noteToFrequency, sine, sineRaw, FastSineOscillator, MAX_BLOCK_SIZE, noteToFrequencyCore, sineCore } from './macro-oscillators.mjs';
import { tables } from './macro-tables.mjs';
import { Engine } from './macro-engines-a.mjs';
import { ChordBank, StringSynthOscillator, NUM_NOTES } from './macro-chords.mjs';
import { FxEngine, BITS32, layout } from './macro-fx.mjs';

const s8 = (b) => (b << 24) >> 24;
function terrainLookup(x, y, t) {
  x = f(f(x + 1) * 31);
  y = f(f(y + 1) * 31);
  const xi = ((x) | 0), xf = f(x - xi), yi = ((y) | 0), yf = f(y - yi);
  let row = yi * 64;
  const a0 = s8(t[row + xi]), b0 = s8(t[row + xi + 1]);
  const xy0 = f(a0 + f((b0 - a0) * xf));
  row += 64;
  const a1 = s8(t[row + xi]), b1 = s8(t[row + xi + 1]);
  const xy1 = f(a1 + f((b1 - a1) * xf));
  return f(f(xy0 + f(f(xy1 - xy0) * yf)) / 128);
}
function interpolateIntegratedWave(table, index, t) {
  const a = table[index], b = table[index + 1], c = table[index + 2];
  return f(f(b - a) + f(f(f(f(c - b) - b) + a) * t));
}
function terrainLookupWt(x, y, bank) {
  const sample = f(f(f(y + 1) * 0.5) * 128);
  const wt = f(f(f(x + 1) * 0.5) * 63);
  let waves = bank * 64 * 132;
  const si = ((sample) | 0), sf = f(sample - si), wi = ((wt) | 0), wf = f(wt - wi);
  const table = tables().integratedWaves;
  waves += wi * 132;
  const xy0 = interpolateIntegratedWave(table, waves + si, sf);
  waves += 132;
  const xy1 = interpolateIntegratedWave(table, waves + si, sf);
  return f(f(xy0 + f(f(xy1 - xy0) * wf)) / 1024);
}
const squash = (x, a) => { x = f(x * a); return f(x / f(1 + Math.abs(x))); };

const TR = new Float64Array(2);
export class WaveTerrainEngine extends Engine {
  constructor() { super(); this.path = new FastSineOscillator(); this.temp = new Float32Array(MAX_BLOCK_SIZE * 4); this.userTerrain = null; }
  init() { this.path.init(); this.offset = 0; this.terrain = 0; this.userTerrain = null; }
  loadUserData(data) { this.userTerrain = data && data.length >= 4096 ? data : null; }
  terrainAt(x, y, index) { TR[0] = x; TR[1] = y; this.terrainAtCore(index); return TR[0]; }
  // terrainAt of TR[0], TR[1], into TR[0]; squash, the terrain lookups and the integrated waves written out (#2744: no number into or out of a call)
  terrainAtCore(index) {
    const x = TR[0], y = TR[1], k = 4;
    switch (index) {
      case 0: {
        const s1 = f((STM[0] = f(k + f(x * f(1.273))), sineCore(), STM[0]) * 2), q = f(s1 / f(1 + Math.abs(s1)));
        TR[0] = f(f(q - (STM[0] = f(k + f(f(y * f(x + f(1.571))) * f(0.637))), sineCore(), STM[0])) * f(0.57));
        return;
      }
      case 1: { const xy = f(x * y); TR[0] = (STM[0] = f(k + f(f((STM[0] = f(k + f(f(x + y) * f(0.637))), sineCore(), STM[0]) / f(f(0.2) + f(xy * xy))) * f(0.159))), sineCore(), STM[0]); return; }
      case 2: { const xy = f(x * y); TR[0] = (STM[0] = f(k + f(f((STM[0] = f(k + f(f(2.387) * xy)), sineCore(), STM[0]) / f(f(0.35) + f(xy * xy))) * f(0.159))), sineCore(), STM[0]); return; }
      case 3: {
        const xy = f(x * y), xys = f(f(x - 0.25) * f(y + 0.25));
        TR[0] = (STM[0] = f(k + f(f(xy / f(2 + Math.abs(f(5 * xys)))) * f(6.366))), sineCore(), STM[0]);
        return;
      }
      case 4:
        TR[0] = (STM[0] = f(f(f(f(0.159) / f(f(0.17) + Math.abs(f(y - 0.25)))) + f(f(0.477) / f(f(0.35) + Math.abs(f(f(x + 0.5) * f(y + 1.5)))))) + k), sineCore(), STM[0]);
        return;
      case 5: case 6: case 7: {   // terrainLookupWt(x, y, 2 - (index - 5))
        const bank = 2 - (index - 5), sample = f(f(f(y + 1) * 0.5) * 128), wt = f(f(f(x + 1) * 0.5) * 63);
        let waves = bank * 64 * 132;
        const si = sample | 0, sf = f(sample - si), wi = wt | 0, wf = f(wt - wi), table = tables().integratedWaves;
        waves += wi * 132;
        let i = waves + si, a = table[i], b = table[i + 1], c = table[i + 2];
        const xy0 = f(f(b - a) + f(f(f(f(c - b) - b) + a) * sf));
        waves += 132;
        i = waves + si; a = table[i]; b = table[i + 1]; c = table[i + 2];
        const xy1 = f(f(b - a) + f(f(f(f(c - b) - b) + a) * sf));
        TR[0] = f(f(xy0 + f(f(xy1 - xy0) * wf)) / 1024);
        return;
      }
      case 8: {
        const t = this.userTerrain;
        if (!t) { TR[0] = 0; return; }
        const xs = f(f(x + 1) * 31), ys = f(f(y + 1) * 31);   // terrainLookup
        const xi = xs | 0, xf = f(xs - xi), yi = ys | 0, yf = f(ys - yi);
        let row = yi * 64;
        const a0 = s8(t[row + xi]), b0 = s8(t[row + xi + 1]);
        const xy0 = f(a0 + f((b0 - a0) * xf));
        row += 64;
        const a1 = s8(t[row + xi]), b1 = s8(t[row + xi + 1]);
        const xy1 = f(a1 + f((b1 - a1) * xf));
        TR[0] = f(f(xy0 + f(f(xy1 - xy0) * yf)) / 128);
        return;
      }
      default: TR[0] = 0;
    }
  }
  render(p, output, aux, enveloped) {
    const size = output.length;
    const pathX = (this.tempViews ??= new Views(this.temp)).at(0, 2 * size), pathY = (this.tempViews ??= new Views(this.temp)).at(2 * size, 4 * size);
    const f0 = (STM[0] = p.note, noteToFrequencyCore(), STM[0]);
    const attenuation = Math.max(f(1 - f(8 * f0)), 0);
    const radius = f(f(0.1) + f(f(f(f(0.9) * p.timbre) * attenuation) * f(2 - attenuation)));
    (this.path.a[0] = f(f0 * 0.5), this.path.a[1] = radius, this.path.renderInternalA(2, pathX, pathY));
    let omV = this.offset, omI = f(f(f(f(f(1.9) * p.morph) - 1) - omV) / size);
    const numTerrains = this.userTerrain ? 9 : 8;
    let tmV = this.terrain, tmI = f(f(f(Math.min(f(p.harmonics * f(1.05)), 1) * f(numTerrains - f(1.0001))) - tmV) / size);
    let ij = 0;
    for (let i = 0; i < size; i++) {
      const xOffset = (omV = f(omV + omI)), zv = (tmV = f(tmV + tmI)), zi = ((zv) | 0), zf = f(zv - zi);
      let outS = 0, auxS = 0;
      for (let j = 0; j < 2; j++) {
        const x = f(f(pathX[ij] * f(1 - Math.abs(xOffset))) + xOffset), y = pathY[ij];
        ++ij;
        TR[0] = x; TR[1] = y; this.terrainAtCore(zi);
        const z0 = TR[0];
        TR[0] = x; TR[1] = y; this.terrainAtCore(zi + 1);
        const z1 = TR[0];
        const z = f(z0 + f(f(z1 - z0) * zf));
        outS = f(outS + z);
        auxS = f(auxS + f(y + z));
      }
      output[i] = f(0.5 * outS);
      aux[i] = (STM[0] = f(1 + f(0.25 * auxS)), sineCore(), STM[0]);
    }
    this.offset = omV; this.terrain = tmV;   // the interpolated values back (Interp written out, #2744)
    return enveloped;
  }
}

const ENSEMBLE_LINES = layout(511, 511);
export class Ensemble {
  constructor() {
    this.engine = new FxEngine(1024, BITS32); this.phase1 = 0; this.phase2 = 0; this.amount = 0; this.depth = 0;
    this.phases = new Uint32Array(4);   // the two phases and their offsets: uint32 registers (#2744)
  }
  init() { this.phase1 = 0; this.phase2 = 0; }
  reset() { this.engine.clear(); }
  // FxEngine's steps and sineRaw written out (#2744: a number into or out of a call that is not inlined is a box, and the destructuring of the lines
  // made an iterator a block); the same float steps in the same order
  process(left, right) {
    const lineL = ENSEMBLE_LINES[0], lineR = ENSEMBLE_LINES[1], e = this.engine, k = f(0.33), mem = e.memory, mask = e.mask, sn = tables().sine;
    const lfo0 = e.lfo[0], lfo1 = e.lfo[1], ph = this.phases;
    let wp = e.writePtr, acc = e.accumulator, prev = e.previousRead, idx = 0, o = 0, n = 0, fr = 0, a0 = 0, b0 = 0, r = 0, t = 0;
    ph[0] = this.phase1; ph[1] = this.phase2;
    for (let i = 0; i < left.length; i++) {
      --wp;   // start
      if (wp < 0) wp += mask + 1;
      acc = 0; prev = 0;
      if ((wp & 31) === 0) {
        t = lfo0.y0; lfo0.y0 = f(f(lfo0.iir * lfo0.y0) - lfo0.y1); lfo0.y1 = t; e.lfoValue[0] = f(t + 0.5);
        t = lfo1.y0; lfo1.y0 = f(f(lfo1.iir * lfo1.y0) - lfo1.y1); lfo1.y1 = t; e.lfoValue[1] = f(t + 0.5);
      } else { e.lfoValue[0] = f(lfo0.y1 + 0.5); e.lfoValue[1] = f(lfo1.y1 + 0.5); }
      const dry = f(1 - f(this.amount * 0.5));
      ph[0] += 67289; ph[1] += 589980;
      ph[2] = ph[0] + 1417339207; ph[3] = ph[0] + 2834678415;
      const slow0 = sn[ph[0] >>> 23], slow120 = sn[ph[2] >>> 23], slow240 = sn[ph[3] >>> 23];
      ph[2] = ph[1] + 1417339207; ph[3] = ph[1] + 2834678415;
      const fast0 = sn[ph[1] >>> 23], fast120 = sn[ph[2] >>> 23], fast240 = sn[ph[3] >>> 23];
      const a = f(this.depth * 160), b = f(this.depth * 16);
      const mod1 = f(f(slow0 * a) + f(fast0 * b)), mod2 = f(f(slow120 * a) + f(fast120 * b)), mod3 = f(f(slow240 * a) + f(fast240 * b));
      acc = f(acc + f(left[i] * 1));   // read(left, 1), write(lineL, 0, 0)
      mem[(wp + lineL[0]) & mask] = acc; acc = f(acc * 0);
      acc = f(acc + f(right[i] * 1));
      mem[(wp + lineR[0]) & mask] = acc; acc = f(acc * 0);
      o = f(mod1 + 192); n = o | 0; fr = f(o - n);   // interpolate(lineL, mod1 + 192, k)
      a0 = mem[(wp + n + lineL[0]) & mask]; b0 = mem[(wp + n + lineL[0] + 1) & mask];
      r = f(a0 + f(f(b0 - a0) * fr)); prev = r; acc = f(acc + f(r * k));
      o = f(mod2 + 192); n = o | 0; fr = f(o - n);   // interpolate(lineL, mod2 + 192, k)
      a0 = mem[(wp + n + lineL[0]) & mask]; b0 = mem[(wp + n + lineL[0] + 1) & mask];
      r = f(a0 + f(f(b0 - a0) * fr)); prev = r; acc = f(acc + f(r * k));
      o = f(mod3 + 192); n = o | 0; fr = f(o - n);   // interpolate(lineR, mod3 + 192, k)
      a0 = mem[(wp + n + lineR[0]) & mask]; b0 = mem[(wp + n + lineR[0] + 1) & mask];
      r = f(a0 + f(f(b0 - a0) * fr)); prev = r; acc = f(acc + f(r * k));
      let wet = acc; acc = f(acc * 0);
      left[i] = f(f(wet * this.amount) + f(left[i] * dry));
      o = f(mod1 + 192); n = o | 0; fr = f(o - n);   // interpolate(lineR, mod1 + 192, k)
      a0 = mem[(wp + n + lineR[0]) & mask]; b0 = mem[(wp + n + lineR[0] + 1) & mask];
      r = f(a0 + f(f(b0 - a0) * fr)); prev = r; acc = f(acc + f(r * k));
      o = f(mod2 + 192); n = o | 0; fr = f(o - n);   // interpolate(lineR, mod2 + 192, k)
      a0 = mem[(wp + n + lineR[0]) & mask]; b0 = mem[(wp + n + lineR[0] + 1) & mask];
      r = f(a0 + f(f(b0 - a0) * fr)); prev = r; acc = f(acc + f(r * k));
      o = f(mod3 + 192); n = o | 0; fr = f(o - n);   // interpolate(lineL, mod3 + 192, k)
      a0 = mem[(wp + n + lineL[0]) & mask]; b0 = mem[(wp + n + lineL[0] + 1) & mask];
      r = f(a0 + f(f(b0 - a0) * fr)); prev = r; acc = f(acc + f(r * k));
      wet = acc; acc = f(acc * 0);
      right[i] = f(f(wet * this.amount) + f(right[i] * dry));
    }
    this.phase1 = ph[0]; this.phase2 = ph[1];
    e.writePtr = wp; e.accumulator = acc; e.previousRead = prev;
  }
}

const SM_REGISTRATIONS = [
  [1.0, 0.0, 0.0, 0.0, 0.0, 0.0], [0.5, 0.0, 0.5, 0.0, 0.0, 0.0], [0.4, 0.0, 0.2, 0.0, 0.4, 0.0],
  [0.3, 0.0, 0.0, 0.3, 0.0, 0.4], [0.3, 0.0, 0.0, 0.0, 0.0, 0.7], [0.2, 0.0, 0.0, 0.2, 0.0, 0.6],
  [0.0, 0.2, 0.1, 0.0, 0.2, 0.5], [0.0, 0.3, 0.0, 0.3, 0.0, 0.4], [0.0, 0.4, 0.0, 0.3, 0.0, 0.3],
  [0.0, 0.5, 0.0, 0.5, 0.0, 0.0], [0.0, 1.0, 0.0, 0.0, 0.0, 0.0],
].map((r) => Float32Array.from(r));

export class StringMachineEngine extends Engine {
  constructor() {
    super();
    this.chords = new ChordBank(); this.ensemble = new Ensemble(); this.divideDown = []; this.svf = [new NaiveSvf(), new NaiveSvf()];
    this.harmonics = new Float32Array(8); this._extended = false;
  }
  get extendedChords() { return this._extended; }
  set extendedChords(value) {
    if (value === this._extended) return;
    this._extended = value;
    this.chords.init(value);
    this.chords.reset();
  }
  init() {
    this.divideDown = Array.from({ length: NUM_NOTES }, () => { const d = new StringSynthOscillator(); d.init(); return d; });
    this.chords.init(this._extended);
    this.morphLp = 0; this.timbreLp = 0;
    this.svf[0].init(); this.svf[1].init(); this.ensemble.init();
  }
  reset() { this.chords.reset(); this.ensemble.reset(); }
  render(p, output, aux, enveloped) {
    const size = output.length;
    this.morphLp = f(this.morphLp + f(f(0.1) * f(p.morph - this.morphLp)));
    this.timbreLp = f(this.timbreLp + f(f(0.1) * f(p.timbre - this.timbreLp)));
    this.chords.parameter = p.harmonics; this.chords.setChordCore();
    const registration = f(Math.max(this.morphLp, 0) * f(11 - f(1.001)));
    const ri = ((registration) | 0), rf = f(registration - ri);
    for (let i = 0; i < 6; i++) { const a = SM_REGISTRATIONS[ri][i], b = SM_REGISTRATIONS[ri + 1][i]; this.harmonics[i] = f(a + f(f(b - a) * rf)); }
    this.harmonics[6] = 0;
    output.fill(0); aux.fill(0);
    const f0 = f((STM[0] = p.note, noteToFrequencyCore(), STM[0]) * f(0.998));
    for (let note = 0; note < NUM_NOTES; note++) {
      const noteF0 = f(f0 * this.chords.ratios[this.chords.chordIndex * NUM_NOTES + note]);   // ratio(note)
      const gain = (STM[0] = f(4 - f(noteF0 * 32)), STM[0] < 0 ? 0 : STM[0] > 1 ? 1 : STM[0]);
      (this.divideDown[note].a[0] = noteF0, this.divideDown[note].a[1] = f(0.25 * gain), this.divideDown[note].renderA(this.harmonics, (note & 1) !== 0 ? aux : output));
    }
    const cutoff = f(f(f(2.2) * f0) * (STM[0] = f(120 * p.timbre), semitonesToRatioCore(), STM[0]));
    (this.svf[0].io[0] = cutoff, this.svf[0].io[1] = 1, this.svf[0].setFQCore(DIRTY));
    (this.svf[1].io[0] = f(cutoff * 1.5), this.svf[1].io[1] = 1, this.svf[1].setFQCore(DIRTY));
    for (let i = 0; i < size; i++) {
      const l = (this.svf[0].io[0] = output[i], this.svf[0].processCore(LP), this.svf[0].io[0]), r = (this.svf[1].io[0] = aux[i], this.svf[1].processCore(LP), this.svf[1].io[0]);
      output[i] = f(f(f(0.66) * l) + f(f(0.33) * r));
      aux[i] = f(f(f(0.66) * r) + f(f(0.33) * l));
    }
    this.ensemble.amount = f(Math.abs(f(p.timbre - 0.5)) * 2);
    this.ensemble.depth = f(f(0.35) + f(f(0.65) * p.timbre));
    this.ensemble.process(output, aux);
    return enveloped;
  }
}
