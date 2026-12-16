import { stretchChannel } from './stretch-core.mjs';
import { setFloatAll } from './float-all.mjs';

self.onmessage = ({ data }) => {
  try {
    setFloatAll(data.floatAll === true);   // ample 3: the input is float samples and the core leaves its 16-bit steps out
    const read = (buffer) => (data.floatAll === true ? new Float32Array(buffer) : new Int16Array(buffer));
    const channels = data.channels.map((buffer) => stretchChannel(read(buffer), data.speed, data.sampleRate));
    const buffers = channels.map((channel) => channel.buffer);
    self.postMessage({ channels: buffers }, buffers);
  } catch (error) { self.postMessage({ error: error.message || 'Local stretch processing failed.' }); }
};
