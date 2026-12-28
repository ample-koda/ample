// The mda-dx10 block in the browser preview: the same twin as the conformance vectors (mda-dx10-core.mjs), run as MdaDX10Renderer.RenderAsync runs it,
// from bar 1 to the end of the range (the voices and the LFO carry their state, so the build's take from bar 1 is cut to the range), in a worker. The DX10
// needs no data file. @ample:mda-dx10
import { instrumentFloatOut } from './instrument-float.mjs';
import { knobsOfText, DX10Engine, gainFactor, toInt16 } from './mda-dx10-core.mjs';
import { synthOneVoices } from './synth-one.mjs';
import { renderFramesFromBarOne } from './twin-data.mjs';

const textOf = (params) => (name) => String(params?.[name] ?? '').trim().replace(/^"+|"+$/g, '');
const writtenOf = (params) => (name) => { const v = textOf(params)(name); return v.length > 0 ? v : null; };

/**
 * Seconds of render per second of the take at 44.1 kHz, measured in Node (2026-12-10, the shared server at a load of 35): nothing sounding 0.0016 s,
 * one voice 0.0065 s, four 0.0106 s, eight 0.0187 s (the block and the voice loop about 0.005 s, each sounding voice about 0.0017 s). Rounded up;
 * MARGIN as COSTS.margin of preview-cost.mjs.
 */
export const DX10_COSTS = { margin: 1.5, block: 0.008, voice: 0.003 };

/** The estimated render time (seconds): from bar 1 to the end of the render, the voices as the notes that can sound at once (at most 8). */
export function dx10Cost({ params, notes, rate, firstBar, bars, samplesPerBar, songBars = null }) {
  if (textOf(params)('enabled') === 'off') return 0;
  const frames = renderFramesFromBarOne({ firstBar, bars, samplesPerBar, songBars });
  const used = Math.min(8, (notes ?? []).filter((n) => (Number.isInteger(n.bar) ? n.bar : 1) < firstBar + bars).length);
  return frames / rate * (DX10_COSTS.block + used * DX10_COSTS.voice) * DX10_COSTS.margin;
}

/**
 * Renders the range of an mda-dx10 block as the build's take from bar 1 cut to the range: { sampleRate, channels: [left, right] }, -1..1 on the 16-bit grid
 * (the DX10 is mono: both channels are the same). job: { params, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar, tieFrames, songBars }.
 */
export function renderDX10Range(job) {
  const { params, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar = 4, tieFrames, songBars = null } = job;
  const read = textOf(params), from = (firstBar - 1) * samplesPerBar, length = bars * samplesPerBar;
  if (read('enabled') === 'off') { const silent = new Float32Array(length); return { sampleRate: rate, channels: [silent, silent.slice()] }; }
  const total = renderFramesFromBarOne({ firstBar, bars, samplesPerBar, songBars });
  const barCount = Math.ceil(total / samplesPerBar);
  const { voices } = synthOneVoices(notes, { firstBar: 1, barCount, samplesPerBar, beatsPerBar, rate, ...(Number.isInteger(tieFrames) ? { tieFrames } : {}) });
  const engine = new DX10Engine(knobsOfText(read, writtenOf(params)), voices, rate, barCount * samplesPerBar);
  const out = new Float32Array(total);
  engine.render(out, total);
  // ample 3 (job.float): the floats of the take, nothing clipped or rounded (InstrumentFloat)
  if (job.float === true) { const [take] = instrumentFloatOut(out.subarray(from, from + length), null, gainFactor(read('gain'))); return { sampleRate: rate, channels: [take, take.slice()] }; }
  const cut = Float32Array.from(toInt16(out.subarray(from, from + length), gainFactor(read('gain'))), (v) => v / 32768);
  return { sampleRate: rate, channels: [cut, cut.slice()] };
}

/** The browser path: the job goes to a worker (clientside-mda-dx10-worker.js), which renders renderDX10Range. */
export async function dx10Audio(job, signal) {
  signal?.throwIfAborted();
  const worker = new Worker(new URL('./clientside-mda-dx10-worker.js', import.meta.url), { type: 'module' });
  let abort = () => {};
  try {
    return await new Promise((resolve, reject) => {
      abort = () => reject(new DOMException('The local DX10 preview was cancelled.', 'AbortError'));
      signal?.addEventListener('abort', abort, { once: true });
      worker.onmessage = ({ data }) => data.error ? reject(new Error(data.error)) : resolve({ sampleRate: data.sampleRate, channels: data.channels.map((c) => new Float32Array(c)) });
      worker.onerror = (event) => reject(new Error(event.message || 'The local DX10 preview failed.'));
      worker.postMessage({ job });
    });
  } finally { signal?.removeEventListener('abort', abort); worker.terminate(); }
}
