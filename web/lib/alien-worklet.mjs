// The AudioWorklet of the live AlienSpaceship room (reverb 2.0, room { model alien-spaceship }): the plugin's translated loop as the offline render runs
// it (clientside-reverb-alien.mjs), 128 frames at a time. processorOptions { knobs } (regen, derez, filter, early, position, wet, 0..1); a message
// { knobs } turns them and keeps the tail, { suspended } empties the room. @ample:reverb
import { setFloatAll } from './float-all.mjs';
import { AlienSpaceshipModel } from './clientside-reverb-alien.mjs';
import { GridScratch, gridClipped } from './sample-grid.mjs';

class AlienSpaceshipProcessor extends AudioWorkletProcessor {
  constructor(options) {
    super();
    this.float = options?.processorOptions?.floatAll === true;   // ample 3: the cores leave their 16-bit steps out
    this.model = new AlienSpaceshipModel(sampleRate, options?.processorOptions?.knobs);
    this.suspended = false;
    this.port.onmessage = ({ data }) => {
      if (data.floatAll !== undefined) this.float = data.floatAll === true;
      if ('suspended' in data) {
        this.suspended = Boolean(data.suspended);
        if (this.suspended) this.model.clear();
        return;
      }
      if (data.knobs) this.model.configure(data.knobs);
    };
  }

  process(inputs, outputs) {
    setFloatAll(this.float);
    if (this.suspended) return true;
    const input = inputs[0] || [], out = outputs[0], left = input[0], right = input[1] || input[0], n = out[0].length;
    // the input grid over the whole block (sample-grid.mjs): no number into or out of a call per sample (#2744)
    const s = (this.scratch ??= new GridScratch()).of(n), inL = s.inL, inR = s.inR;
    if (left) gridClipped(left, inL, 0, n); else inL.fill(0, 0, n);
    if (right) gridClipped(right, inR, 0, n); else inR.fill(0, 0, n);
    for (let i = 0; i < n; i++) {
      const model = this.model, inputs = model.inputs;   // run() with the frame in inputs: no number passed or array made per frame (#2744)
      inputs[0] = inL[i]; inputs[1] = inR[i];
      const frame = model.run(), l = frame[0], r = frame[1];
      out[0][i] = Math.max(-1, Math.min(1, l));
      if (out[1]) out[1][i] = Math.max(-1, Math.min(1, r));
    }
    return true;
  }
}
registerProcessor('ample-alien', AlienSpaceshipProcessor);
