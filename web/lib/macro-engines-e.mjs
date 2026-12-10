// Twin of the Plaits engines 5 (WaveTerrainEngine.cs) and 6 (StringMachineEngine.cs) (Plaits by Emilie Gillet, MIT; ported for the macro block).
import { f, trunc, constrain, semitonesToRatio, Interp, NaiveSvf, DIRTY, LP, onePole } from './macro-stmlib.mjs';
import { noteToFrequency, sine, sineRaw, FastSineOscillator, MAX_BLOCK_SIZE } from './macro-oscillators.mjs';
import { tables } from './macro-tables.mjs';
import { Engine } from './macro-engines-a.mjs';
import { ChordBank, StringSynthOscillator, NUM_NOTES } from './macro-chords.mjs';
import { FxEngine, BITS32, layout } from './macro-fx.mjs';

const s8 = (b) => (b << 24) >> 24;
function terrainLookup(x, y, t) {
  x = f(f(x + 1) * 31);
  y = f(f(y + 1) * 31);
  const xi = trunc(x), xf = f(x - xi), yi = trunc(y), yf = f(y - yi);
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
  const si = trunc(sample), sf = f(sample - si), wi = trunc(wt), wf = f(wt - wi);
  const table = tables().integratedWaves;
  waves += wi * 132;
  const xy0 = interpolateIntegratedWave(table, waves + si, sf);
  waves += 132;
  const xy1 = interpolateIntegratedWave(table, waves + si, sf);
  return f(f(xy0 + f(f(xy1 - xy0) * wf)) / 1024);
}
const squash = (x, a) => { x = f(x * a); return f(x / f(1 + Math.abs(x))); };

export class WaveTerrainEngine extends Engine {
  constructor() { super(); this.path = new FastSineOscillator(); this.temp = new Float32Array(MAX_BLOCK_SIZE * 4); this.userTerrain = null; }
  init() { this.path.init(); this.offset = 0; this.terrain = 0; this.userTerrain = null; }
  loadUserData(data) { this.userTerrain = data && data.length >= 4096 ? data : null; }
  terrainAt(x, y, index) {
    const k = 4;
    switch (index) {
      case 0: return f(f(squash(sine(f(k + f(x * f(1.273)))), 2) - sine(f(k + f(f(y * f(x + f(1.571))) * f(0.637))))) * f(0.57));
      case 1: { const xy = f(x * y); return sine(f(k + f(f(sine(f(k + f(f(x + y) * f(0.637)))) / f(f(0.2) + f(xy * xy))) * f(0.159)))); }
      case 2: { const xy = f(x * y); return sine(f(k + f(f(sine(f(k + f(f(2.387) * xy))) / f(f(0.35) + f(xy * xy))) * f(0.159)))); }
      case 3: {
        const xy = f(x * y), xys = f(f(x - 0.25) * f(y + 0.25));
        return sine(f(k + f(f(xy / f(2 + Math.abs(f(5 * xys)))) * f(6.366))));
      }
      case 4:
        return sine(f(f(f(f(0.159) / f(f(0.17) + Math.abs(f(y - 0.25)))) + f(f(0.477) / f(f(0.35) + Math.abs(f(f(x + 0.5) * f(y + 1.5)))))) + k));
      case 5: case 6: case 7: return terrainLookupWt(x, y, 2 - (index - 5));
      case 8: return this.userTerrain ? terrainLookup(x, y, this.userTerrain) : 0;
      default: return 0;
    }
  }
  render(p, output, aux, enveloped) {
    const size = output.length;
    const pathX = this.temp.subarray(0, 2 * size), pathY = this.temp.subarray(2 * size, 4 * size);
    const f0 = noteToFrequency(p.note);
    const attenuation = Math.max(f(1 - f(8 * f0)), 0);
    const radius = f(f(0.1) + f(f(f(f(0.9) * p.timbre) * attenuation) * f(2 - attenuation)));
    this.path.renderQuadrature(f(f0 * 0.5), radius, pathX, pathY);
    const om = new Interp(this, 'offset', f(f(f(1.9) * p.morph) - 1), size);
    const numTerrains = this.userTerrain ? 9 : 8;
    const tm = new Interp(this, 'terrain', f(Math.min(f(p.harmonics * f(1.05)), 1) * f(numTerrains - f(1.0001))), size);
    let ij = 0;
    for (let i = 0; i < size; i++) {
      const xOffset = om.next(), zv = tm.next(), zi = trunc(zv), zf = f(zv - zi);
      let outS = 0, auxS = 0;
      for (let j = 0; j < 2; j++) {
        const x = f(f(pathX[ij] * f(1 - Math.abs(xOffset))) + xOffset), y = pathY[ij];
        ++ij;
        const z0 = this.terrainAt(x, y, zi), z1 = this.terrainAt(x, y, zi + 1);
        const z = f(z0 + f(f(z1 - z0) * zf));
        outS = f(outS + z);
        auxS = f(auxS + f(y + z));
      }
      output[i] = f(0.5 * outS);
      aux[i] = sine(f(1 + f(0.25 * auxS)));
    }
    return enveloped;
  }
}

