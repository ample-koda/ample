// The opl render of the browser preview (a worker): renderOplRange, from bar 1 to the end of the range. @ample:opl
import { renderOplRange } from './opl-block.mjs';

self.onmessage = ({ data }) => {
  try {
    const { sampleRate, channels } = renderOplRange(data.job);
    self.postMessage({ sampleRate, channels }, channels.map((c) => c.buffer));
  } catch (error) { self.postMessage({ error: error.message || 'Local OPL rendering failed.' }); }
};
