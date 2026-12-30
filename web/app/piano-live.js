// The live felt piano of the browser: one AudioWorklet per audio context that plays notes with the voice of the render (piano-core.mjs). Used by the piano roll for a clip that feeds a piano block. @ample:piano
const loaded = new WeakMap();

/** { noteOn({ pitch, duration, exact (the block's maths, #2515) }, at), allOff(), connect(destination) } for an audio context (a promise; the first call loads the worklet). */
export function pianoLive(ctx) {
  if (!loaded.has(ctx)) {
    loaded.set(ctx, ctx.audioWorklet.addModule(new URL('../lib/piano-worklet.mjs', import.meta.url)).then(() => {
      const node = new AudioWorkletNode(ctx, 'ample-piano', { numberOfInputs: 0, outputChannelCount: [2] });
      let current = null;
      return {
        node,
        noteOn({ pitch, duration = .5, exact }, at = 0) { node.port.postMessage({ type: 'on', at, pitch, duration, exact }); },
        allOff() { node.port.postMessage({ type: 'all-off' }); },
        /** The piano plays into one place at a time (the latest): the notes that still sound follow it. */
        connect(destination) { if (current !== destination) { try { node.disconnect(); } catch { /* nothing connected */ } node.connect(destination); current = destination; } },
      };
    }));
  }
  return loaded.get(ctx);
}
