import { renderInWorker } from './clientside-mda-epiano.mjs';

// The mda-epiano render of the browser preview (a worker): the twin of MdaEPianoRenderer (mda-epiano-core.mjs) on the checked waves, from bar 1 to the end of the range.
self.onmessage = ({ data }) => {
  try {
    const { sampleRate, channels } = renderInWorker(data);
    const buffers = channels.map((c) => c.buffer);
    self.postMessage({ sampleRate, channels: buffers }, buffers);
  } catch (error) { self.postMessage({ error: error.message || 'Local ePiano rendering failed.' }); }
};
