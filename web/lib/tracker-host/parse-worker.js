// Reads a large tracker text or a module away from the page. The files that it needs are asked from the page, which knows where they are (a project on a server, or the
// files that Remix keeps in the browser).
import { TrackerReader } from './reader.mjs';

let number = 0;
const asked = new Map(), running = new Map();
const reader = new TrackerReader((path, signal) => new Promise((resolve, reject) => {
  const ask = ++number;
  asked.set(ask, resolve);
  signal?.addEventListener('abort', () => { asked.delete(ask); reject(signal.reason); }, { once: true });
  postMessage({ ask, path });
}));

async function read({ id, what, args }) {
  const stop = new AbortController();
  running.set(id, stop);
  try {
    const load = await (what === 'module' ? reader.moduleFile(args.bytes, args.path, stop.signal)
      : what === 'block' ? reader.block(args, stop.signal) : reader.text(args.text, { ...args, song: null, signal: stop.signal }));
    postMessage({ id, load });
  } catch (error) {
    postMessage({ id, failed: String(error?.message ?? error) });
  } finally {
    running.delete(id);
  }
}

globalThis.onmessage = ({ data }) => {
  if (data.ask) { asked.get(data.ask)?.(data.bytes); asked.delete(data.ask); return; }
  if (data.stop) { running.get(data.stop)?.abort(); return; }
  if (data.put) { reader.put(data.put, data.bytes); return; }
  if ('forget' in data) { reader.forget(data.forget); return; }
  read(data);
};
