import { processGranularBuffer } from './clientside-granular.mjs';
import { setFloatAll } from './float-all.mjs';

self.onmessage = ({ data }) => {
  try {
    setFloatAll(data.floatAll === true);
    const channels = processGranularBuffer(data.channels.map((buffer) => new Float32Array(buffer)), data.rate, data.params, data.seed, undefined, data.timing);
    self.postMessage({ channels: channels.map((channel) => channel.buffer) }, channels.map((channel) => channel.buffer));
  } catch (error) { self.postMessage({ error: error.message || String(error) }); }
};
