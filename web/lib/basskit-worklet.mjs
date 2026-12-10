// The AudioWorklet of the live basskit: the core of the offline render (basskit-core.mjs, the engine's bass enhancer bit for bit), a block of 128 samples at a time.
// The sound goes in and out on the 16-bit grid of the build. processorOptions { params }; messages { params } turn the knobs and keep the state. @ample:basskit
import { BassKitStage } from './basskit-core.mjs';

class BassKitProcessor extends AudioWorkletProcessor {
  constructor(options) {
    super();
    this.stage = new BassKitStage(sampleRate, options.processorOptions?.params || {});
    this.port.onmessage = ({ data }) => { if (data.params) this.stage.configure(data.params); };
  }

  process(inputs, outputs) {
    const out = outputs[0], input = inputs[0], n = out[0].length;
    // silence while nothing is connected
    const ins = input.length ? input : [new Float32Array(n)];
    this.stage.process(ins, out, 0, n);
    return true;
  }
}
registerProcessor('ample-basskit', BassKitProcessor);
