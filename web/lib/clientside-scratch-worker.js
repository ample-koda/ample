import { processScratchBuffer } from './clientside-scratch.mjs';
import { setFloatAll } from './float-all.mjs';

self.onmessage = ({ data }) => {
  try {
    setFloatAll(data.floatAll === true);
    const channels = processScratchBuffer(data.channels.map((buffer) => new Float32Array(buffer)), data.params, data.sampleRate, data.samplesPerBar, data.firstBar);
    self.postMessage({ channels: channels.map((channel) => channel.buffer) }, channels.map((channel) => channel.buffer));
  } catch (error) { self.postMessage({ error: error.message || String(error) }); }
};
