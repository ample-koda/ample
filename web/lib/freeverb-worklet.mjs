// The AudioWorklet of the live Freeverb room (reverb 2.0, room { model freeverb }): the frame model of the offline render (clientside-reverb-freeverb.mjs),
// 128 frames at a time, so the room you hear while a knob moves is the room of the render. processorOptions { knobs, freeze } (knobs: roomSize, damping,
// width, wet, dry, mix, 0..1, and flavour jezar or stk; freeze: the level 0..1); messages { knobs, freeze } turn them and keep the tail, { suspended } empties the room. @ample:reverb
import { FreeverbModel, FreeverbStkModel, freeverbFrozen } from './clientside-reverb-freeverb.mjs';

class FreeverbProcessor extends AudioWorkletProcessor {
  constructor(options) {
    super();
    this.model = new FreeverbModel(sampleRate);
    this.frozen = false;
    this.take(options?.processorOptions || {});
    this.suspended = false;
    this.port.onmessage = ({ data }) => {
      if ('suspended' in data) {
        this.suspended = Boolean(data.suspended);
        if (this.suspended) this.model.clear();
        return;
      }
      this.take(data);
    };
  }

  take({ knobs, freeze }) {
    if (knobs) {
      // a turn to the other flavour is another model (an empty room); a turn inside one flavour keeps the tail
      const stk = knobs.flavour === 'stk';
      if (stk !== this.model instanceof FreeverbStkModel) this.model = stk ? new FreeverbStkModel(sampleRate) : new FreeverbModel(sampleRate);
      this.model.configure(knobs);
    }
    if (freeze !== undefined) this.frozen = freeverbFrozen(freeze);
  }

  process(inputs, outputs) {
    if (this.suspended) return true;
    const input = inputs[0] || [], out = outputs[0], left = input[0], right = input[1] || input[0];
    for (let i = 0; i < out[0].length; i++) {
      const model = this.model, inputs = model.inputs;   // run() with the frame in inputs: no number passed or array made per frame (#2744)
      inputs[0] = left ? left[i] : 0; inputs[1] = right ? right[i] : 0;
      const frame = model.run(this.frozen), l = frame[0], r = frame[1];
      out[0][i] = Math.max(-1, Math.min(1, l));
      if (out[1]) out[1][i] = Math.max(-1, Math.min(1, r));
    }
    return true;
  }
}
registerProcessor('ample-freeverb', FreeverbProcessor);
