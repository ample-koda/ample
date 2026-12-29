// Renders a tracker block for the browser preview, away from the page (clientside-tracker.mjs starts it, once per render).
import { ModuleUnpacker } from './tracker-host/module-pack.mjs';
import { prepareTracker } from './tracker-host/prepared.mjs';
import { renderTracker } from './tracker-host/render.mjs';
import { openClock } from './tracker-host/song-time.mjs';
import { TrackerLimitsK } from './tracker/model/limits.mjs';

globalThis.onmessage = ({ data }) => {
  try {
    const { block, packed, names, missing, clock, bars, notes, range } = data;
    const prepared = prepareTracker(block, { module: new ModuleUnpacker().unpack(packed), names, missing }, openClock(clock), bars, notes, TrackerLimitsK.Server);
    const sounds = renderTracker(prepared, range);
    postMessage({ sounds, warnings: prepared.warnings }, Object.values(sounds).flat().map((s) => s.buffer));
  } catch (error) {
    postMessage({ failed: String(error?.message ?? error) });
  }
};
