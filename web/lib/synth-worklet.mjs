// The AudioWorklet of the live synth block (plan local-preview 3.3): notes arrive as messages { type: 'on', at, pitch, velocity, duration, pan, fine } with `at` on the clock of the audio
// context and are played by the integer voice of synth-one.mjs (the server's SynthVoice), so a note on the piano roll sounds like the render of it: the voices are summed in
// integers, the block's low pass runs over the sum and the sum is clipped to 16 bits, as the build does. { type: 'settings', params, stereo } sets the block's knobs for the notes that
// start after it (stereo: the clip has a panned note, so every note goes through the pan table as in the build). At most 16 notes sound at once: the oldest is stolen. @ample:synth
import { SynthVoice, synthSettings } from './synth-core.mjs';
import { SynthOneOutput } from './synth-one.mjs';
import { bendable } from './bend-source.mjs';

const MAX_VOICES = 16;

class SynthProcessor extends bendable(AudioWorkletProcessor) {
  constructor() {
    super();
    this.settings = synthSettings({}, sampleRate); this.output = new SynthOneOutput(this.settings); this.voices = []; this.stereo = false;
    this.sumL = new Float64Array(128); this.sumR = new Float64Array(128);
    this.port.onmessage = ({ data }) => {
      if (data.type === 'settings') { this.settings = synthSettings(data.params || {}, sampleRate); this.output = new SynthOneOutput(this.settings); this.stereo = !!data.stereo; }
      else if (data.type === 'on') {
        if (!this.settings.enabled) return;
        const start = Math.max(currentFrame, Math.round(data.at * sampleRate));
        this.voices.push({ start, voice: new SynthVoice(this.settings, { pitch: data.pitch, velocity: data.velocity, held: Math.max(1, Math.floor(data.duration * sampleRate)), pan: data.pan, fine: data.fine }) });
        while (this.voices.length > MAX_VOICES) this.voices.shift();   // oldest first: they were pushed in order of arrival
      } else if (data.type === 'all-off') this.voices = [];
    };
  }

  process(_inputs, outputs, parameters) {
    if (this.bent || parameters?.detune?.[0]) return this.bend(outputs, parameters);
    const out = outputs[0], left = out[0], right = out[1] || out[0], n = left.length, end = currentFrame + n;
    if (this.sumL.length < n) { this.sumL = new Float64Array(n); this.sumR = new Float64Array(n); }
    this.sumL.fill(0, 0, n); this.sumR.fill(0, 0, n);
    const voices = this.voices;
    for (let v = 0; v < voices.length; v++) {
      const slot = voices[v];
      if (slot.start >= end) continue;
      slot.voice.process(this.sumL, this.sumR, Math.max(0, slot.start - currentFrame), n, this.stereo);
    }
    this.output.finish(this.sumL, this.sumR, left, right, n);
    // the voices that are done leave in place, in order (a filter made a new array every block, #2744)
    let kept = 0;
    for (let v = 0; v < voices.length; v++) if (!voices[v].voice.done) voices[kept++] = voices[v];
    voices.length = kept;
    return true;
  }
}
registerProcessor('ample-synth', SynthProcessor);
