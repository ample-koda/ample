// The AudioWorklet of the live distortion: the same core as the offline render (distortion-core.mjs), a block of 128 samples at a time; the mix is inside it. @ample:distortion
import { setFloatAll } from './float-all.mjs';
import { DistortionCore, OVERSAMPLE_SINCE } from './distortion-core.mjs';
import { ChannelList } from './worklet-channels.mjs';

class DistortionProcessor extends AudioWorkletProcessor {
  constructor(options) {
    super();
    this.float = options?.processorOptions?.floatAll === true;   // ample 3: the cores leave their 16-bit steps out
    // the channel lists of process() are made once: a block makes no garbage (#2744)
    this.ins = new ChannelList(); this.outs = new ChannelList(); this.in1 = [null]; this.out1 = [null];
    this.core = new DistortionCore(sampleRate, 2);
    // the main thread sends the oversample word resolved (legacyOversample), so the version is not needed here
    this.core.configure(options.processorOptions?.params || {}, OVERSAMPLE_SINCE);
    this.port.onmessage = ({ data }) => this.core.configure(data.params || {}, OVERSAMPLE_SINCE);
  }

  process(inputs, outputs) {
    setFloatAll(this.float);
    const out = outputs[0], input = inputs[0];
    if (!input.length) { for (let c = 0; c < out.length; c++) out[c].fill(0); return true; }   // no for..of: 168 bytes a block until V8 compiles it away
    const n = out[0].length;
    if (input.length === 1 && out.length > 1) {
      this.in1[0] = input[0]; this.out1[0] = out[0];
      this.core.process(this.in1, this.out1, 0, n); out[1].set(out[0]); return true;
    }
    const count = Math.min(input.length, out.length);   // input.slice(0, out.length) and out.slice(0, input.length), as before
    this.core.process(this.ins.of(input, count), this.outs.of(out, count), 0, n);
    return true;
  }
}
registerProcessor('ample-distortion', DistortionProcessor);
