// The AudioWorklet of the live kCyberCity room (reverb 2.0, room { model kcybercity }): the frame model of the offline render (clientside-reverb-kcybercity.mjs),
// 128 frames at a time, so the room you hear while a knob moves is the room of the render. processorOptions { regen, position, dryWet } (0..1); messages
// { regen, position, dryWet } turn them and keep the tail, { suspended } empties the room. @ample:reverb
import { KCyberCityModel } from './clientside-reverb-kcybercity.mjs';

class KCyberCityProcessor extends AudioWorkletProcessor {
  constructor(options) {
    super();
    this.model = new KCyberCityModel();
    this.take(options?.processorOptions || {});
    this.suspended = false;
    this.port.onmessage = ({ data }) => {
      if ('suspended' in data) {
        this.suspended = Boolean(data.suspended);
        if (this.suspended) this.model.reset();
        return;
      }
      this.take(data);
    };
  }

  take({ regen = 0.5, position = 1, dryWet = 0.5 }) {
    this.model.set(regen, position, dryWet, sampleRate);
  }

  process(inputs, outputs) {
    if (this.suspended) return true;
    const input = inputs[0] || [], out = outputs[0], left = input[0], right = input[1] || input[0];
    for (let i = 0; i < out[0].length; i++) {
      const model = this.model, inputs = model.inputs;   // run() with the frame in inputs: no number passed or array made per frame (#2744)
      inputs[0] = left ? left[i] : 0; inputs[1] = right ? right[i] : 0;
      const frame = model.run(), l = frame[0], r = frame[1];
      out[0][i] = Math.max(-1, Math.min(1, l));
      if (out[1]) out[1][i] = Math.max(-1, Math.min(1, r));
    }
    return true;
  }
}
registerProcessor('ample-kcybercity', KCyberCityProcessor);
