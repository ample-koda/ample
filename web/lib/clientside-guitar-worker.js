import { renderGuitarFrames } from './guitar-core.mjs';

self.onmessage = ({ data }) => {
  try {
    const output = renderGuitarFrames(data);
    self.postMessage({ channels: [output.buffer] }, [output.buffer]);
  } catch (error) { self.postMessage({ error: error.message || 'Local guitar preview failed.' }); }
};
