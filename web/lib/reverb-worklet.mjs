// The AudioWorklet of the live reverb: it runs the same core as the offline render (reverb-stream.mjs), a block of 128 samples at a time, so the room you hear while a knob
// moves is the room of the render. Messages { size, decay, mix } set the knobs. Without a connected input it goes on with silence, so the tail rings out. @ample:reverb
import { setFloatAll } from './float-all.mjs';
import { ReverbStream } from './reverb-stream.mjs';

class ReverbProcessor extends AudioWorkletProcessor {
  constructor(options) {
    super();
    this.float = options?.processorOptions?.floatAll === true;   // ample 3: the cores leave their 16-bit steps out
    this.left = new ReverbStream(sampleRate, 0);
    this.right = new ReverbStream(sampleRate, 1);
    if (options?.processorOptions) { this.left.configure(options.processorOptions); this.right.configure(options.processorOptions); }   // the knobs at the moment it is made
    this.suspended = false;   // a sleeping room is an empty room (reset on suspend): nothing old rings out on waking
    this.port.onmessage = ({ data }) => {
      if (data.floatAll !== undefined) this.float = data.floatAll === true;
      if ('suspended' in data) {
        this.suspended = Boolean(data.suspended);
        if (this.suspended) { this.left.reset(); this.right.reset(); }
        return;
      }
      this.left.configure(data);
      this.right.configure(data);
    };
  }

  process(inputs, outputs) {
    setFloatAll(this.float);
    if (this.suspended) return true;   // bypassed for CPU relief: silence out, no per-sample work
    const input = inputs[0] || [], out = outputs[0], left = input[0], right = input[1] || input[0];
    for (let i = 0; i < out[0].length; i++) {
      // run() with in and out: no number passed or returned per sample (#2744)
      this.left.in = left ? left[i] : 0; this.left.run(); out[0][i] = this.left.out;
      if (out[1]) { this.right.in = right ? right[i] : 0; this.right.run(); out[1][i] = this.right.out; }
    }
    return true;
  }
}
registerProcessor('ample-reverb', ReverbProcessor);
