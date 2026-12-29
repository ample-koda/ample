// The AudioWorklet of the live filter with a model: the filters of the build (filter-model-core.mjs), 128 samples at a time. Input 0 is the sound, input 1 the LFO
// wave of the cutoff wobble (-1..1, unconnected = no wobble). processorOptions { spec } and messages { spec } turn the knobs and keep the memories. @ample:filter-model
import { FilterModelCore } from './filter-model-core.mjs';

class FilterModelProcessor extends AudioWorkletProcessor {
  constructor(options) {
    super();
    this.core = new FilterModelCore(sampleRate, 2);
    if (options.processorOptions?.spec) this.core.configure(options.processorOptions.spec);
    this.port.onmessage = ({ data }) => { if (data.spec) this.core.configure(data.spec); };
  }

  process(inputs, outputs) {
    const out = outputs[0], input = inputs[0], lfo = inputs[1]?.[0] || null;
    if (!input.length) { for (let c = 0; c < out.length; c++) out[c].fill(0); return true; }
    this.core.process(input, out, lfo, 0, out[0].length);
    return true;
  }
}
registerProcessor('ample-filter-model', FilterModelProcessor);