const ENSEMBLE_LINES = layout(511, 511);
export class Ensemble {
  constructor() { this.engine = new FxEngine(1024, BITS32); this.phase1 = 0; this.phase2 = 0; this.amount = 0; this.depth = 0; }
  init() { this.phase1 = 0; this.phase2 = 0; }
  reset() { this.engine.clear(); }
  process(left, right) {
    const [lineL, lineR] = ENSEMBLE_LINES, e = this.engine, k = f(0.33);
    for (let i = 0; i < left.length; i++) {
      e.start();
      const dry = f(1 - f(this.amount * 0.5));
      this.phase1 = (this.phase1 + 67289) >>> 0;
      this.phase2 = (this.phase2 + 589980) >>> 0;
      const slow0 = sineRaw(this.phase1), slow120 = sineRaw((this.phase1 + 1417339207) >>> 0), slow240 = sineRaw((this.phase1 + 2834678415) >>> 0);
      const fast0 = sineRaw(this.phase2), fast120 = sineRaw((this.phase2 + 1417339207) >>> 0), fast240 = sineRaw((this.phase2 + 2834678415) >>> 0);
      const a = f(this.depth * 160), b = f(this.depth * 16);
      const mod1 = f(f(slow0 * a) + f(fast0 * b)), mod2 = f(f(slow120 * a) + f(fast120 * b)), mod3 = f(f(slow240 * a) + f(fast240 * b));
      e.read(left[i], 1); e.write(lineL, 0, 0);
      e.read(right[i], 1); e.write(lineR, 0, 0);
      e.interpolate(lineL, f(mod1 + 192), k); e.interpolate(lineL, f(mod2 + 192), k); e.interpolate(lineR, f(mod3 + 192), k);
      let wet = e.writeOut(0);
      left[i] = f(f(wet * this.amount) + f(left[i] * dry));
      e.interpolate(lineR, f(mod1 + 192), k); e.interpolate(lineR, f(mod2 + 192), k); e.interpolate(lineL, f(mod3 + 192), k);
      wet = e.writeOut(0);
      right[i] = f(f(wet * this.amount) + f(right[i] * dry));
    }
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
    this.morphLp = onePole(this.morphLp, p.morph, f(0.1));
    this.timbreLp = onePole(this.timbreLp, p.timbre, f(0.1));
    this.chords.setChord(p.harmonics);
    const registration = f(Math.max(this.morphLp, 0) * f(11 - f(1.001)));
    const ri = trunc(registration), rf = f(registration - ri);
    for (let i = 0; i < 6; i++) { const a = SM_REGISTRATIONS[ri][i], b = SM_REGISTRATIONS[ri + 1][i]; this.harmonics[i] = f(a + f(f(b - a) * rf)); }
    this.harmonics[6] = 0;
    output.fill(0); aux.fill(0);
    const f0 = f(noteToFrequency(p.note) * f(0.998));
    for (let note = 0; note < NUM_NOTES; note++) {
      const noteF0 = f(f0 * this.chords.ratio(note));
      const gain = constrain(f(4 - f(noteF0 * 32)), 0, 1);
      this.divideDown[note].render(noteF0, this.harmonics, f(0.25 * gain), (note & 1) !== 0 ? aux : output);
    }
    const cutoff = f(f(f(2.2) * f0) * semitonesToRatio(f(120 * p.timbre)));
    this.svf[0].setFQ(DIRTY, cutoff, 1);
    this.svf[1].setFQ(DIRTY, f(cutoff * 1.5), 1);
    for (let i = 0; i < size; i++) {
      const l = this.svf[0].process(LP, output[i]), r = this.svf[1].process(LP, aux[i]);
      output[i] = f(f(f(0.66) * l) + f(f(0.33) * r));
      aux[i] = f(f(f(0.66) * r) + f(f(0.33) * l));
    }
    this.ensemble.amount = f(Math.abs(f(p.timbre - 0.5)) * 2);
    this.ensemble.depth = f(f(0.35) + f(f(0.65) * p.timbre));
    this.ensemble.process(output, aux);
    return enveloped;
  }
}
