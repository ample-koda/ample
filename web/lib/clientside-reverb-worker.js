import { processReverbBuffer } from './clientside-reverb.mjs';
import { setFloatAll } from './float-all.mjs';

self.onmessage = ({ data }) => {
  try {
    setFloatAll(data.floatAll === true);
    const channels = processReverbBuffer(data.channels.map((channel) => new Float32Array(channel)), data.params, data.sampleRate, undefined, data.timing || null, data.options || {});
    self.postMessage({ channels: channels.map((channel) => channel.buffer) }, channels.map((channel) => channel.buffer));
  } catch (error) { self.postMessage({ error: error.message || 'The local reverb preview failed.' }); }
};
