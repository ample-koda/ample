import { previewToneSamples } from '../../preview-tone.mjs';

export default {
  tone: ({ pitch, velocity, seconds, rate, from }) => {
    const samples = previewToneSamples(pitch, velocity, seconds, rate);
    return { frames: samples.length, samples: [...samples.slice(from, from + 48)] };
  },
};
