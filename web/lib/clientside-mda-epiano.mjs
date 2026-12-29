// The mda-epiano block in the browser preview: the same twin as the conformance vectors (mda-epiano-core.mjs), run as MdaEPianoRenderer.RenderAsync runs
// it, from bar 1 to the end of the range (the voices, the treble filter and the LFO carry their state, so the build's take from bar 1 is cut to the range),
// in a worker. The waves (MdaEPianoWaves.bin, 845 KB) come once per page from GET /api/epiano/waves (twin-data.mjs: fixed route, size cap, SHA-256).
// @ample:mda-epiano
import { instrumentFloatOut } from './instrument-float.mjs';
import { knobsOfText, EPianoEngine, gainFactor, toInt16, setWaves } from './mda-epiano-core.mjs';
import { synthOneVoices } from './synth-one.mjs';
import { loadTwinData, renderFramesFromBarOne } from './twin-data.mjs';

/** The checked bytes of the waves, fetched once per page. */
export const loadEPianoWaves = (token, fetchImpl = globalThis.fetch, signal = undefined) => loadTwinData('epiano-waves', token, fetchImpl, signal);

const textOf = (params) => (name) => String(params?.[name] ?? '').trim().replace(/^"+|"+$/g, '');
const writtenOf = (params) => (name) => { const v = textOf(params)(name); return v.length > 0 ? v : null; };

/**
 * Seconds of render per second of the take at 44.1 kHz, measured in Node (2026-12-10, the shared server at a load of 65): the block (treble filter, LFO)
 * 0.010 s and each sounding voice (a 16.16 step, interpolation, envelope) about 0.003 s (32 voices: 0.10 s). Rounded up; MARGIN as COSTS.margin of preview-cost.mjs.
 */
export const EPIANO_COSTS = { margin: 1.5, block: 0.015, voice: 0.004 };

/** The estimated render time (seconds): from bar 1 to the end of the render, the voices as the notes that can sound at once (at most 32). */
export function ePianoCost({ params, notes, rate, firstBar, bars, samplesPerBar, songBars = null }) {
  if (textOf(params)('enabled') === 'off') return 0;
  const frames = renderFramesFromBarOne({ firstBar, bars, samplesPerBar, songBars });
  const used = Math.min(32, (notes ?? []).filter((n) => (Number.isInteger(n.bar) ? n.bar : 1) < firstBar + bars).length);
  return frames / rate * (EPIANO_COSTS.block + used * EPIANO_COSTS.voice) * EPIANO_COSTS.margin;
}

/**
 * Renders the range of an mda-epiano block as the build's take from bar 1 cut to the range: { sampleRate, channels: [left, right] }, -1..1 on the 16-bit grid.
 * The waves must be set (setWaves) before. job: { params, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar, tieFrames, songBars }.
 */
export function renderEPianoRange(job) {
  const { params, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar = 4, tieFrames, songBars = null } = job;
  const read = textOf(params), from = (firstBar - 1) * samplesPerBar, length = bars * samplesPerBar;
  if (read('enabled') === 'off') return { sampleRate: rate, channels: [new Float32Array(length), new Float32Array(length)] };
  const total = renderFramesFromBarOne({ firstBar, bars, samplesPerBar, songBars });
  const barCount = Math.ceil(total / samplesPerBar);
  const { voices } = synthOneVoices(notes, { firstBar: 1, barCount, samplesPerBar, beatsPerBar, rate, ...(Number.isInteger(tieFrames) ? { tieFrames } : {}) });
  // the take of the build is barCount bars long: its notes and its host blocks are counted from frame 0
  const engine = new EPianoEngine(knobsOfText(read, writtenOf(params)), voices, rate, barCount * samplesPerBar);
  const left = new Float32Array(total), right = new Float32Array(total);
  engine.render(left, right, total);
  const gain = gainFactor(read('gain'));
  // ample 3 (job.float): the floats of the take, nothing clipped or rounded (InstrumentFloat)
  if (job.float === true) return { sampleRate: rate, channels: instrumentFloatOut(left.subarray(from, from + length), right.subarray(from, from + length), gain) };
  const cut = (channel) => Float32Array.from(toInt16(channel.subarray(from, from + length), gain), (v) => v / 32768);
  return { sampleRate: rate, channels: [cut(left), cut(right)] };
}

/** The browser path: the checked waves and the job go to a worker (clientside-mda-epiano-worker.js), which renders renderEPianoRange. */
export async function ePianoAudio(job, waves, signal) {
  signal?.throwIfAborted();
  const worker = new Worker(new URL('./clientside-mda-epiano-worker.js', import.meta.url), { type: 'module' });
  let abort = () => {};
  try {
    return await new Promise((resolve, reject) => {
      abort = () => reject(new DOMException('The local ePiano preview was cancelled.', 'AbortError'));
      signal?.addEventListener('abort', abort, { once: true });
      worker.onmessage = ({ data }) => data.error ? reject(new Error(data.error)) : resolve({ sampleRate: data.sampleRate, channels: data.channels.map((c) => new Float32Array(c)) });
      worker.onerror = (event) => reject(new Error(event.message || 'The local ePiano preview failed.'));
      worker.postMessage({ job, waves });
    });
  } finally { signal?.removeEventListener('abort', abort); worker.terminate(); }
}

/** Used by the worker: sets the waves and renders. */
export function renderInWorker({ job, waves }) {
  setWaves(waves);
  return renderEPianoRange(job);
}
