// The AudioWorklet of the live mda DX10: the engine of the build (mda-dx10-core.mjs) with no notes of its own, played by messages
// { type: 'settings' | 'on' | 'off' | 'all-off' } (a time `at` is on the clock of the audio context). A note starts at its own frame: the block of 128
// is split there. Turning a knob calls the original's update() while the notes sound, as the plugin would. @ample:mda-dx10
import { DX10Engine } from './mda-dx10-core.mjs';
import { bendable } from './bend-source.mjs';

class DX10Processor extends bendable(AudioWorkletProcessor) {
  constructor() {
    super();
    this.engine = null; this.gain = 1; this.queue = [];
    this.port.onmessage = ({ data }) => {
      if (data.type === 'settings') {
        this.gain = data.gain;
        if (this.engine) this.engine.update(data.knobs); else this.engine = new DX10Engine(data.knobs, [], sampleRate);
      } else if (data.type === 'all-off') { this.queue.length = 0; this.engine?.allOff(); }
      else if (data.type === 'on' || data.type === 'off') {
        this.queue.push({ frame: Math.max(currentFrame, Math.round((data.at || 0) * sampleRate)), on: data.type === 'on', pitch: data.pitch, velocity: data.velocity });
        this.queue.sort((a, b) => a.frame - b.frame);
      }
    };
  }

  process(_inputs, outputs, parameters) {
    if (this.bent || parameters?.detune?.[0]) return this.bend(outputs, parameters);
    const out = outputs[0], left = out[0], right = out[1], n = left.length;
    if (!this.engine) return true;
    let at = 0;
    while (at < n) {
      while (this.queue.length && this.queue[0].frame <= currentFrame + at) {
        const e = this.queue.shift();
        if (e.on) this.engine.noteOn(e.pitch, e.velocity); else this.engine.noteOff(e.pitch);
      }
      const next = this.queue.length ? Math.min(n, this.queue[0].frame - currentFrame) : n;
      this.engine.render(left, next - at, at);
      at = next;
    }
    for (let i = 0; i < n; i++) { left[i] *= this.gain; if (right) right[i] = left[i]; }
    return true;
  }
}
registerProcessor('mda-dx10', DX10Processor);
