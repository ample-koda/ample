// The AudioWorklet of the live felt piano (plan local-preview 3.4): messages { type: 'on', at, pitch, duration, exact (the block's maths, #2515) }
// start a note at a time on the clock of the audio context; the notes are
// played by the PianoVoice of piano-core.mjs, the class the build preview runs. Sixteen notes at most, the oldest is stolen. @ample:piano
import { PianoVoice } from './piano-core.mjs';
import { messageMath } from './sample-math.mjs';
import { bendable } from './bend-source.mjs';

class PianoProcessor extends bendable(AudioWorkletProcessor) {
  constructor() {
    super();
    this.voices = []; this.mono = new Float32Array(128);
    this.port.onmessage = ({ data }) => {
      if (data.type === 'on') {
        this.voices.push({ start: Math.max(currentFrame, Math.round(data.at * sampleRate)), voice: new PianoVoice(sampleRate, { pitch: data.pitch, length: Math.max(1, data.duration * sampleRate) },
          messageMath(data.exact)) });
        while (this.voices.length > 16) this.voices.shift();
      } else if (data.type === 'all-off') this.voices = [];
    };
  }

  process(_inputs, outputs, parameters) {
    if (this.bent || parameters?.detune?.[0]) return this.bend(outputs, parameters);
    const out = outputs[0], n = out[0].length, end = currentFrame + n;
    if (this.mono.length < n) this.mono = new Float32Array(n);
    this.mono.fill(0, 0, n);
    for (const slot of this.voices) if (slot.start < end) slot.voice.process(this.mono, Math.max(0, slot.start - currentFrame), n);
    // no garbage on the audio thread (#2744): the block is copied without a view, and the ended notes are taken out in place
    for (let c = 0; c < out.length; c++) { const channel = out[c], mono = this.mono; for (let i = 0; i < n; i++) channel[i] = mono[i]; }
    let kept = 0;
    for (let v = 0; v < this.voices.length; v++) if (!this.voices[v].voice.done) this.voices[kept++] = this.voices[v];
    this.voices.length = kept;
    return true;
  }
}
registerProcessor('ample-piano', PianoProcessor);
