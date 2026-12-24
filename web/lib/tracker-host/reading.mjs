// Where the page reads tracker music: small texts at once, large ones and modules in a worker (parse-worker.js), so that a person can go on typing.
import { hasFill } from './fill.mjs';
import { TrackerReader } from './reader.mjs';

/** From this many characters a text is read in the worker. */
export const LARGE_TEXT = 200_000;

export class TrackerReading {
  #worker = null; #jobs = new Map(); #next = 0; #fetch;

  /** fetchBytes(path, signal) gives a file of the project as a Uint8Array, or null. */
  constructor(fetchBytes) {
    this.#fetch = fetchBytes;
    this.here = new TrackerReader(fetchBytes);
  }

  /** A text: { folder, samples, song, signal } as TrackerReader.text takes them. A text with fill lines needs the helpers of the song, so it is read here. */
  text(text, options = {}) {
    if (text.length < LARGE_TEXT || hasFill(text)) return this.here.text(text, options);
    const { folder = '', samples = '', signal = null } = options;
    return this.#there('text', { text, folder, samples }, signal);
  }

  moduleFile(bytes, path, signal = null) { return this.#there('module', { bytes, path }, signal); }

  /** The music of a block ({ file, source, samples, name, song }). */
  block(what, signal = null) {
    if (what.source?.trim()) return this.text(what.source, { folder: '', samples: what.samples || `${what.name}-samples`, song: what.song, signal });
    return what.song && /\.ampletracker$/i.test(what.file ?? '') ? this.here.block(what, signal) : this.#there('block', { ...what, song: null }, signal);
  }

  /** What a change has just written is known at once, here and in the worker. */
  put(path, bytes) { this.here.put(path, bytes); this.#worker?.postMessage({ put: path, bytes }); }
  forget(path = null) { this.here.forget(path); this.#worker?.postMessage({ forget: path }); }

  close() {
    this.#worker?.terminate();
    this.#worker = null;
    for (const job of this.#jobs.values()) job.reject(new DOMException('Closed', 'AbortError'));
    this.#jobs.clear();
  }

  #there(what, args, signal) {
    signal?.throwIfAborted();
    const worker = this.#open(), id = ++this.#next;
    return new Promise((resolve, reject) => {
      const stop = () => { worker.postMessage({ stop: id }); this.#jobs.delete(id); reject(signal.reason); };
      signal?.addEventListener('abort', stop, { once: true });
      const done = (end) => (value) => { signal?.removeEventListener('abort', stop); this.#jobs.delete(id); end(value); };
      this.#jobs.set(id, { resolve: done(resolve), reject: done(reject) });
      worker.postMessage({ id, what, args });
    });
  }

  #open() {
    if (this.#worker) return this.#worker;
    const worker = new Worker(new URL('./parse-worker.js', import.meta.url), { type: 'module' });
    worker.onmessage = async ({ data }) => {
      if (data.ask) {
        const bytes = await Promise.resolve(this.#fetch(data.path)).catch(() => null);
        worker.postMessage({ ask: data.ask, bytes });
        return;
      }
      const job = this.#jobs.get(data.id);
      if (data.failed) job?.reject(new Error(data.failed)); else job?.resolve(data.load);
    };
    worker.onerror = (event) => {
      this.#worker = null;
      worker.terminate();
      for (const job of [...this.#jobs.values()]) job.reject(new Error(event.message || 'The tracker could not be read.'));
    };
    this.#worker = worker;
    return worker;
  }
}
