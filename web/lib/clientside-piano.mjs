import { pianoWithGain } from './gain-curve.mjs';
import { requireMath } from './sample-math.mjs';
import { floatAll } from './float-all.mjs';

export function pianoWorkingSetBytes(frames) { return frames * 8; }

/**
 * params: the block's parameters (its gain, a number or a curve, is applied to the take as the build does); null, the take as it is.
 * M: the block's maths (sample-math.mjs, #2515), required (#2707).
 */
export async function renderPianoChannels(notes, sampleRate, firstBar, bars, samplesPerBar, signal, params, M) {
  requireMath(M);
  const frames = bars * samplesPerBar;
  if (!Number.isSafeInteger(frames) || frames < 1 || pianoWorkingSetBytes(frames) > 128 * 1024 * 1024) throw new Error('Piano preview exceeds its 128 MiB working-set limit.');
  signal?.throwIfAborted();
  const worker = new Worker(new URL('./clientside-piano-worker.js', import.meta.url), { type: 'module' });
  let abort = () => {};
  try {
    return await new Promise((resolve, reject) => {
      abort = () => reject(new DOMException('The local piano preview was cancelled.', 'AbortError'));
      signal?.addEventListener('abort', abort, { once: true });
      const take = (channel) => (params ? pianoWithGain(channel, params, { samplesPerBar, rate: sampleRate, firstBar }) : channel);
      worker.onmessage = ({ data }) => data.error ? reject(new Error(data.error)) : resolve(take(new Float32Array(data.channel)));
      worker.onerror = (event) => reject(new Error(event.message || 'The local piano preview failed.'));
      worker.postMessage({ notes, sampleRate, firstBar, bars, samplesPerBar, exact: M.exact, floatAll: floatAll() });
    });
  } finally { signal?.removeEventListener('abort', abort); worker.terminate(); }
}
