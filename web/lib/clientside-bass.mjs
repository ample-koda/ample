import { barBeats } from './meter.mjs';
import { floatAll } from './float-all.mjs';

export function bassWorkingSetBytes(frames) { return frames * 8; }

/** The bass take in the worker; params: the block's parameters (its gain is read). */
export async function renderBassChannels(notes, sampleRate, firstBar, bars, samplesPerBar, signal, params = {}) {
  const frames = bars * samplesPerBar;
  if (!Number.isSafeInteger(frames) || frames < 1 || bassWorkingSetBytes(frames) > 128 * 1024 * 1024) throw new Error('Bass preview exceeds its 128 MiB working-set limit.');
  signal?.throwIfAborted();
  const worker = new Worker(new URL('./clientside-bass-worker.js', import.meta.url), { type: 'module' });
  let abort = () => {};
  try {
    return await new Promise((resolve, reject) => {
      abort = () => reject(new DOMException('The local bass preview was cancelled.', 'AbortError'));
      signal?.addEventListener('abort', abort, { once: true });
      worker.onmessage = ({ data }) => data.error ? reject(new Error(data.error)) : resolve(new Float32Array(data.channel));
      worker.onerror = (event) => reject(new Error(event.message || 'The local bass preview failed.'));
      worker.postMessage({ notes, sampleRate, firstBar, bars, samplesPerBar, beatsPerBar: barBeats(), gain: String(params?.gain ?? ''), floatAll: floatAll() });
    });
  } finally { signal?.removeEventListener('abort', abort); worker.terminate(); }
}
