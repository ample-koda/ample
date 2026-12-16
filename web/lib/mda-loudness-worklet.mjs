// The AudioWorklet of the live mda Loudness: the same engine as the build (mda-loudness-core.mjs), 128 frames at a time; a knob that turns keeps the
// filter memories (set). Always stereo out; a mono input feeds both sides, as the build's mono take does. @ample:mda-loudness
import { setFloatAll } from './float-all.mjs';
import { LoudnessEngine, knobsOfText } from './mda-loudness-core.mjs';
import { gridClippedFloat, toSampleBlock } from './sample-grid.mjs';

class LoudnessProcessor extends AudioWorkletProcessor {
  constructor(options) {
    super();
    this.float = options?.processorOptions?.floatAll === true;   // ample 3: the cores leave their 16-bit steps out
    const params = options.processorOptions?.params || {};
    // float: ample 3 with float takes (the preview passes it): the sound is not gridded in and not rounded out
    this.float = options.processorOptions?.float === true;
    this.off = params.enabled === 'off';
    this.engine = new LoudnessEngine(sampleRate, knobsOfText(params));
    this.a = new Float32Array(128); this.b = new Float32Array(128);
    this.port.onmessage = ({ data }) => {
      if (data.floatAll !== undefined) this.float = data.floatAll === true;
      const p = data.params || {};
      this.off = p.enabled === 'off';
      this.engine.set(knobsOfText(p));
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
    if (this.float) {
      for (let i = 0; i < n; i++) { this.a[i] = l ? l[i] : 0; this.b[i] = r ? r[i] : 0; }
    }
    else { gridClippedFloat(l, this.a, 0, n); gridClippedFloat(r, this.b, 0, n); }
    this.engine.process(this.a, this.b, out[0], out[1] ?? (this.spare ??= new Float32Array(n)), n);
    if (!this.float) for (let c = 0; c < out.length; c++) toSampleBlock(out[c], 0, n);
    return true;
  }
}

registerProcessor('ample-mda-loudness', LoudnessProcessor);
