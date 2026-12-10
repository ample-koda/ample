import { renderDX10Range } from './clientside-mda-dx10.mjs';

// The mda-dx10 render of the browser preview (a worker): the twin of MdaDX10Renderer (mda-dx10-core.mjs), from bar 1 to the end of the range.
self.onmessage = ({ data }) => {
  try {
    const { sampleRate, channels } = renderDX10Range(data.job);
    const buffers = channels.map((c) => c.buffer);
    self.postMessage({ sampleRate, channels: buffers }, buffers);
  } catch (error) { self.postMessage({ error: error.message || 'Local DX10 rendering failed.' }); }
};
