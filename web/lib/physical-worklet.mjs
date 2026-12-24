// The AudioWorklet of the live physical block: it hands blocks of 128 samples to PhysicalLive (physical-stream.mjs) and passes on the messages
// { type: 'settings' | 'on' | 'off' | 'all-off' } (a time `at` is on the clock of the audio context). @ample:physical
import { PhysicalLive } from './physical-stream.mjs';
import { bendable } from './bend-source.mjs';

class PhysicalProcessor extends bendable(AudioWorkletProcessor) {
  constructor() {
    super();
    this.core = new PhysicalLive(sampleRate);
    this.port.onmessage = ({ data }) => {
      if (data.type === 'settings') this.core.settings(data.params, BigInt(data.seed ?? 1));
      else if (data.type === 'on') this.core.noteOn(data.pitch, data.velocity, data.at, data.fine);
      else if (data.type === 'off') this.core.noteOff(data.pitch, data.at);
      else if (data.type === 'all-off') this.core.allOff();
    };
  }

  process(_inputs, outputs, parameters) {
    if (this.bent || parameters?.detune?.[0]) return this.bend(outputs, parameters);
    const out = outputs[0];
    this.core.render(out[0], out[1] || out[0], out[0].length, currentTime);
    return true;
  }
}
registerProcessor('physical', PhysicalProcessor);
