// The AudioWorklet of the live AlienSpaceship room (reverb 2.0, room { model alien-spaceship }): the plugin's translated loop as the offline render runs
// it (clientside-reverb-alien.mjs), 128 frames at a time. processorOptions { knobs } (regen, derez, filter, early, position, wet, 0..1); a message
// { knobs } turns them and keeps the tail, { suspended } empties the room. @ample:reverb
import { AlienSpaceshipModel } from './clientside-reverb-alien.mjs';

const grid16 = (value) => Math.max(-32768, Math.min(32767, Math.round(value * 32768))) / 32768;

class AlienSpaceshipProcessor extends AudioWorkletProcessor {
  constructor(options) {
    super();
    this.model = new AlienSpaceshipModel(sampleRate, options?.processorOptions?.knobs);
    this.suspended = false;
    this.port.onmessage = ({ data }) => {
      if ('suspended' in data) {
        this.suspended = Boolean(data.suspended);
        if (this.suspended) this.model.clear();
        return;
      }
      if (data.knobs) this.model.configure(data.knobs);
    };
  }

  process(inputs, outputs) {
    if (this.suspended) return true;
    const input = inputs[0] || [], out = outputs[0], left = input[0], right = input[1] || input[0];
    for (let i = 0; i < out[0].length; i++) {
      const [l, r] = this.model.next(left ? grid16(left[i]) : 0, right ? grid16(right[i]) : 0);
      out[0][i] = Math.max(-1, Math.min(1, l));
      if (out[1]) out[1][i] = Math.max(-1, Math.min(1, r));
    }
    return true;
  }
}
registerProcessor('ample-alien', AlienSpaceshipProcessor);
