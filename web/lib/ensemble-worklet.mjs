// The AudioWorklet of the live StereoEnsemble (a chorus with voices { model stereo-ensemble }): the core of the offline render
// (stereo-ensemble-core.mjs, the engine's StereoEnsembleCore sample for sample), 128 samples at a time on the 16-bit grid of the build.
// processorOptions { ensemble: { depth, level } }; messages { ensemble } turn the knobs and keep the lines. @ample:chorus
import { StereoEnsembleStage } from './stereo-ensemble-core.mjs';

class EnsembleProcessor extends AudioWorkletProcessor {
  constructor(options) {
    super();
    this.stage = new StereoEnsembleStage(sampleRate, options.processorOptions?.ensemble || {});
    this.port.onmessage = ({ data }) => { if (data.ensemble) this.stage.configure(data.ensemble); };
  }

  process(inputs, outputs) {
    const out = outputs[0], input = inputs[0], n = out[0].length;
    this.stage.process(input.length ? input : [new Float32Array(n)], out, 0, n);
    return true;
  }
}
registerProcessor('ample-ensemble', EnsembleProcessor);
