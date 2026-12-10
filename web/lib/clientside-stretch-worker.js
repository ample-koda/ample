import { stretchChannel } from './stretch-core.mjs';

self.onmessage = ({ data }) => {
  try {
    const channels = data.channels.map((buffer) => stretchChannel(new Int16Array(buffer), data.speed, data.sampleRate));
    const buffers = channels.map((channel) => channel.buffer);
    self.postMessage({ channels: buffers }, buffers);
  } catch (error) { self.postMessage({ error: error.message || 'Local stretch processing failed.' }); }
};
