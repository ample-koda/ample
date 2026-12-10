// The Fuse chain plays a synth 2.0 through the twin of the 2.0 engine (clientside-synth2.mjs). When the twin refuses (notes from too far before the window,
// the working-set or cost limit, no sections, a file that cannot be loaded or is over 64 MiB, notes it cannot resolve), the block's built take plays instead,
// as in the "Build and play preview" (clientside-preview.js). Without a take the refusal is the error: "Build <block> first" with the reason.
// A stopped or superseded render (an abort) is passed on unchanged, so the caller stays quiet.

/** Whether an error is the end of a render that was stopped (an abort), not a refusal. */
export const isAbort = (error, signal) => Boolean(signal?.aborted) || error?.name === 'AbortError';

/**
 * Renders a synth 2.0 with the twin, or plays its take when the twin refuses.
 * @param {{ block: string, take?: string|null, signal?: AbortSignal|null, render: () => Promise<any>, loadTake: (take: string, reason: string) => Promise<any> }} args
 * @returns {Promise<any>} the twin's audio, or the take's
 */
export async function synth2OrTake({ block, take, signal, render, loadTake }) {
  try {
    return await render();
  } catch (error) {
    if (isAbort(error, signal)) throw error;
    const reason = error?.message || String(error);
    if (!take) throw new Error(`Build ${block} first: ${reason}`, { cause: error });
    signal?.throwIfAborted();
    return loadTake(take, reason);
  }
}
