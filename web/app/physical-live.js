// The live physical block of the browser: one AudioWorklet per audio context (loaded once), with notes that start and stop at any moment and the
// options of the block that can change while it plays. Used by the keys, the piano-roll preview and the window of a component. @ample:physical

const loaded = new WeakMap();

/** The live physical block of an audio context: { node, set(params), noteOn(pitch, velocity, at, fine), noteOff(pitch, at), allOff(), connect(destination) } (a promise). */
export function physicalLive(ctx) {
  if (!loaded.has(ctx)) {
    loaded.set(ctx, ctx.audioWorklet.addModule(new URL('../lib/physical-worklet.mjs', import.meta.url)).then(() => {
      const node = new AudioWorkletNode(ctx, 'physical', { numberOfInputs: 0, outputChannelCount: [2] });
      const wired = new Set();
      let last = '';
      const send = (message) => node.port.postMessage(message);
      return {
        node,
        set(params) { const text = JSON.stringify(params); if (text !== last) { last = text; send({ type: 'settings', params }); } },
        noteOn(pitch, velocity = 96, at = 0, fine = 0) { send({ type: 'on', pitch, velocity, at, fine }); },
        noteOff(pitch, at = 0) { send({ type: 'off', pitch, at }); },
        allOff() { send({ type: 'all-off' }); },
        connect(destination) { if (!wired.has(destination)) { node.connect(destination); wired.add(destination); } },
      };
    }));
  }
  return loaded.get(ctx);
}
