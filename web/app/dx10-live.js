// The live mda DX10 of the browser: one AudioWorklet per audio context (mda-dx10-worklet.mjs, the engine of the build) that plays notes the moment they
// come, with the knobs of the block. Registered in live-instruments.js, which the keyboard dock, the MIDI input and the piano roll play through. @ample:mda-dx10
import { S } from './store.js';
import { knobsOfText, gainFactor } from '../lib/mda-dx10-core.mjs';

const loaded = new WeakMap();
const templateDefaults = () => Object.fromEntries((S.tpl?.['mda-dx10']?.parameters || []).map((p) => [p.name, p.default ?? '']));

/** The knobs and the gain of a block's options, as the build reads them (the template gives what the block does not write). */
export function dx10Settings(params, defaults = templateDefaults()) {
  const written = (name) => { const v = String(params?.[name] ?? '').trim().replace(/^"+|"+$/g, ''); return v.length > 0 ? v : null; };
  const text = (name) => written(name) ?? String(defaults[name] ?? '');
  return { knobs: knobsOfText(text, written), gain: text('enabled') === 'off' ? 0 : gainFactor(text('gain')) / 32768 };
}

/** The live DX10 of an audio context: { node, set(params), noteOn(pitch, velocity, at), noteOff(pitch, at), allOff(), connect(destination) } (a promise). */
export function dx10Live(ctx) {
  if (!loaded.has(ctx)) {
    loaded.set(ctx, (async () => {
      await ctx.audioWorklet.addModule(new URL('../lib/mda-dx10-worklet.mjs', import.meta.url));
      const node = new AudioWorkletNode(ctx, 'mda-dx10', { numberOfInputs: 0, outputChannelCount: [2] });
      const send = (message) => node.port.postMessage(message);
      const wired = new Set();
      let last = '';
      return {
        node,
        set(params, defaults) { const s = dx10Settings(params, defaults), t = JSON.stringify(s); if (t !== last) { last = t; send({ type: 'settings', ...s }); } },
        noteOn(pitch, velocity = 96, at = 0) { send({ type: 'on', pitch, velocity, at }); },
        noteOff(pitch, at = 0) { send({ type: 'off', pitch, at }); },
        allOff() { send({ type: 'all-off' }); },
        connect(destination) { if (!wired.has(destination)) { node.connect(destination); wired.add(destination); } },
      };
    })().catch((error) => { loaded.delete(ctx); throw error; }));
  }
  return loaded.get(ctx);
}
