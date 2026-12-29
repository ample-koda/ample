// The modal block (Elements) in the browser preview: the same twin as the conformance vectors (modal-core.mjs), run as ModalRenderer.RenderAsync runs it,
// from bar 1 to the end of the range (voices, the reverb and the low cut carry their state, so the build's take from bar 1 is cut to the range), in a worker.
// The exciter samples (ModalSamples.bin, 338 KB) come once per page from GET /api/modal/samples (twin-data.mjs: fixed route, size cap, SHA-256).
// The audio inputs blow-in, strike-in and fm-in are read by the build only: such a block plays its built take, with the reason. @ample:modal-preview
import { instrumentFloatOut } from './instrument-float.mjs';
import { f } from './macro-stmlib.mjs';
import { knobsOf, renderModal, gainFactor, toInt16, setSamples } from './modal-core.mjs';
import { synthOneVoices } from './synth-one.mjs';
import { loadTwinData, renderFramesFromBarOne, connectedOf } from './twin-data.mjs';

/** The audio inputs of the block: the preview does not read them. */
export const MODAL_INPUTS = ['blow-in', 'strike-in', 'fm-in'];

/** The checked bytes of the exciter samples, fetched once per page. */
export const loadModalSamples = (token, fetchImpl = globalThis.fetch, signal = undefined) => loadTwinData('modal-samples', token, fetchImpl, signal);

const textOf = (params) => (name) => String(params?.[name] ?? '').trim().replace(/^"+|"+$/g, '');

/** Why the preview cannot play this block itself (the built take plays), or null. connected: the names of the inputs that have an enabled link. */
export function modalPreviewProblem(params, connected = []) {
  const audio = connectedOf(MODAL_INPUTS, connected);
  if (audio.length) return `its input${audio.length === 1 ? '' : 's'} ${audio.join(', ')} ${audio.length === 1 ? 'is' : 'are'} read by the build only`;
  return null;
}

/**
 * Seconds of render per second of the take at 44.1 kHz, measured in Node on the owner's PC (2026-12-09, other agents busy; 4.1 s, after a warm-up; rounded up):
 * the block once (the reverb, the resampler, the low cut) and each voice that gets a note, by model (MODELS order: modal, string, strings, ominous; one voice of
 * the modal model alone is about 0.24 s per second, so with the 10 s limit about 18 s of song from bar 1 play here). MARGIN as COSTS.margin of preview-cost.mjs.
 */
export const MODAL_COSTS = { margin: 1.5, block: 0.15, voice: [0.21, 0.04, 0.10, 0.17] };

/** The estimated render time (seconds): the block and its voices from bar 1 to the end of the render. From the notes and the knobs only, never from a render. */
export function modalCost({ params, notes, rate, firstBar, bars, samplesPerBar, songBars = null }) {
  const text = textOf(params);
  if (text('enabled') === 'off' || !(notes ?? []).some((n) => (Number.isInteger(n.bar) ? n.bar : 1) < firstBar + bars)) return 0;
  const k = knobsOf(text), frames = renderFramesFromBarOne({ firstBar, bars, samplesPerBar, songBars });
  const used = Math.min(k.voices, notes.filter((n) => (Number.isInteger(n.bar) ? n.bar : 1) < firstBar + bars).length);
  return frames / rate * (MODAL_COSTS.block + used * (MODAL_COSTS.voice[k.model] ?? 0.21)) * MODAL_COSTS.margin;
}

/**
 * Renders the range of a modal block as the build's take from bar 1 cut to the range: { sampleRate, channels: [left, right] }, -1..1 on the 16-bit grid.
 * The samples must be set (setSamples) before. job: { params, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar, seed, tieFrames, songBars }.
 */
export function renderModalRange(job) {
  const { params, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar = 4, seed, tieFrames, songBars = null } = job;
  const text = textOf(params), from = (firstBar - 1) * samplesPerBar, length = bars * samplesPerBar;
  if (text('enabled') === 'off') return { sampleRate: rate, channels: [new Float32Array(length), new Float32Array(length)] };
  const total = renderFramesFromBarOne({ firstBar, bars, samplesPerBar, songBars });
  const k = knobsOf(text);
  const barCount = Math.ceil(total / samplesPerBar);
  const { voices } = synthOneVoices(notes, { firstBar: 1, barCount, samplesPerBar, beatsPerBar, rate, ...(Number.isInteger(tieFrames) ? { tieFrames } : {}) });
  const played = voices.map((n) => ({ start: n.start, held: n.held, pitch: f(n.pitch + f(n.fine / 100)), velocity: n.velocity }));
  const { left, right } = renderModal(k, played, rate, BigInt.asUintN(64, BigInt(seed)), total, null);
  const gain = gainFactor(text('gain'));
  // ample 3 (job.float): the floats of the take, nothing clipped or rounded (InstrumentFloat)
  if (job.float === true) return { sampleRate: rate, channels: instrumentFloatOut(left.subarray(from, from + length), right.subarray(from, from + length), gain) };
  const cut = (channel) => Float32Array.from(toInt16(channel, gain).subarray(from, from + length), (v) => v / 32768);
  return { sampleRate: rate, channels: [cut(left), cut(right)] };
}

/** The browser path: the checked samples and the job go to a worker (clientside-modal-worker.js), which renders renderModalRange. */
export async function modalAudio(job, samples, signal) {
  signal?.throwIfAborted();
  const worker = new Worker(new URL('./clientside-modal-worker.js', import.meta.url), { type: 'module' });
  let abort = () => {};
  try {
    return await new Promise((resolve, reject) => {
      abort = () => reject(new DOMException('The local modal preview was cancelled.', 'AbortError'));
      signal?.addEventListener('abort', abort, { once: true });
      worker.onmessage = ({ data }) => data.error ? reject(new Error(data.error)) : resolve({ sampleRate: data.sampleRate, channels: data.channels.map((c) => new Float32Array(c)) });
      worker.onerror = (event) => reject(new Error(event.message || 'The local modal preview failed.'));
      worker.postMessage({ job, samples });
    });
  } finally { signal?.removeEventListener('abort', abort); worker.terminate(); }
}

/** Used by the worker: sets the samples and renders. */
export function renderInWorker({ job, samples }) {
  setSamples(samples);
  return renderModalRange(job);
}
