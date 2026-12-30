// The live mda ePiano of the browser: one AudioWorklet per audio context (mda-epiano-worklet.mjs, the engine of the build) that plays notes the moment they
// come, with the knobs of the block. Registered in live-instruments.js, which the keyboard dock, the MIDI input and the piano roll play through. @ample:mda-epiano
import { getToken } from './api.js';
import { S } from './store.js';
import { loadEPianoWaves } from '../lib/clientside-mda-epiano.mjs';
import { knobsOfText, gainFactor } from '../lib/mda-epiano-core.mjs';

const loaded = new WeakMap();
const templateDefaults = () => Object.fromEntries((S.tpl?.['mda-epiano']?.parameters || []).map((p) => [p.name, p.default ?? '']));

/** The knobs and the gain of a block's options, as the build reads them (the template gives what the block does not write). */
export function ePianoSettings(params, defaults = templateDefaults()) {
  const written = (name) => { const v = String(params?.[name] ?? '').trim().replace(/^"+|"+$/g, ''); return v.length > 0 ? v : null; };
  const text = (name) => written(name) ?? String(defaults[name] ?? '');
  return { knobs: knobsOfText(text, written), gain: text('enabled') === 'off' ? 0 : gainFactor(text('gain')) / 32768 };
}

/** The live ePiano of an audio context: { node, set(params), noteOn(pitch, velocity, at), noteOff(pitch, at), allOff(), connect(destination) } (a promise). */
export function ePianoLive(ctx) {
  if (!loaded.has(ctx)) {
    loaded.set(ctx, (async () => {
      const [waves] = await Promise.all([loadEPianoWaves(getToken()), ctx.audioWorklet.addModule(new URL('../lib/mda-epiano-worklet.mjs', import.meta.url))]);
      const node = new AudioWorkletNode(ctx, 'mda-epiano', { numberOfInputs: 0, outputChannelCount: [2] });
      const send = (message) => node.port.postMessage(message);
      send({ type: 'waves', waves: waves.slice() });
      const wired = new Set();
      let last = '';
      return {
        node,
        set(params, defaults) { const s = ePianoSettings(params, defaults), t = JSON.stringify(s); if (t !== last) { last = t; send({ type: 'settings', ...s }); } },
        noteOn(pitch, velocity = 96, at = 0) { send({ type: 'on', pitch, velocity, at }); },
        noteOff(pitch, at = 0) { send({ type: 'off', pitch, at }); },
        allOff() { send({ type: 'all-off' }); },
        connect(destination) { if (!wired.has(destination)) { node.connect(destination); wired.add(destination); } },
      };
    })().catch((error) => { loaded.delete(ctx); throw error; }));
  }
  return loaded.get(ctx);
}
