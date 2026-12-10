import { renderInWorker } from './clientside-modal.mjs';

// The modal render of the browser preview (a worker): the twin of ModalRenderer (modal-core.mjs) on the checked samples, from bar 1 to the end of the range.
self.onmessage = ({ data }) => {
  try {
    const { sampleRate, channels } = renderInWorker(data);
    const buffers = channels.map((c) => c.buffer);
    self.postMessage({ sampleRate, channels: buffers }, buffers);
  } catch (error) { self.postMessage({ error: error.message || 'Local modal rendering failed.' }); }
};
