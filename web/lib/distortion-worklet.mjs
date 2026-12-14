// The AudioWorklet of the live distortion: the same core as the offline render (distortion-core.mjs), a block of 128 samples at a time; the mix is inside it. @ample:distortion
import { DistortionCore, OVERSAMPLE_SINCE } from './distortion-core.mjs';

class DistortionProcessor extends AudioWorkletProcessor {
  constructor(options) {
    super();
    this.core = new DistortionCore(sampleRate, 2);
    // the main thread sends the oversample word resolved (legacyOversample), so the version is not needed here
    this.core.configure(options.processorOptions?.params || {}, OVERSAMPLE_SINCE);
    this.port.onmessage = ({ data }) => this.core.configure(data.params || {}, OVERSAMPLE_SINCE);
  }

  process(inputs, outputs) {
    const out = outputs[0], input = inputs[0];
    if (!input.length) { for (const channel of out) channel.fill(0); return true; }
    const n = out[0].length;
    if (input.length === 1 && out.length > 1) { this.core.process([input[0]], [out[0]], 0, n); out[1].set(out[0]); return true; }
    this.core.process(input.slice(0, out.length), out.slice(0, input.length), 0, n);
    return true;
  }
}
registerProcessor('ample-distortion', DistortionProcessor);
