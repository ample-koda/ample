import { processConvolutionBuffer } from './clientside-convolution.mjs';
import { sampleMath } from './sample-math.mjs';
import { setFloatAll } from './float-all.mjs';

self.onmessage = ({ data }) => {
  try {
    setFloatAll(data.floatAll === true);
    const input = data.channels.map((buffer) => new Float32Array(buffer));
    const channels = processConvolutionBuffer(input, new Float32Array(data.impulse), data.params, data.sampleRate, sampleMath(data.exact), undefined, data.timing);
    self.postMessage({ channels: channels.map((channel) => channel.buffer) }, channels.map((channel) => channel.buffer));
  } catch (error) { self.postMessage({ error: error.message || String(error) }); }
};
