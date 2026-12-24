// The AudioWorklet of the live mda ePiano: the engine of the build (mda-epiano-core.mjs) with no notes of its own, played by messages
// { type: 'waves' | 'settings' | 'on' | 'off' | 'all-off' } (a time `at` is on the clock of the audio context). A note starts at its own frame: the
// block of 128 is split there. Turning a knob calls the original's update() while the notes sound, as the plugin would. @ample:mda-epiano
import { EPianoEngine, setWaves } from './mda-epiano-core.mjs';
import { bendable } from './bend-source.mjs';

class EPianoProcessor extends bendable(AudioWorkletProcessor) {
  constructor() {
    super();
    this.engine = null; this.knobs = null; this.gain = 1; this.queue = [];
    this.port.onmessage = ({ data }) => {
      if (data.type === 'waves') { setWaves(data.waves); if (this.knobs) this.engine = new EPianoEngine(this.knobs, [], sampleRate); }
      else if (data.type === 'settings') {
        this.knobs = data.knobs; this.gain = data.gain;
        if (this.engine) this.engine.update(data.knobs);
        else try { this.engine = new EPianoEngine(data.knobs, [], sampleRate); } catch { /* the waves come later */ }
      } else if (data.type === 'all-off') { this.queue.length = 0; this.engine?.allOff(); }
      else if (data.type === 'on' || data.type === 'off') {
        this.queue.push({ frame: Math.max(currentFrame, Math.round((data.at || 0) * sampleRate)), on: data.type === 'on', pitch: data.pitch, velocity: data.velocity });
        this.queue.sort((a, b) => a.frame - b.frame);
      }
    };
  }

  process(_inputs, outputs, parameters) {
    if (this.bent || parameters?.detune?.[0]) return this.bend(outputs, parameters);
    const out = outputs[0], left = out[0], right = out[1] || out[0], n = left.length;
    if (!this.engine) return true;
    let at = 0;
    while (at < n) {
      while (this.queue.length && this.queue[0].frame <= currentFrame + at) {
        const e = this.queue.shift();
        if (e.on) this.engine.noteOn(e.pitch, e.velocity); else this.engine.noteOff(e.pitch);
      }
      const next = this.queue.length ? Math.min(n, this.queue[0].frame - currentFrame) : n;
      this.engine.render(left, right, next - at, at);
      at = next;
    }
    for (let i = 0; i < n; i++) { left[i] *= this.gain; if (right !== left) right[i] *= this.gain; }
    return true;
  }
}
registerProcessor('mda-epiano', EPianoProcessor);
