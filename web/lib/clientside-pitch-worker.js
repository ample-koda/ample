import { pitchChannel } from './pitch-core.mjs';

self.onmessage = ({ data }) => {
  try {
    const channels = data.channels.map((buffer) => pitchChannel(new Int16Array(buffer), data.cents, data.sampleRate, data.method));
    const buffers = channels.map((channel) => channel.buffer);
    self.postMessage({ channels: buffers }, buffers);
  } catch (error) { self.postMessage({ error: error.message || 'Local pitch processing failed.' }); }
};
