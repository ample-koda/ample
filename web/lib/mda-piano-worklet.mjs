// The AudioWorklet of the live mda-piano block: it hands blocks of 128 samples to the live stream (mda-piano-stream.mjs, the stepper the build runs) and
// passes on the messages { type: 'waves' | 'settings' | 'on' | 'off' | 'all-off' } (a time `at` is on the clock of the audio context). The waves come from
// the page (GET /api/mda-piano/waves, checked by twin-data.mjs) before the first note. @ample:mda-piano
import { setWaves, knobsOf, outputGain } from './mda-piano-core.mjs';
import { MdaPianoStream } from './mda-piano-stream.mjs';
import { bendable } from './bend-source.mjs';

const textOf = (params) => (name) => String(params?.[name] ?? '').trim().replace(/^"+|"+$/g, '');

class MdaPianoProcessor extends bendable(AudioWorkletProcessor) {
  constructor() {
    super();
    this.stream = null;
    this.ready = false;
    this.events = [];   // { frame, pitch, velocity } in time order; velocity 0 lets go
    this.port.onmessage = ({ data }) => {
      if (data.type === 'waves') { setWaves(new Uint8Array(data.bytes)); this.ready = true; }
      else if (data.type === 'settings') this.settings(data.params ?? {});
      else if (data.type === 'on') this.at(data.at, data.pitch, data.velocity ?? 96);
      else if (data.type === 'off') this.at(data.at, data.pitch, 0);
      else if (data.type === 'all-off') { this.events = []; this.stream?.allOff(); }
    };
  }

  settings(params) {
    const text = textOf(params), knobs = knobsOf(text), gain = text('enabled') === 'off' ? 0 : outputGain(text);
    if (!this.ready) { this.pending = params; return; }
    if (this.stream) this.stream.settings(knobs, gain);
    else this.stream = new MdaPianoStream(sampleRate, knobs, gain);
  }

  at(time, pitch, velocity) {
    const frame = Math.max(currentFrame, Math.round((time || 0) * sampleRate));
    this.events.push({ frame, pitch, velocity });
    this.events.sort((a, b) => a.frame - b.frame || a.velocity - b.velocity);
  }

  process(_inputs, outputs, parameters) {
    if (this.bent || parameters?.detune?.[0]) return this.bend(outputs, parameters);
    const out = outputs[0], left = out[0], right = out[1] || out[0], n = left.length;
    if (this.ready && this.pending) { const params = this.pending; this.pending = null; this.settings(params); }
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
registerProcessor('ample-mda-piano', MdaPianoProcessor);
