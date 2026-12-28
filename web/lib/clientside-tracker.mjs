// The browser's render of a tracker block (the preview of a build, and the live chain where a block works on the sound). It runs in a worker of its own, which a Stop ends.
import { checkPreviewCost, trackerCost } from './preview-cost.mjs';
import { ModulePacker } from './tracker-host/module-pack.mjs';
import { trackerWorkingSetBytes } from './tracker-host/render.mjs';
import { sentClock } from './tracker-host/song-time.mjs';

export const TRACKER_WORKING_SET = 128 * 1024 * 1024;

const PLUGINS = 'it has plugins, which a browser cannot play: it plays the built take '
  + '(the native Studio plays them live, approximate; write plugins off to hear it without them)';

/** Why a browser cannot play a block that the build can, or null. pluginsOn: whether the block lets the plugins of the module play. */
export function trackerProblem(module, pluginsOn) {
  if (pluginsOn && module.plugins.some((p) => p.library !== '')) return PLUGINS;
  return null;
}

/**
 * state: { block, loaded: { module, names, missing }, clock, bars, notes } as prepareTracker takes them; range: { lead, from, frames, outputs } of renderTracker.
 * Gives { sampleRate, outputs: { mix: [left, right], … }, warnings }.
 */
export async function renderTrackerBlock(state, range, signal = null) {
  const { block, loaded, clock, bars, notes } = state, problem = trackerProblem(loaded.module, String(block.params?.plugins ?? 'on').replaceAll('"', '').trim() !== 'off');
  if (problem) throw new Error(problem);
  if (trackerWorkingSetBytes(range.frames, range.outputs.length) > TRACKER_WORKING_SET) throw new Error('tracker preview exceeds the worker working-set limit');
  checkPreviewCost(trackerCost(loaded.module.channels.length, clock.rate, Math.max(0, range.from - range.lead) + range.frames));
  signal?.throwIfAborted();
  const worker = new Worker(new URL('./clientside-tracker-worker.js', import.meta.url), { type: 'module' });
  try {
    return await new Promise((resolve, reject) => {
      signal?.addEventListener('abort', () => reject(signal.reason ?? new DOMException('Stopped', 'AbortError')), { once: true });
      worker.onerror = (event) => reject(new Error(event.message || 'The tracker could not be made.'));
      worker.onmessage = ({ data }) => (data.failed ? reject(new Error(data.failed)) : resolve({ sampleRate: clock.rate, outputs: data.sounds, warnings: data.warnings }));
      worker.postMessage({ block, packed: new ModulePacker().pack(loaded.module), names: loaded.names, missing: loaded.missing, clock: sentClock(clock), bars, notes, range });
    });
  } finally {
    worker.terminate();
  }
}
