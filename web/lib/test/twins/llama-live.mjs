import { formant, llamaSettings } from '../../clientside-delay-llama.mjs';
import { LlamaStream } from '../../llama-stream.mjs';

// played: [{ at, on | off | bend | settings }] with `at` in samples; every 97th sample of both sides
export default {
  formant: ({ index, vowel }) => formant(index, vowel),
  settings: ({ params, version }) => llamaSettings(params, version),
  play: ({ rate, frames, settings, played }) => {
    const stream = new LlamaStream(rate), left = new Float32Array(frames), right = new Float32Array(frames);
    stream.settings(settings);
    let at = 0;
    const until = (end) => { if (end > at) stream.render(left.subarray(at, end), right.subarray(at, end), end - at, at / rate); at = end; };
    for (const e of played) {
      until(e.at);
      if (e.on !== undefined) stream.noteOn(e.on, e.velocity);
      if (e.off !== undefined) stream.noteOff(e.off);
      if (e.bend !== undefined) stream.bend(e.bend);
      if (e.settings) stream.settings(e.settings);
    }
    until(frames);
    const some = (side) => [...side].filter((_, i) => i % 97 === 0);
    return { left: some(left), right: some(right) };
  },
};
