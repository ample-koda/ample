import { renderBassFrames } from './bass-core.mjs';

self.onmessage = ({ data }) => {
  try {
    const output = renderBassFrames(data.notes, { ...data, beatsPerBar: data.beatsPerBar ?? 4, float: data.floatAll === true });
    self.postMessage({ channel: output.buffer }, [output.buffer]);
  } catch (error) { self.postMessage({ error: error.message || 'Local bass rendering failed.' }); }
};
