// The AudioWorklet of the live talkbox: input 0 is the carrier (the chain), input 1 the voice (the modulator), a block of 128 samples at a time through
// TalkboxStream (talkbox-stream.mjs). processorOptions { params, voiceGain } make it; messages { params }, { voiceGain } (a number, null for a silent voice,
// 'estimate' when the voice is not a take) and { key } change it. Nothing is allocated in process(). @ample:talkbox
import { TalkboxStream } from './talkbox-stream.mjs';

const gainOf = (value) => (value === 'estimate' || value === undefined ? undefined : value);

class TalkboxProcessor extends AudioWorkletProcessor {
  constructor(options) {
    super();
    const { params, voiceGain } = options.processorOptions || {};
    this.params = params || {};
    this.stream = new TalkboxStream(sampleRate, this.params, gainOf(voiceGain));
    this.voice = new Float32Array(128);
    this.silence = new Float32Array(128);
    this.useKey = false;   // { key: true } says that a sound is connected to the voice input
    this.port.onmessage = ({ data }) => {
      if ('key' in data) this.useKey = Boolean(data.key);
      if (data.params) this.params = data.params;
      if (data.params || 'voiceGain' in data) this.stream.configure(this.params, 'voiceGain' in data ? gainOf(data.voiceGain) : this.stream.voiceGain);
    };
  }

  process(inputs, outputs) {
    const out = outputs[0], input = inputs[0], key = this.useKey ? inputs[1] : null, frames = out[0].length;
    if (this.voice.length < frames) { this.voice = new Float32Array(frames); this.silence = new Float32Array(frames); }
    const left = input.length ? input[0] : this.silence, right = input.length > 1 ? input[1] : left;
    let voice = null;
    if (key && key.length) {
      const v = this.voice;
      if (key.length === 1) v.set(key[0].subarray(0, frames));
      else for (let i = 0; i < frames; i++) v[i] = (key[0][i] + key[1][i]) / 2;
      voice = v;
    }
    this.stream.process(left, right, voice, out[0], out[1] || out[0], frames);
    return true;
  }
}
registerProcessor('ample-talkbox', TalkboxProcessor);
