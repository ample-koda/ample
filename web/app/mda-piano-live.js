// The live mda-piano block of the browser: one AudioWorklet per audio context (loaded once) that plays notes with the stepper of the build
// (mda-piano-stream.mjs), with notes that start and stop at any moment and knobs that reach the next notes. The waves are fetched once per page
// (loadTwinData: fixed route, size cap, SHA-256) and handed to the worklet. Used by the piano roll and the keyboard for an mda-piano block. @ample:mda-piano
import { loadTwinData } from '../lib/twin-data.mjs';
import { getToken } from './api.js';

const loaded = new WeakMap();

/** { set(params), noteOn(pitch, velocity, at), noteOff(pitch, at), allOff(), connect(destination) } for an audio context (a promise). */
export function mdaPianoLive(ctx) {
  if (!loaded.has(ctx)) {
    loaded.set(ctx, Promise.all([ctx.audioWorklet.addModule(new URL('../lib/mda-piano-worklet.mjs', import.meta.url)), loadTwinData('mda-piano-waves', getToken())]).then(([, bytes]) => {
      const node = new AudioWorkletNode(ctx, 'ample-mda-piano', { numberOfInputs: 0, outputChannelCount: [2] });
      const send = (message) => node.port.postMessage(message);
      send({ type: 'waves', bytes });
      let last = '', current = null;
      return {
        node,
        set(params) { const text = JSON.stringify(params); if (text !== last) { last = text; send({ type: 'settings', params }); } },
        noteOn(pitch, velocity = 96, at = 0) { send({ type: 'on', pitch, velocity, at }); },
        noteOff(pitch, at = 0) { send({ type: 'off', pitch, at }); },
        allOff() { send({ type: 'all-off' }); },
        /** The voice plays into one place at a time (the latest). */
        connect(destination) { if (current !== destination) { try { node.disconnect(); } catch { /* nothing connected */ } node.connect(destination); current = destination; } },
      };
    }).catch((error) => { loaded.delete(ctx); throw error; }));
  }
  return loaded.get(ctx);
}
