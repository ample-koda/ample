import { processDenoiseChannel } from './denoise.js';
import { sampleMath } from '../../../lib/sample-math.mjs';

self.onmessage = ({ data }) => {
  try {
    const channels = data.channels.map((buffer) => processDenoiseChannel(new Float32Array(buffer), data.sampleRate, data.params, sampleMath(data.exact)));
    self.postMessage({ channels: channels.map((channel) => channel.buffer) }, channels.map((channel) => channel.buffer));
  } catch (error) {
    self.postMessage({ error: error.message || 'The local denoise preview failed.' });
  }
};
