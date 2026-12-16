// The AudioWorklet of the live mda SubSynth: the same engine as the build (mda-subsynth-core.mjs), 128 frames at a time; a knob that turns keeps the
// filter memories (set). Always stereo out; a mono input feeds both sides, as the build's mono take does. @ample:mda-subsynth
import { setFloatAll } from './float-all.mjs';
import { SubSynthEngine, knobsOfText } from './mda-subsynth-core.mjs';
import { gridClippedFloat, toSampleBlock } from './sample-grid.mjs';

class SubSynthProcessor extends AudioWorkletProcessor {
  constructor(options) {
    super();
    this.float = options?.processorOptions?.floatAll === true;   // ample 3: the cores leave their 16-bit steps out
    const params = options.processorOptions?.params || {};
    this.off = params.enabled === 'off';
    this.engine = new SubSynthEngine(knobsOfText(params, sampleRate));
    this.a = new Float32Array(128); this.b = new Float32Array(128);
    this.port.onmessage = ({ data }) => {
      if (data.floatAll !== undefined) this.float = data.floatAll === true;
      const p = data.params || {};
      this.off = p.enabled === 'off';
      this.engine.set(knobsOfText(p, sampleRate));
    };
  }

  process(inputs, outputs) {
    setFloatAll(this.float);
    const out = outputs[0], input = inputs[0];
    const n = out[0].length;
    const l = input[0], r = input[1] ?? input[0];
    if (this.off) {
      for (let c = 0; c < out.length; c++) { if (input[c] ?? l) out[c].set(input[c] ?? l); else out[c].fill(0); }
      return true;
    }
    // the grid at both ends over the whole block (sample-grid.mjs): no number into or out of a call per sample (#2744)
    gridClippedFloat(l, this.a, 0, n); gridClippedFloat(r, this.b, 0, n);
    this.engine.process(this.a, this.b, out[0], out[1] ?? (this.spare ??= new Float32Array(n)), n);
    for (let c = 0; c < out.length; c++) toSampleBlock(out[c], 0, n);
    return true;
  }
}

registerProcessor('ample-mda-subsynth', SubSynthProcessor);
