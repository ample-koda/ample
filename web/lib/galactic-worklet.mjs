// The AudioWorklet of the live galactic: the core of the offline render (galactic-core.mjs, the engine's reverb sample for sample), a block of 128 samples at a time.
// The sound goes in and out on the 16-bit grid of the build; the dry/wet mix is inside the core (wet = 1 - (1 - mix)^3), so the graph passes the whole sound through.
// processorOptions { params }; messages { params } turn the knobs and keep the lines (a tail rings on). @ample:galactic
import { GalacticStage } from './galactic-core.mjs';

class GalacticProcessor extends AudioWorkletProcessor {
  constructor(options) {
    super();
    this.stage = new GalacticStage(sampleRate, options.processorOptions?.params || {});
    this.port.onmessage = ({ data }) => { if (data.params) this.stage.configure(data.params); };
  }

  process(inputs, outputs) {
    const out = outputs[0], input = inputs[0], n = out[0].length;
    // silence while nothing is connected, so the tail runs out
    const ins = input.length ? input : [new Float32Array(n)];
    this.stage.process(ins, out, 0, n);
    return true;
  }
}
registerProcessor('ample-galactic', GalacticProcessor);
