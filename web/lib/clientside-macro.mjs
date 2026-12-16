// The macro block (Plaits) in the browser preview: the same twin as the conformance vectors (macro-core.mjs), run as MacroRenderer.RenderAsync runs it,
// from bar 1 to the end of the range (a voice carries its state from note to note, so the build's take from bar 1 is cut to the range), in a worker.
// The tables (PlaitsTables.bin, 86 KB) come once per page from GET /api/macro/tables (twin-data.mjs: fixed route, size cap, SHA-256).
// CV inputs and user data files are read by the build only: such a block plays its built take, with the reason. @ample:macro-preview
import { f } from './macro-stmlib.mjs';
import { setTables } from './macro-tables.mjs';
import { knobsOf, renderMacro, gainFactor, toInt16 } from './macro-core.mjs';
import { instrumentFloatSample } from './instrument-float.mjs';
import { synthOneVoices } from './synth-one.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { loadTwinData, renderFramesFromBarOne, connectedOf } from './twin-data.mjs';

/** The CV inputs of the block: the preview does not read them. */
export const MACRO_CV_INPUTS = ['engine-in', 'fm-in', 'harmonics-in', 'timbre-in', 'morph-in', 'trigger-in', 'level-in'];

/** The checked bytes of the tables, fetched once per page. */
export const loadMacroTables = (token, fetchImpl = globalThis.fetch, signal = undefined) => loadTwinData('macro-tables', token, fetchImpl, signal);

const textOf = (params) => (name) => String(params?.[name] ?? '').trim().replace(/^"+|"+$/g, '');

/**
 * Why the preview cannot play this block itself (the built take plays), or null. connected: the names of the inputs that have an enabled link.
 */
export function macroPreviewProblem(params, connected = []) {
  const text = textOf(params);
  const cv = connectedOf(MACRO_CV_INPUTS, connected);
  if (cv.length) return `its CV input${cv.length === 1 ? '' : 's'} ${cv.join(', ')} ${cv.length === 1 ? 'is' : 'are'} read by the build only`;
  const files = ['wavetable-bank', 'terrain', 'six-op-bank'].filter((name) => text(name).length > 0);
  if (files.length) return `its user data (${files.join(', ')}) is read by the build only`;
  return null;
}

/** The frames the preview renders (renderFramesFromBarOne of twin-data.mjs). */
export const macroRenderFrames = renderFramesFromBarOne;

/**
 * Seconds of render per second of the take at 44.1 kHz, measured in Node on the owner's PC (2026-12-09, other agents busy; 4.1 s of one held note and of four
 * notes on four voices per engine, after a warm-up; rounded up): the resampler once for the block, and each voice by engine index (ENGINE_NAMES order).
 * chords, swarm and fm are the slow engines, chiptune the fastest. MARGIN as COSTS.margin of preview-cost.mjs.
 */
export const MACRO_COSTS = {
  margin: 1.5,
  resampler: 0.025,
  perEngine: [0.06, 0.07, 0.04, 0.04, 0.04, 0.04, 0.07, 0.02, 0.06, 0.04, 0.11, 0.07, 0.05, 0.09, 0.15, 0.04,
    0.13, 0.05, 0.05, 0.05, 0.06, 0.04, 0.04, 0.06],
};

/**
 * The estimated render time (seconds) of a preview of this block: every voice that gets a note (at most `voices`) runs from bar 1 to the end of the render,
 * as MacroRenderer does; a free-running voice runs without notes. From the notes and the knobs only, never from a render.
 */
export function macroCost({ params, notes, rate, firstBar, bars, samplesPerBar, songBars = null }) {
  const k = knobsOf(textOf(params)), frames = macroRenderFrames({ firstBar, bars, samplesPerBar, songBars });
  const lastBar = firstBar + bars;
  const used = Math.min(k.voices, (notes ?? []).filter((n) => (Number.isInteger(n.bar) ? n.bar : 1) < lastBar).length);
  const voices = Math.max(used, k.mode === 'free' ? 1 : 0);
  if (voices === 0) return 0;
  return frames / rate * (MACRO_COSTS.resampler + voices * (MACRO_COSTS.perEngine[k.engine] ?? 0.15)) * MACRO_COSTS.margin;
}

/**
 * Renders the range of a macro block as the build's take from bar 1 cut to the range: { sampleRate, channels: [left, right] }, -1..1 on the 16-bit grid.
 * The tables must be set (setTables) before. job: { params, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar, seed, tieFrames, songBars }.
 */
export function renderMacroRange(job) {
  const { params, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar = 4, seed, tieFrames, songBars = null } = job;
  const text = textOf(params), from = (firstBar - 1) * samplesPerBar, length = bars * samplesPerBar;
  if (text('enabled') === 'off') return { sampleRate: rate, channels: [new Float32Array(length), new Float32Array(length)] };
  const total = macroRenderFrames({ firstBar, bars, samplesPerBar, songBars });
  const curve = (name) => {
    const c = curvePerSample(text(name), samplesPerBar, rate, 1, total, 0, 100);
    return c ? Float32Array.from(c, (v) => f(v / 100)) : null;
  };
  const k = { ...knobsOf(text), harmonicsCurve: curve('harmonics'), timbreCurve: curve('timbre'), morphCurve: curve('morph') };
  const barCount = Math.ceil(total / samplesPerBar);
  const { voices } = synthOneVoices(notes, { firstBar: 1, barCount, samplesPerBar, beatsPerBar, rate, ...(Number.isInteger(tieFrames) ? { tieFrames } : {}) });
  const played = voices.map((n) => ({ start: n.start, held: n.held, pitch: f(n.pitch + f(n.fine / 100)), velocity: n.velocity }));
  const { left, right } = renderMacro(k, played, rate, BigInt.asUintN(64, BigInt(seed)), total, null, null);
  const gain = gainFactor(text('gain'));
  // ample 3 (job.float): the take's floats, (float)(x * gain / 32768), nothing clipped or rounded (MacroRenderer.FloatSample)
  const cut = job.float === true
    ? (channel) => Float32Array.from(channel.subarray(from, from + length), (v) => instrumentFloatSample(v, gain))
    : (channel) => Float32Array.from(toInt16(channel, gain).subarray(from, from + length), (v) => v / 32768);
  return { sampleRate: rate, channels: [cut(left), cut(right)] };
}

/** The browser path: the checked tables and the job go to a worker (clientside-macro-worker.js), which renders renderMacroRange. */
export async function macroAudio(job, tables, signal) {
  signal?.throwIfAborted();
  const worker = new Worker(new URL('./clientside-macro-worker.js', import.meta.url), { type: 'module' });
  let abort = () => {};
  try {
    return await new Promise((resolve, reject) => {
      abort = () => reject(new DOMException('The local macro preview was cancelled.', 'AbortError'));
      signal?.addEventListener('abort', abort, { once: true });
      worker.onmessage = ({ data }) => data.error ? reject(new Error(data.error)) : resolve({ sampleRate: data.sampleRate, channels: data.channels.map((c) => new Float32Array(c)) });
      worker.onerror = (event) => reject(new Error(event.message || 'The local macro preview failed.'));
      worker.postMessage({ job, tables });
    });
  } finally { signal?.removeEventListener('abort', abort); worker.terminate(); }
}

/** Used by the worker: sets the tables (once per worker) and renders. */
export function renderInWorker({ job, tables }) {
  setTables(tables);
  return renderMacroRange(job);
}
