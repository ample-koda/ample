// The AudioWorklet of the live mda SubSynth: the same engine as the build (mda-subsynth-core.mjs), 128 frames at a time; a knob that turns keeps the
// filter memories (set). Always stereo out; a mono input feeds both sides, as the build's mono take does. @ample:mda-subsynth
import { SubSynthEngine, knobsOfText, toSample } from './mda-subsynth-core.mjs';

class SubSynthProcessor extends AudioWorkletProcessor {
  constructor(options) {
    super();
    const params = options.processorOptions?.params || {};
    this.off = params.enabled === 'off';
    this.engine = new SubSynthEngine(knobsOfText(params, sampleRate));
    this.a = new Float32Array(128); this.b = new Float32Array(128);
    this.port.onmessage = ({ data }) => {
      const p = data.params || {};
      this.off = p.enabled === 'off';
      this.engine.set(knobsOfText(p, sampleRate));
    };
  }

  process(inputs, outputs) {
    const out = outputs[0], input = inputs[0];
    const n = out[0].length;
    const l = input[0], r = input[1] ?? input[0];
    if (this.off) {
      for (let c = 0; c < out.length; c++) { if (input[c] ?? l) out[c].set(input[c] ?? l); else out[c].fill(0); }
      return true;
    }
    for (let i = 0; i < n; i++) { this.a[i] = l ? grid(l[i]) : 0; this.b[i] = r ? grid(r[i]) : 0; }
    this.engine.process(this.a, this.b, out[0], out[1] ?? new Float32Array(n), n);
    for (let c = 0; c < out.length; c++) for (let i = 0; i < n; i++) out[c][i] = toSample(out[c][i]) / 32768;
    return true;
  }
}

const grid = (x) => Math.fround(Math.max(-32768, Math.min(32767, Math.round(x * 32768))) / 32768);
registerProcessor('ample-mda-subsynth', SubSynthProcessor);
