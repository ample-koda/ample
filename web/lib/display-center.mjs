// One source with several screens (M25): what is shown is decided once, and every screen draws it in its own size and at its own pace. The display of a device is one of them, the simulator
// another. Without a screen nothing is read, drawn or timed. The twin of DisplayCenter (src/Ample.Serendipity/Screens/DisplayCenter.cs).
import { createScreenDirector, gains } from './screen-director.mjs';

/** What the display of a device can do: off (its own), text (three lines in its own letters), mixed (text at rest, drawings for what changes), graphics. */
export const MODES = [['graphics', 'Graphics'], ['text', 'Text'], ['mixed', 'Mixed']];

/** run({ output, now }): a pump that runs (runFramePump); changed(): a choice, the device or `active` changed. */
export function createDisplayCenter({ feed, now, run, changed = () => {} }) {
  const pumps = new Set();
  let mode = 'graphics', onDevice = true, device = null;
  function publish() {
    if (!pumps.size) return;
    const { model, text } = director, picture = mode === 'graphics' || (mode === 'mixed' && gains(model.kind));
    for (const pump of pumps) pump.show(model, picture ? 'picture' : pump.ownText || mode === 'off' ? 'none' : 'text', text);
  }
  /** When the logo was taken: by a device that says so when there is one, else by the simulator; -1: not yet. */
  function splashAt() {
    const all = [...pumps], device = all.find((pump) => pump.answers);
    return device ? device.splashAt : Math.max(-1, ...all.map((pump) => pump.splashAt));
  }
  const director = createScreenDirector({ feed, now, changed: publish });
  return {
    director,
    get active() { return pumps.size > 0; },
    get mode() { return mode; },
    set mode(value) { if (mode !== value) { mode = value; publish(); changed(); } },
    /** Whether the device shows it too. */
    get onDevice() { return onDevice; },
    set onDevice(value) { if (onDevice !== value) { onDevice = value; changed(); } },
    get deviceMode() { return onDevice ? mode : 'off'; },
    /** The profile of the device that is connected, or null. */
    get device() { return device; },
    set device(value) { if (device !== value) { device = value; changed(); } },
    add(output) {
      const pump = run({ output, now });
      pumps.add(pump);
      director.on = true; director.poll();
      if (pumps.size === 1) changed();
      return pump;
    },
    remove(pump) {
      if (!pumps.delete(pump)) return;
      pump.close();
      if (pumps.size) return;
      director.on = false;
      changed();
    },
    poll() {
      if (director.splashWaits) { const at = splashAt(); if (at >= 0) director.taken(at); }
      director.poll();
    },
  };
}
