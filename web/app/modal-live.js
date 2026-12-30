// The live modal block (Elements) of the browser: one AudioWorklet per audio context (loaded once) that plays notes with the module of the build
// (modal-stream.mjs), with notes that start and stop at any moment and knobs that reach the sounding voices. The exciter samples are fetched once per
// page (loadModalSamples: fixed route, size cap, SHA-256) and handed to the worklet. Used by the piano roll and the keyboard for a modal block. @ample:modal
import { loadModalSamples } from '../lib/clientside-modal.mjs';
import { getToken } from './api.js';

const loaded = new WeakMap();

/** { set(params, seed), noteOn(pitch, velocity, at), noteOff(pitch, at), allOff(), connect(destination) } for an audio context (a promise). */
export function modalLive(ctx) {
  if (!loaded.has(ctx)) {
    loaded.set(ctx, Promise.all([ctx.audioWorklet.addModule(new URL('../lib/modal-worklet.mjs', import.meta.url)), loadModalSamples(getToken())]).then(([, bytes]) => {
      const node = new AudioWorkletNode(ctx, 'ample-modal', { numberOfInputs: 0, outputChannelCount: [2] });
      const send = (message) => node.port.postMessage(message);
      send({ type: 'samples', bytes });
      let last = '', current = null;
      return {
        node,
        set(params, seed = 0) { const text = JSON.stringify([params, String(seed)]); if (text !== last) { last = text; send({ type: 'settings', params, seed }); } },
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
