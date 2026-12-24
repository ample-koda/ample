// The AudioWorklet of the live modal block (Elements): it hands blocks of 128 samples to the live stream (modal-stream.mjs, the module the build runs)
// and passes on the messages { type: 'samples' | 'settings' | 'on' | 'off' | 'all-off' } (a time `at` is on the clock of the audio context). The
// exciter samples come from the page (GET /api/modal/samples, checked by twin-data.mjs) before the first note. @ample:modal
import { setSamples, knobsOf, gainFactor } from './modal-core.mjs';
import { ModalStream } from './modal-stream.mjs';
import { bendable } from './bend-source.mjs';

const textOf = (params) => (name) => String(params?.[name] ?? '').trim().replace(/^"+|"+$/g, '');

class ModalProcessor extends bendable(AudioWorkletProcessor) {
  constructor() {
    super();
    this.stream = null;
    this.ready = false;
    this.events = [];   // { frame, pitch, velocity } in the order they come; velocity 0 lets go
    this.port.onmessage = ({ data }) => {
      if (data.type === 'samples') { setSamples(new Uint8Array(data.bytes)); this.ready = true; }
      else if (data.type === 'settings') this.settings(data.params ?? {}, data.seed ?? 0);
      else if (data.type === 'on') this.at(data.at, data.pitch, data.velocity ?? 96);
      else if (data.type === 'off') this.at(data.at, data.pitch, 0);
      else if (data.type === 'all-off') { this.events = []; this.stream?.allOff(); }
    };
  }

  settings(params, seed) {
    const text = textOf(params), knobs = knobsOf(text), gain = text('enabled') === 'off' ? 0 : gainFactor(text('gain'));
    if (!this.ready) { this.pending = { params, seed }; return; }
    if (this.stream && this.seed === seed) this.stream.settings(knobs, gain);
    else { this.stream = new ModalStream(sampleRate, knobs, seed, gain); this.seed = seed; }
  }

  at(time, pitch, velocity) {
    const frame = Math.max(currentFrame, Math.round((time || 0) * sampleRate));
    this.events.push({ frame, pitch, velocity });
    this.events.sort((a, b) => a.frame - b.frame);
  }

  process(_inputs, outputs, parameters) {
    if (this.bent || parameters?.detune?.[0]) return this.bend(outputs, parameters);
    const out = outputs[0], left = out[0], right = out[1] || out[0], n = left.length;
    if (this.ready && this.pending) { const { params, seed } = this.pending; this.pending = null; this.settings(params, seed); }
    if (!this.stream) { left.fill(0); right.fill(0); return true; }
    let done = 0;
    while (done < n) {
      while (this.events.length && this.events[0].frame <= currentFrame + done) {
        const e = this.events.shift();
        if (e.velocity > 0) this.stream.noteOn(e.pitch, e.velocity); else this.stream.noteOff(e.pitch);
      }
      const next = this.events.length ? Math.min(n, this.events[0].frame - currentFrame) : n;
      const count = Math.max(1, next - done);
      this.stream.render(left, right, count, done);
      done += count;
    }
    return true;
  }
}
registerProcessor('ample-modal', ModalProcessor);
