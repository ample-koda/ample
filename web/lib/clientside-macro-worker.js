import { renderInWorker } from './clientside-macro.mjs';

// The macro render of the browser preview (a worker): the twin of MacroRenderer (macro-core.mjs) on the checked tables, from bar 1 to the end of the range.
self.onmessage = ({ data }) => {
  try {
    const { sampleRate, channels } = renderInWorker(data);
    const buffers = channels.map((c) => c.buffer);
    self.postMessage({ sampleRate, channels: buffers }, buffers);
  } catch (error) { self.postMessage({ error: error.message || 'Local macro rendering failed.' }); }
};
