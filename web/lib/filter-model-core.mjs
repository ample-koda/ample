// The filter with a model (filter 2.0) as a streaming core: the filters of the build (voice-filters.mjs), 128 samples at a time, for the live AudioWorklet
// (filter-model-worklet.mjs) and the node tests. filterModelSpec is the one reader of its values: the offline render (clientside-filter.mjs) reads them with it too.
// The cutoff wobble comes in as a second signal (the LFO wave of live-lfo.mjs filterWave, -1..1), as in filter-pair-core.mjs. @ample:filter-model
import { createFilter, takes } from './voice-filters.mjs';
import { unitNumber } from './unit-values.mjs';
import { REGISTER, exp2Core } from './engine-math.mjs';

/** How many samples a turned knob takes to its new value (twin of StreamingEffects.Ramp.Frames). */
export const GLIDE = 256;

const number = (value, fallback, min, max) => {
  const parsed = unitNumber(value, 'Hz', Number.NaN);
  return Math.max(min, Math.min(max, Number.isFinite(parsed) ? parsed : fallback));
};
const percent = (value) => number(String(value ?? '').replace('%', ''), 0, 0, 100);

/** The written model of a filter block, or '' for the filter without one (FilterVersions.IsTwo). */
export const filterModel = (params) => String(params?.model ?? '').trim().replace(/^"|"$/g, '').trim();

/** The values of a filter with a model: { type, model, slope, cutoff (Hz), resonance (%), drive (%), gainDb, vowel }. */
export const filterModelSpec = (params) => ({
  type: params.type || 'lowpass', model: filterModel(params), slope: Number.parseInt(String(params.slope ?? '12'), 10) || 12,
  cutoff: number(params.cutoff, 1000, 20, 20000), resonance: percent(params.resonance), drive: percent(params.drive),
  gainDb: number(params.gain, 0, -24, 24), vowel: number(params.vowel, 0, 0, 4),
});

const KNOBS = ['cutoff', 'resonance', 'drive', 'gainDb', 'vowel', 'depth'];
const CUTOFF = 0, RESONANCE = 1, DRIVE = 2, GAIN = 3, VOWEL = 4, DEPTH = 5;

export class FilterModelCore {
  constructor(rate, channels = 2) {
    this.rate = rate; this.channels = channels;
    this.filters = null; this.shape = '';
    // the knobs as they are heard now, where they go and the step of a sample: typed arrays, so nothing is boxed on the audio thread (#2744)
    this.now = new Float64Array(KNOBS.length); this.goal = new Float64Array(KNOBS.length); this.step = new Float64Array(KNOBS.length);
    this.left = 0;
  }

  /** Takes the values of filterModelSpec, with depth (octaves of the wobble, 0 = none). Another model, type or slope is another filter; the rest moves on the same memories. */
  configure(spec) {
    if (!takes(spec.model, spec.type)) return;   // the build refuses it: the filter that plays stays
    const shape = `${spec.model} ${spec.type} ${spec.slope}`, fresh = shape !== this.shape;
    for (let k = 0; k < KNOBS.length; k++) this.goal[k] = Number(spec[KNOBS[k]]) || 0;
    if (fresh) {
      this.shape = shape;
      this.filters = Array.from({ length: this.channels }, () => createFilter(spec, this.rate));
      this.now.set(this.goal);
      this.left = 0;
      return;
    }
    for (let k = 0; k < KNOBS.length; k++) this.step[k] = (this.goal[k] - this.now[k]) / GLIDE;
    this.left = GLIDE;
  }

  /** Filters ins[c][start..end) into outs[c]; `lfo` is the wave (or null when there is no wobble). */
  process(ins, outs, lfo, start, end) {
    const now = this.now, filters = this.filters;
    for (let i = start; i < end; i++) {
      if (this.left > 0) {
        this.left--;
        for (let k = 0; k < now.length; k++) now[k] = this.left === 0 ? this.goal[k] : now[k] + this.step[k];
        if (filters) for (let c = 0; c < filters.length; c++) filters[c].set(now[DRIVE], now[GAIN], now[VOWEL]);
      }
      if (lfo && now[DEPTH] > 0) { REGISTER[0] = now[DEPTH] * ((lfo[i] + 1) / 2); exp2Core(); } else REGISTER[0] = 1;
      const cutoff = Math.max(20, Math.min(20000, now[CUTOFF] * REGISTER[0])), resonance = now[RESONANCE];
      for (let c = 0; c < outs.length; c++) {
        const x = ins[Math.min(c, ins.length - 1)][i];
        if (!filters) { outs[c][i] = x; continue; }
        const filter = filters[c], frame = filter.frame;
        frame[0] = x; frame[1] = cutoff; frame[2] = resonance;
        filter.next();
        outs[c][i] = frame[0];
      }
    }
  }
}
